"""QCC-like remote playback probe: open N channels at once and pull frames.

Why this exists
---------------
"QCC 多分割回放很慢 / 某一格不動 / 拉了三四格就停" can look identical on screen
while the cause sits in a different layer. This probe speaks the same wire
protocol QCC does (raw NUL-termed NEMO commands -> 27-byte challenge ->
QCV8001_AUTH_SENDCODE -> OPENSECOND -> SEEKFILE/READFILE, FRAM frames back) and
reports the numbers that separate those layers, per channel:

  open    seconds from connect to "OK" (auth + FindSegmentInHour)
  first   seconds from connect to the first FRAM (what the operator calls 黑屏)
  fps     frames pulled per second per channel
  kf      keyframes seen (b1 > 0); a pane with 0 keyframes cannot decode
  gap     largest FRAM-timestamp jump (content hole, not a transport problem)
  stall   longest wall-clock wait for the next FRAM (a stalled pane looks
          identical on screen whether the cause is a content hole or a hang)
  mono    FRAM timestamps that did not strictly increase (QCC's clock stalls)
  ndata   "NO DATA" replies (nothing left to play in that hour)

A frame that never arrives before --frame-timeout is not a failure by itself:
recordings from a camera that stalls contain 10-30 second holes, and QCC waits
through them instead of closing the session. The probe therefore keeps reading
the same outstanding READFILE and reports the wait under "stall"; only a
connection/protocol error (or NO DATA) ends the measurement early.

Run it against the desktop (5171) or a field NVR (5170):

  python scripts/qcc-playback-probe.py --port 5171 --channels 0,1,2 \\
      --latest --seconds 20
  python scripts/qcc-playback-probe.py --port 5170 --channels 0,1,2,3 \\
      --date 2026-12-05 --hour 0 --seconds 60

--latest sends the 1970-01-01 OPENSECOND that QCC sends when no date is picked
(the "play the newest recording" path). Without it, --date/--hour are used.

--build asks HELIVMS_BUILD instead of opening playback and prints the server's
build identity (version / build time / start time). A server that does not know
the command closes nothing and answers nothing - that silence is the answer
"this build predates the handshake", which is how a stale publish copy is told
apart from a fresh one without a file channel:

  python scripts/qcc-playback-probe.py --port 5170 --host 192.168.1.153 --build

The probe deliberately keeps the wire format in one place instead of importing
product code: it is the independent side of the measurement. If it disagrees
with the client, the disagreement is the finding.

`--self-test` runs the same decoders over literals (no server, no camera) so CI can
pin them: the three handshake shapes, the microsecond field of the media header and
the FRAM length arithmetic. These are exactly the places where a silent change looks
like "the server is broken" instead of "the probe is broken":

  python scripts/qcc-playback-probe.py --self-test
"""
from __future__ import annotations

import argparse
import socket
import struct
import sys
import threading
import time
from dataclasses import dataclass, field
from datetime import datetime

FRAM = b"FRAM"
NO_DATA = b"NO DATA"
MEDIA_HEADER = 0x38
AUTH_PREFIX = "QCV8001_AUTH_SENDCODE "
FILETIME_EPOCH_DELTA = 11644473600  # 1601-01-01 -> 1970-01-01, seconds


@dataclass
class Frame:
    ts: float
    size: int
    keyframe: bool
    at: float


@dataclass
class Result:
    channel: int
    ok: bool = False
    error: str = ""
    open_s: float = 0.0
    first_s: float = 0.0
    frames: list[Frame] = field(default_factory=list)
    no_data: int = 0
    stalls: int = 0
    worst_stall_s: float = 0.0
    range_start: float = 0.0
    range_end: float = 0.0
    last_reply: str = ""

    @property
    def fps(self) -> float:
        if len(self.frames) < 2:
            return 0.0
        span = self.frames[-1].at - self.frames[0].at
        return 0.0 if span <= 0 else (len(self.frames) - 1) / span

    @property
    def keyframes(self) -> int:
        return sum(1 for f in self.frames if f.keyframe)

    @property
    def max_gap(self) -> float:
        return max(
            (self.frames[i].ts - self.frames[i - 1].ts for i in range(1, len(self.frames))),
            default=0.0,
        )

    @property
    def backwards(self) -> int:
        return sum(
            1 for i in range(1, len(self.frames)) if self.frames[i].ts <= self.frames[i - 1].ts
        )


