"""Locate ASCII command tokens inside the reassembled client stream, with timestamps.

The QCV8001 playback channel interleaves binary blocks (QCTEK_RM auth, 0x90 bytes)
with NUL-terminated text commands, so naive NUL splitting shreds the stream.
This scans for known command words and reports their byte offset + arrival time.
"""
from __future__ import annotations

import importlib.util
import sys
from collections import Counter

spec = importlib.util.spec_from_file_location("pc", "scripts/pcapng-streams.py")
pc = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pc)

WORDS = [
    b"QCTEK_RM",
    b"GET_CONFIG_QCTEK",
    b"GET_AUTH_USER",
    b"GET_NCHANNEL",
    b"GET_MONTH_DATE",
    b"CATALOG",
    b"OPENFILE",
    b"OPENSECOND",
    b"SEEKFILE",
    b"READFILE",
    b"CLOSEFILE",
    b"GET_REC_DAYS",
    b"SEARCH_EVENT",
    b"GET_SDK_RECINFO",
    b"CHECK_SERVER_VERSION",
    b"NO DATA",
    b"NEXT",
    b"PREV",
]


def collect(path, port):
    buf = open(path, "rb").read()
    cli = srv = None
    streams = {}
    for ts_us, linktype, frame in pc.iter_packets(buf):
        parsed = pc.parse_eth_ip_tcp(frame, linktype)
        if not parsed:
            continue
        src, dst, sport, dport, seq, payload = parsed
        if not payload:
            continue
        key = (src, sport, dst, dport)
        streams.setdefault(key, []).append((ts_us, seq, payload))
        if sport == port:
            cli = key
        if dport == port:
            srv = key
    return streams.get(cli, []), streams.get(srv, [])


def timeline(chunks):
    chunks = sorted(chunks, key=lambda c: c[1])
    if not chunks:
        return b"", []
    base = chunks[0][1]
    out = bytearray()
    ts_of = []
    for ts, seq, payload in chunks:
        rel = (seq - base) & 0xFFFFFFFF
        if rel + len(payload) <= len(out):
            continue
        if rel < len(out):
            payload = payload[len(out) - rel :]
            rel = len(out)
        if rel > len(out) + 4_000_000:
            continue
        out.extend(b"\x00" * (rel - len(out)))
        ts_of.extend([ts] * (rel - len(out)))
        out.extend(payload)
        ts_of.extend([ts] * len(payload))
    return bytes(out), ts_of


def main(argv):
    path, port = argv[1], int(argv[2])
    cli, srv = collect(path, port)
    data, ts_of = timeline(cli)
    print(f"client reassembled {len(data)} bytes, {len(ts_of)} timestamps")
    t0 = ts_of[0] if ts_of else 0

    hits = []
    for w in WORDS:
        pos = 0
        while True:
            i = data.find(w, pos)
            if i < 0:
                break
            tail = data[i : i + 40].split(b"\x00")[0]
            hits.append((i, ts_of[i] if i < len(ts_of) else 0, w, tail))
            pos = i + len(w)
    hits.sort()
    print(f"\ntoken hits: {len(hits)}")
    counts = Counter(h[2] for h in hits)
    for k, v in counts.most_common():
        print(f"  {k.decode():<22} x{v}")

    print("\n=== first 60 hits (offset, t+ms, text)")
    for off, ts, w, tail in hits[:60]:
        print(f"  {off:>8} {(ts-t0)/1000:>9.1f}  {tail[:56].decode('latin-1','replace')!r}")

    # READFILE cadence using only hits inside the playback phase
    rf = [(o, t) for o, t, w, _ in hits if w == b"READFILE"]
    if rf:
        gaps = [(rf[i + 1][1] - rf[i][1]) / 1000.0 for i in range(len(rf) - 1)]
        gs = sorted(gaps)
        print(f"\n=== READFILE x{len(rf)}")
        print(f"  interval ms: min={gs[0]:.2f} p50={gs[len(gs)//2]:.2f} p90={gs[int(len(gs)*0.9)]:.2f} max={gs[-1]:.2f}")
        print(f"  first 5 at: {[round((t-t0)/1000,1) for _, t in rf[:5]]}")
        print(f"  last 5 at:  {[round((t-t0)/1000,1) for _, t in rf[-5:]]}")

    sk = [(o, t) for o, t, w, _ in hits if w == b"SEEKFILE"]
    if sk:
        print(f"\n=== SEEKFILE x{len(sk)} at: {[round((t-t0)/1000,1) for _, t in sk[:20]]}")

    print("\n=== first 900 bytes hex+ascii")
    for off in range(0, min(len(data), 900), 16):
        chunk = data[off : off + 16]
        h = " ".join(f"{b:02x}" for b in chunk)
        a = "".join(chr(b) if 32 <= b < 127 else "." for b in chunk)
        print(f"{off:08x}  {h:<47}  {a}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
