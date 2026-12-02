"""Golden-capture timing analysis: what does QCC actually expect from QCV8001 playback?

Reads the loopback pcapng, reassembles the playback TCP pair, and reports:
  * the client command sequence with wall-clock deltas
  * FRAM record sizes and inter-arrival gaps on the server side
  * READFILE -> FRAM round-trip latency
  * how many FRAMs the server sends per READFILE (the prefetch depth)

Usage:
    python scripts/qcc-golden-timing.py <capture.pcapng> <client_port>
"""
from __future__ import annotations

import importlib.util
import struct
import sys
from collections import Counter, defaultdict

spec = importlib.util.spec_from_file_location("pc", "scripts/pcapng-streams.py")
pc = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pc)


def collect(path: str):
    """Return {stream_key: [(ts_us, seq, payload), ...]} with payloads in capture order."""
    buf = open(path, "rb").read()
    streams: dict[tuple, list] = defaultdict(list)
    for ts_us, linktype, frame in pc.iter_packets(buf):
        parsed = pc.parse_eth_ip_tcp(frame, linktype)
        if not parsed:
            continue
        src, dst, sport, dport, seq, payload = parsed
        if not payload:
            continue
        streams[(src, sport, dst, dport)].append((ts_us, seq, payload))
    return streams


def timeline(chunks):
    """Yield (ts_us, byte) in reassembled order, tolerating retransmits."""
    chunks = sorted(chunks, key=lambda c: c[1])
    if not chunks:
        return
    base = chunks[0][1]
    cursor = 0  # bytes emitted
    for ts, seq, payload in chunks:
        rel = (seq - base) & 0xFFFFFFFF
        if rel + len(payload) <= cursor:
            continue  # pure retransmit
        if rel < cursor:
            payload = payload[cursor - rel :]
            rel = cursor
        if rel > cursor + 4_000_000:
            continue  # out of order hole we cannot fill
        for _ in range(rel - cursor):
            yield ts, None
        for b in payload:
            yield ts, b
        cursor = rel + len(payload)


def main(argv: list[str]) -> int:
    if len(argv) < 3:
        print(__doc__)
        return 2
    path, cport = argv[1], int(argv[2])
    streams = collect(path)

    # client -> server (commands) and server -> client (FRAM) for this port
    cli = srv = None
    for key in streams:
        src, sport, dst, dport = key
        if sport == cport:
            cli = key
        if dport == cport:
            srv = key
    if not cli or not srv:
        print("could not find both directions for port", cport)
        return 1

    print(f"client stream {cli}: {len(streams[cli])} pkts")
    print(f"server stream {srv}: {len(streams[srv])} pkts")

    # ---- command timeline ----
    cmds = []
    text = bytearray()
    times = []
    for ts, b in timeline(streams[cli]):
        if b is None:
            continue
        text.append(b)
        times.append(ts)
        if b == 0:
            raw = bytes(text[:-1])
            cmds.append((times[0], raw))
            text.clear()
            times.clear()
    print(f"\n=== client commands: {len(cmds)}")
    t0 = cmds[0][0] if cmds else 0
    kinds = Counter()
    prev = None
    gaps = []
    for ts, raw in cmds:
        s = raw.decode("latin-1", "replace")
        head = s.split(" ")[0] if s else ""
        kinds[head] += 1
        if prev is not None:
            gaps.append((ts - prev) / 1000.0)
        prev = ts
    for k, v in kinds.most_common():
        print(f"  {k:<14} x{v}")
    if gaps:
        gaps_sorted = sorted(gaps)
        print(f"  command interval ms: min={gaps_sorted[0]:.1f} p50={gaps_sorted[len(gaps_sorted)//2]:.1f} "
              f"p90={gaps_sorted[int(len(gaps_sorted)*0.9)]:.1f} max={gaps_sorted[-1]:.1f}")

    print("\n=== first 40 commands (t+ms, text)")
    for ts, raw in cmds[:40]:
        print(f"  {(ts-t0)/1000:>9.1f}  {raw[:64].decode('latin-1','replace')}")

    # ---- FRAM timeline on server side ----
    frams = []  # (ts_us, offset, size, ch, status)
    data = bytearray()
    dts = []
    for ts, b in timeline(streams[srv]):
        if b is None:
            continue
        data.append(b)
        dts.append(ts)
    raw = bytes(data)
    print(f"\n=== server payload {len(raw)} bytes")

    pos = 0
    while True:
        i = raw.find(b"FRAM", pos)
        if i < 0:
            break
        if i + 8 <= len(raw):
            ch = raw[i + 4]
            status = struct.unpack_from(">H", raw, i + 6)[0]
            frams.append((dts[i] if i < len(dts) else 0, i, ch, status))
        pos = i + 4
    print(f"  FRAM markers: {len(frams)}")

    if frams:
        # size = distance to next FRAM
        sizes = []
        for n in range(len(frams) - 1):
            sizes.append(frams[n + 1][1] - frams[n][1])
        if sizes:
            ss = sorted(sizes)
            print(f"  FRAM size bytes: min={ss[0]} p50={ss[len(ss)//2]} p90={ss[int(len(ss)*0.9)]} max={ss[-1]}")
            big = sum(1 for s in sizes if s > 5000)
            print(f"  frames >5000B (keyframes): {big}/{len(sizes)} = {100*big/len(sizes):.1f}%")
        gaps = [(frams[n + 1][0] - frams[n][0]) / 1000.0 for n in range(len(frams) - 1)]
        if gaps:
            gs = sorted(gaps)
            print(f"  FRAM interval ms: min={gs[0]:.2f} p50={gs[len(gs)//2]:.2f} "
                  f"p90={gs[int(len(gs)*0.9)]:.2f} max={gs[-1]:.2f}")
            fast = sum(1 for g in gaps if g < 1.0)
            print(f"  bursts (<1ms apart): {fast}/{len(gaps)} = {100*fast/len(gaps):.1f}%")
        chans = Counter(f[2] for f in frams)
        print(f"  channels seen: {sorted(chans.items())}")
        st = Counter(f[3] for f in frams)
        print(f"  status words: {[(hex(k), v) for k, v in st.most_common(6)]}")

    # ---- READFILE -> next FRAM latency ----
    read_ts = [ts for ts, raw2 in cmds if raw2.startswith(b"READFILE")]
    fram_ts = [f[0] for f in frams]
    if read_ts and fram_ts:
        lat = []
        j = 0
        for rt in read_ts:
            while j < len(fram_ts) and fram_ts[j] < rt:
                j += 1
            if j < len(fram_ts):
                lat.append((fram_ts[j] - rt) / 1000.0)
        if lat:
            ls = sorted(lat)
            print(f"\n=== READFILE -> FRAM latency ms (n={len(lat)})")
            print(f"  min={ls[0]:.2f} p50={ls[len(ls)//2]:.2f} p90={ls[int(len(ls)*0.9)]:.2f} max={ls[-1]:.2f}")
        print(f"  READFILE count={len(read_ts)} FRAM count={len(fram_ts)} ratio={len(fram_ts)/max(1,len(read_ts)):.2f}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