def media_sizes(media: bytes) -> tuple[int, int, int, int]:
    """(kind, size_video, size_b1, size_b2) from the 0x38-byte media header.

    size_b1 is the keyframe body (SPS/PPS + IDR); QCC's player decides "keyframe" by
    b1 > 0 and this probe's keyframe count has to agree with the client, or a correct
    stream reads as "no keyframes".
    """
    kind, _codec, size_video, size_b1, size_b2 = struct.unpack("<iiiii", media[0:0x14])
    return kind, size_video, size_b1, size_b2


def media_instant(media: bytes) -> float:
    """Wall-clock instant of a frame: unix seconds + microseconds inside that second.

    The +0x14 field is MICROseconds (0..999999), not milliseconds. Reading it as
    milliseconds loses three digits and every reported instant lands ~0.0x s off -
    small enough to look like clock drift, and only the frame-time deltas show it.
    """
    micro, unix = struct.unpack("<Iq", media[0x14:0x20])
    return unix + micro / 1e6


def build_reply_outcome(reply: str) -> tuple[int, str]:
    """(exit code, detail) for a HELIVMS_BUILD reply.

    Three shapes, and the third one is the point: an unknown command is answered with
    nothing at all, so silence means "this build is older than the command" - not
    "the probe failed". Keep 2 for both silence (see build_handshake) and garbage.
    """
    parts = reply.split()
    if len(parts) >= 4 and parts[0] == "OK":
        return 0, f"version={parts[1]} built={parts[2]} started={parts[3]}"
    if reply == "FAIL":
        return 1, "FAIL=新版但主機沒有接上 BuildInfo"
    return 2, f"reply={reply!r}"


class Wire:
    """One playback connection: NEMO command phase, then raw FRAM phase."""

    def __init__(self, host: str, port: int, timeout: float) -> None:
        self.sock = socket.create_connection((host, port), timeout=timeout)
        self.sock.settimeout(timeout)
        self.buf = b""

    def close(self) -> None:
        try:
            self.sock.close()
        except OSError:
            pass

    # -- reading helpers -------------------------------------------------
    def _fill(self, count: int, deadline: float) -> None:
        while len(self.buf) < count:
            left = deadline - time.monotonic()
            if left <= 0:
                raise TimeoutError(f"需要 {count} bytes，緩衝只有 {len(self.buf)}")
            self.sock.settimeout(left)
            chunk = self.sock.recv(max(4096, count - len(self.buf)))
            if not chunk:
                raise ConnectionError(f"對端關閉（緩衝 {len(self.buf)} bytes）")
            self.buf += chunk

    def read_exact(self, count: int, deadline: float) -> bytes:
        self._fill(count, deadline)
        out, self.buf = self.buf[:count], self.buf[count:]
        return out

    def read_until_nul(self, deadline: float) -> str:
        while True:
            nul = self.buf.find(b"\x00")
            if nul >= 0:
                text, self.buf = self.buf[:nul], self.buf[nul + 1 :]
                return text.decode("ascii", "replace")
            left = deadline - time.monotonic()
            if left <= 0:
                raise TimeoutError("等不到 NUL 結尾的回應")
            self.sock.settimeout(left)
            chunk = self.sock.recv(4096)
            if not chunk:
                raise ConnectionError("對端關閉（等 NUL 時）")
            self.buf += chunk

    def send(self, text: str) -> None:
        self.sock.sendall(text.encode("ascii") + b"\x00")

    # -- protocol --------------------------------------------------------
    def authorize_and_open(self, open_command: str, code: str, deadline: float) -> str:
        """Send OPENSECOND, answer the challenge, return the "OK/FAIL" reply."""
        self.send(open_command)
        # The challenge is 27 bytes with no NUL and no length field: QCC reads a
        # fixed size. Reading 27 exactly is the point of the probe.
        challenge = self.read_exact(27, deadline).decode("ascii", "replace")
        self.send(AUTH_PREFIX + code)
        return self.read_until_nul(deadline)

    def read_frame(self, deadline: float) -> Frame | str:
        head = self.read_exact(8, deadline)
        if head.startswith(NO_DATA):
            return "NO DATA"
        if head[:4] != FRAM:
            raise ValueError(f"head 不是 FRAM：{head.hex()}（緩衝剩 {len(self.buf)}）")
        channel, status = struct.unpack("<HH", head[4:8])
        if status != 0:
            return f"status 0x{status:04x} ch{channel}"
        media = self.read_exact(MEDIA_HEADER, deadline)
        kind, size_video, size_b1, size_b2 = media_sizes(media)
        ts = media_instant(media)
        body = size_b1 + size_b2 + size_video
        if not 0 <= body <= 8 * 1024 * 1024:
            raise ValueError(
                f"影格長度不合理 body={body} v={size_video} b1={size_b1} b2={size_b2} "
                f"kind={kind}（緩衝剩 {len(self.buf)}）"
            )
        if body > 0:
            self.read_exact(body, deadline)
        if kind != 1:
            return f"type={kind}"
        return Frame(ts=ts, size=8 + MEDIA_HEADER + body, keyframe=size_b1 > 0, at=time.monotonic())


def open_command(channel: int, args: argparse.Namespace) -> str:
    # Captured from QCC: "OPENSECOND 0 2026 11 22 23 admin QCV8001_AUTH".
    if args.latest:
        return f"OPENSECOND {channel} 1970 1 1 9 {args.user} QCV8001_AUTH"
    y, m, d = (int(x) for x in args.date.split("-"))
    return f"OPENSECOND {channel} {y} {m} {d} {args.hour} {args.user} QCV8001_AUTH"


def run_channel(channel: int, args: argparse.Namespace, out: list[Result]) -> None:
    result = Result(channel)
    out.append(result)
    start = time.monotonic()
    wire = None
    try:
        wire = Wire(args.host, args.port, args.timeout)
        reply = wire.authorize_and_open(
            open_command(channel, args), args.code, start + args.timeout
        )
        result.open_s = time.monotonic() - start
        result.last_reply = reply.strip()
        if not reply.startswith("OK"):
            return
        numbers = [int(n) for n in reply.split()[1:5]]
        if len(numbers) == 4:
            ft1 = (numbers[0] << 32) | numbers[1]
            ft2 = (numbers[2] << 32) | numbers[3]
            result.range_start = ft1 / 1e7 - FILETIME_EPOCH_DELTA
            result.range_end = ft2 / 1e7 - FILETIME_EPOCH_DELTA

        wire.send(f"SEEKFILE {args.seek_ms}")
        stop_at = time.monotonic() + args.seconds
        last_frame_at = time.monotonic()
        while len(result.frames) < args.frames and time.monotonic() < stop_at:
            # 每一格都先要下一格再讀：這是 QCC 的節奏（READFILE → FRAM），也是伺服器
            # 推進的動力。多送的那一道會排進命令緩衝，不會亂序。
            wire.send("READFILE")
            # 只有「下一格多久沒來」值得設逾時，而且它不能超過量測視窗：視窗結束時
            # 還在等的那一格是內容空檔（攝影機停頓 10–30 秒很常見），不是故障。
            # 逾時後**不要重送 READFILE**（伺服器那一格還在 pending），繼續讀同一格；
            # 下一次 read_frame 會從半截緩衝接續，不會把 frame 弄亂。
            while True:
                wait_deadline = min(time.monotonic() + args.frame_timeout, stop_at)
                waited_from = time.monotonic()
                try:
                    frame = wire.read_frame(wait_deadline)
                    break
                except TimeoutError:
                    result.stalls += 1
                    result.worst_stall_s = max(result.worst_stall_s, time.monotonic() - last_frame_at)
                    if time.monotonic() >= stop_at - 0.01:
                        frame = None
                        break
                # 視窗還沒結束：同一格還在路上，繼續等。
            if frame is None:
                break
            if isinstance(frame, Frame):
                if not result.frames:
                    result.first_s = time.monotonic() - start
                result.frames.append(frame)
                result.worst_stall_s = max(result.worst_stall_s, frame.at - last_frame_at)
                last_frame_at = frame.at
                if args.verbose:
                    stamp = datetime.fromtimestamp(frame.ts).strftime("%H:%M:%S.%f")[:-3]
                    print(
                        f"  ch{channel} #{len(result.frames) - 1} {stamp} "
                        f"{frame.size}B{' key' if frame.keyframe else ''} "
                        f"t={frame.at - start:.2f}s",
                        flush=True,
                    )
                continue
            if frame == "NO DATA":
                result.no_data += 1
                # 沒有可播的段時伺服器回 NO DATA 並等下一道命令；QCC 會再拉一次。
                # 連續太多次代表這個小時真的沒有內容，不是節奏問題。
                if result.no_data >= args.max_no_data:
                    result.error = f"連續 {result.no_data} 次 NO DATA"
                    break
                time.sleep(0.05)
                continue
            result.error = frame
            break
        result.ok = True
    except Exception as exc:  # noqa: BLE001 - a probe reports, it does not crash
        result.error = f"{type(exc).__name__}: {exc}"
    finally:
        if wire is not None:
            try:
                wire.sock.sendall(b"CLOSEFILE\x00")
            except OSError:
                pass
            wire.close()


def parse_channels(text: str) -> list[int]:
    return [int(part) for part in text.split(",") if part.strip() != ""]


def build_handshake(args: argparse.Namespace) -> int:
    """Ask the server which build it is (HELIVMS_BUILD) and exit.

    Why this exists: the remote site (192.168.1.153) only exposes the QCC port, so
    "is the remote running the new build" had to be inferred from behaviour - and
    that inference is wrong exactly when the build is the broken one. Three shapes:
      OK <version> <built> <started>  the build that knows the command
      FAIL                            new build, but the host never wired the identity
      no reply / connection gone      a build older than the command (that IS the answer)
    """
    wire = Wire(args.host, args.port, args.timeout)
    try:
        wire.send("HELIVMS_BUILD")
        try:
            reply = wire.read_until_nul(time.monotonic() + args.timeout).strip()
        except (TimeoutError, ConnectionError) as error:
            # A build older than the command answers nothing at all (unknown commands are
            # silent by design). That silence is the answer, not a probe failure.
            print(f"build host={args.host}:{args.port} no-reply={error}（舊版：還不認識 HELIVMS_BUILD）")
            return 2
    finally:
        wire.close()

    code, detail = build_reply_outcome(reply)
    print(f"build host={args.host}:{args.port} {detail}")
    return code


def self_test() -> int:
    """Run the wire decoders over literals. No server, no camera, no QCC.

    Every check here stands for a mistake that reports the *server* as broken: a
    handshake classifier that calls a valid reply garbage, a media header read at the
    wrong offset, or a frame length that disagrees with the client's own arithmetic.
    """
    checks: list[tuple[str, object, object]] = []
    checks.append(("channels split on commas", parse_channels("0,1,2"), [0, 1, 2]))
    checks.append(("channels tolerate spaces and a trailing comma", parse_channels("0, 2 ,"), [0, 2]))
    checks.append(("empty channel list stays empty", parse_channels(""), []))

    # The real reply measured on 2026-12-15 after the E3 handshake shipped.
    ok, detail = build_reply_outcome("OK 0.1.0 2026-12-15T02:52:05Z 2026-12-15T02:52:09Z")
    checks.append(("OK reply keeps the three fields", (ok, detail),
                   (0, "version=0.1.0 built=2026-12-15T02:52:05Z started=2026-12-15T02:52:09Z")))
    checks.append(("extra fields after started are ignored",
                   build_reply_outcome("OK 0.1.0 2026-12-15T02:52:05Z 2026-12-15T02:52:09Z extra")[0], 0))
    checks.append(("FAIL means new build without identity", build_reply_outcome("FAIL")[0], 1))
    checks.append(("OK without the three fields is not a version", build_reply_outcome("OK 0.1.0")[0], 2))
    checks.append(("empty reply (old build) is its own outcome", build_reply_outcome("")[0], 2))

    def media(kind: int, video: int, b1: int, b2: int, micro: int, unix: int) -> bytes:
        head = struct.pack("<iiiii", kind, 0, video, b1, b2)
        return (head + struct.pack("<Iq", micro, unix)).ljust(MEDIA_HEADER, b"\x00")

    checks.append(("media header decodes all three body sizes",
                   media_sizes(media(1, 300, 400, 500, 0, 0)), (1, 300, 400, 500)))
    checks.append(("microseconds are an offset inside the second",
                   media_instant(media(1, 0, 0, 0, 999999, 1766000000)), 1766000000.999999))
    # 999 read as milliseconds would be .999 s; read as microseconds it is .000999 s.
    checks.append(("999 is a millisecond, not a second",
                   round(media_instant(media(1, 0, 0, 0, 999, 1766000000)), 6), 1766000000.000999))
    checks.append(("keyframe is decided by the first body size",
                   media_sizes(media(1, 0, 118, 0, 0, 0))[2] > 0, True))
    checks.append(("audio frame has an empty first body",
                   media_sizes(media(2, 0, 0, 1000, 0, 0))[0], 2))

    # Result.max_gap / backwards are what turn a frame list into "smooth" vs "stalls".
    smooth = [Frame(ts=0.0, size=1, keyframe=True, at=0.0),
              Frame(ts=1 / 15, size=1, keyframe=False, at=0.066),
              Frame(ts=2 / 15, size=1, keyframe=False, at=0.133)]
    result = Result(channel=0, frames=smooth)
    checks.append(("two frames 66ms apart report ~15fps", round(result.fps, 1), 15.0))
    jumped = Result(channel=0, frames=[smooth[0], Frame(ts=2.0, size=1, keyframe=False, at=2.0)])
    checks.append(("a 2s hole is reported as max_gap", jumped.max_gap, 2.0))
    rewound = Result(channel=0, frames=[smooth[0], smooth[1], Frame(ts=0.0, size=1, keyframe=False, at=0.2)])
    checks.append(("a backwards timestamp is counted", rewound.backwards, 1))

    failed = 0
    for name, actual, expected in checks:
        if actual == expected:
            print(f"PASS  {name}")
        else:
            failed += 1
            print(f"FAIL  {name}  <- expected {expected!r}, got {actual!r}")
    if failed:
        print(f"SELFTEST FAIL: {failed} of {len(checks)} checks failed")
        return 1
    print(f"SELFTEST PASS ({len(checks)} checks)")
    return 0


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description="QCC-style playback probe (see module docstring).")
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=5171)
    parser.add_argument("--channels", default="0,1,2")
    parser.add_argument(
        "--build",
        action="store_true",
        help="只問版本握手（HELIVMS_BUILD）就結束，不開回放",
    )
    parser.add_argument(
        "--self-test",
        action="store_true",
        help="不連線，只用固定樣本驗證解碼器（CI 用）",
    )
    parser.add_argument("--latest", action="store_true", help="送 1970-01-01（QCC 沒選日期時的行為）")
    parser.add_argument("--date", default="", help="YYYY-MM-DD（本機時區）")
    parser.add_argument("--hour", type=int, default=0)
    parser.add_argument("--seek-ms", type=int, default=0, help="SEEKFILE 的毫秒（從整點起算）")
    parser.add_argument("--seconds", type=float, default=20.0)
    parser.add_argument("--frames", type=int, default=100000)
    parser.add_argument("--timeout", type=float, default=20.0)
    parser.add_argument("--frame-timeout", type=float, default=10.0)
    parser.add_argument("--max-no-data", type=int, default=5)
    parser.add_argument("--user", default="admin")
    parser.add_argument(
        "--code",
        default="0123456789abcdef0123456789abcdef",
        help="QCV8001_AUTH_SENDCODE 的 32 字元；伺服器只驗形狀與帳號存在",
    )
    parser.add_argument("--verbose", action="store_true")
    args = parser.parse_args(argv[1:])

    if args.self_test:
        return self_test()

    if args.build:
        return build_handshake(args)

    if not args.latest and not args.date:
        parser.error("需要 --date YYYY-MM-DD 或 --latest")

    channels = parse_channels(args.channels)
    print(
        f"probe {args.host}:{args.port} channels={channels} "
        f"{'latest' if args.latest else args.date + f'T{args.hour:02d}'} "
        f"seek={args.seek_ms}ms seconds={args.seconds:g}",
        flush=True,
    )

    results: list[Result] = []
    threads = [
        threading.Thread(target=run_channel, args=(ch, args, results), daemon=True)
        for ch in channels
    ]
    started = time.monotonic()
    for thread in threads:
        thread.start()
    for thread in threads:
        thread.join()
    elapsed = time.monotonic() - started

    header = f"{'ch':>3} {'open':>6} {'first':>6} {'frames':>6} {'fps':>5} {'kf':>3} {'gap':>6} {'stall':>6} {'mono':>4} {'node':>4}  note"
    print()
    print(header)
    print("-" * len(header))
    for result in sorted(results, key=lambda r: r.channel):
        note = result.error or result.last_reply[:40]
        print(
            f"{result.channel:>3} {result.open_s:>6.2f} {result.first_s:>6.2f} "
            f"{len(result.frames):>6} {result.fps:>5.1f} {result.keyframes:>3} "
            f"{result.max_gap:>6.2f} {result.worst_stall_s:>6.2f} {result.backwards:>4} "
            f"{result.no_data:>4}  {note}"
        )

    if args.verbose:
        print()
        for result in sorted(results, key=lambda r: r.channel):
            if result.frames:
                first = datetime.fromtimestamp(result.frames[0].ts).strftime("%H:%M:%S.%f")[:-3]
                last = datetime.fromtimestamp(result.frames[-1].ts).strftime("%H:%M:%S.%f")[:-3]
                print(f"  ch{result.channel}: 影格時刻 {first} → {last}")

    ok = [r for r in results if r.ok and r.frames]
    print()
    print(f"elapsed={elapsed:.1f}s ok={len(ok)}/{len(results)}")
    if ok:
        slowest = max(ok, key=lambda r: r.first_s)
        print(
            f"首格最慢 ch{slowest.channel} {slowest.first_s:.2f}s；"
            f"合計 {sum(len(r.frames) for r in ok)} 格"
        )
    return 0 if ok else 2


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
