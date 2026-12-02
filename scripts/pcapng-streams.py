"""Minimal pcapng reader + TCP stream reassembler for the QCC/QCV8001 golden capture.

No third-party dependencies. Supports Section Header, Interface Description,
Enhanced Packet, Simple Packet and Packet blocks; Ethernet / IPv4 / IPv6 / TCP.

Usage:
    python scripts/pcapng-streams.py <capture.pcapng> [--port 5171] [--list]

    --list        only print the per-stream summary table
    --port N      restrict to streams where either side uses port N
    --dump ID     hex+ascii dump of stream ID payload
    --frames ID   parse FRAM records of stream ID and print timing
"""
from __future__ import annotations

import struct
import sys
from collections import defaultdict


class Reader:
    def __init__(self, buf: bytes) -> None:
        self.buf = buf
        self.pos = 0

    def u16(self) -> int:
        v = struct.unpack_from("<H", self.buf, self.pos)[0]
        self.pos += 2
        return v

    def u32(self) -> int:
        v = struct.unpack_from("<I", self.buf, self.pos)[0]
        self.pos += 4
        return v

    def take(self, n: int) -> bytes:
        v = self.buf[self.pos : self.pos + n]
        self.pos += n
        return v


def iter_packets(buf: bytes):
    """Yield (timestamp_us, linktype, frame_bytes) for every packet in the file."""
    r = Reader(buf)
    linktypes: list[int] = []
    if_tsresol: list[int] = []
    while r.pos + 12 <= len(buf):
        block_start = r.pos
        block_type = r.u32()
        block_len = r.u32()
        if block_len < 12 or block_start + block_len > len(buf):
            break
        body_start = block_start + 8
        body_end = block_start + block_len - 4  # trailing block_len
        if block_type == 0x0A0D0D0A:  # Section Header
            linktypes = []
            if_tsresol = []
            r.pos = block_start + block_len
            continue
        if block_type == 0x00000001:  # Interface Description
            lt = struct.unpack_from("<H", buf, body_start)[0]
            linktypes.append(lt)
            resol = 6  # default: microseconds
            opt_pos = body_start + 8
            while opt_pos + 4 <= body_end:
                code, olen = struct.unpack_from("<HH", buf, opt_pos)
                if code == 0:
                    break
                if code == 9 and olen >= 1:  # if_tsresol
                    resol = buf[opt_pos + 4]
                opt_pos += 4 + olen + ((4 - olen % 4) % 4)
            if_tsresol.append(resol)
            r.pos = block_start + block_len
            continue
        if block_type == 0x00000006:  # Enhanced Packet
            iface, ts_hi, ts_lo, cap_len, _orig = struct.unpack_from("<IIIII", buf, body_start)
            ts = (ts_hi << 32) | ts_lo
            resol = if_tsresol[iface] if iface < len(if_tsresol) else 6
            divisor = 10 ** resol if resol else 1_000_000
            ts_us = ts * 1_000_000 // divisor
            data = buf[body_start + 20 : body_start + 20 + cap_len]
            yield ts_us, linktypes[iface] if iface < len(linktypes) else 1, data
            r.pos = block_start + block_len
            continue
        if block_type == 0x00000003:  # Simple Packet
            orig_len = struct.unpack_from("<I", buf, body_start)[0]
            data = buf[body_start + 4 : min(body_start + 4 + orig_len, body_end)]
            yield 0, linktypes[0] if linktypes else 1, data
            r.pos = block_start + block_len
            continue
        r.pos = block_start + block_len


def parse_eth_ip_tcp(frame: bytes, linktype: int = 1):
    """Return (src_ip, dst_ip, sport, dport, seq, payload) or None."""
    if linktype == 0:  # BSD loopback: 4-byte AF family header
        if len(frame) < 4:
            return None
        frame = frame[4:]
        linktype = 1
        ethertype = 0x0800 if len(frame) >= 1 and (frame[0] >> 4) == 4 else 0x86DD
        off = 0
        if ethertype == 0x0800:
            ihl = (frame[0] & 0x0F) * 4
            proto = frame[9]
            if proto != 6:
                return None
            src = ".".join(str(b) for b in frame[12:16])
            dst = ".".join(str(b) for b in frame[16:20])
            total_len = struct.unpack_from(">H", frame, 2)[0]
            tcp_off = ihl
            tcp_end = total_len
        else:
            return None
        if len(frame) < tcp_off + 20:
            return None
        sport, dport = struct.unpack_from(">HH", frame, tcp_off)
        seq = struct.unpack_from(">I", frame, tcp_off + 4)[0]
        data_off = (frame[tcp_off + 12] >> 4) * 4
        payload = frame[tcp_off + data_off : tcp_end] if tcp_end <= len(frame) else frame[tcp_off + data_off :]
        return src, dst, sport, dport, seq, payload

    if len(frame) < 14:
        return None
    ethertype = struct.unpack_from(">H", frame, 12)[0]
    off = 14
    if ethertype == 0x8100:  # VLAN
        ethertype = struct.unpack_from(">H", frame, 16)[0]
        off = 18
    if ethertype == 0x0800:
        ihl = (frame[off] & 0x0F) * 4
        proto = frame[off + 9]
        if proto != 6:
            return None
        src = ".".join(str(b) for b in frame[off + 12 : off + 16])
        dst = ".".join(str(b) for b in frame[off + 16 : off + 20])
        total_len = struct.unpack_from(">H", frame, off + 2)[0]
        tcp_off = off + ihl
        tcp_end = off + total_len
    elif ethertype == 0x86DD:
        proto = frame[off + 6]
        if proto != 6:
            return None
        src = frame[off + 8 : off + 24].hex()
        dst = frame[off + 24 : off + 40].hex()
        tcp_off = off + 40
        tcp_end = len(frame)
    else:
        return None
    if len(frame) < tcp_off + 20:
        return None
    sport, dport = struct.unpack_from(">HH", frame, tcp_off)
    seq = struct.unpack_from(">I", frame, tcp_off + 4)[0]
    data_off = (frame[tcp_off + 12] >> 4) * 4
    payload = frame[tcp_off + data_off : tcp_end] if tcp_end <= len(frame) else frame[tcp_off + data_off :]
    return src, dst, sport, dport, seq, payload


def main(argv: list[str]) -> int:
    if len(argv) < 2:
        print(__doc__)
        return 2
    path = argv[1]
    only_port = None
    list_only = "--list" in argv
    dump_id = None
    frames_id = None
    for i, a in enumerate(argv):
        if a == "--port" and i + 1 < len(argv):
            only_port = int(argv[i + 1])
        if a == "--dump" and i + 1 < len(argv):
            dump_id = int(argv[i + 1])
        if a == "--frames" and i + 1 < len(argv):
            frames_id = int(argv[i + 1])

    with open(path, "rb") as fh:
        buf = fh.read()
    print(f"file={path} bytes={len(buf)}")

    # stream key -> list of (ts_us, seq, payload)
    streams: dict[tuple, list] = defaultdict(list)
    first_ts = {}
    last_ts = {}
    npkt = 0
    for ts_us, linktype, frame in iter_packets(buf):
        npkt += 1
        parsed = parse_eth_ip_tcp(frame, linktype)
        if not parsed:
            continue
        src, dst, sport, dport, seq, payload = parsed
        if not payload:
            continue
        if only_port is not None and only_port not in (sport, dport):
            continue
        key = (src, sport, dst, dport)
        streams[key].append((ts_us, seq, payload))
        first_ts.setdefault(key, ts_us)
        last_ts[key] = ts_us
    print(f"packets={npkt} tcp_streams_with_payload={len(streams)}")

    order = sorted(streams.items(), key=lambda kv: -sum(len(p) for _, _, p in kv[1]))
    print(f"\n{'id':>3} {'src':>22} {'dst':>22} {'pkts':>5} {'bytes':>10} {'dur_s':>8}")
    for idx, (key, chunks) in enumerate(order):
        src, sport, dst, dport = key
        total = sum(len(p) for _, _, p in chunks)
        dur = (last_ts[key] - first_ts[key]) / 1e6
        print(f"{idx:>3} {src+':'+str(sport):>22} {dst+':'+str(dport):>22} {len(chunks):>5} {total:>10} {dur:>8.2f}")

    def reassemble(chunks):
        # order by seq with wrap tolerance; QCC streams are short-lived so wrap is rare
        chunks = sorted(chunks, key=lambda c: c[1])
        out = bytearray()
        base = None
        for ts, seq, payload in chunks:
            if base is None:
                base = seq
                out += payload
                continue
            rel = (seq - base) & 0xFFFFFFFF
            if rel < len(out):
                overlap = len(out) - rel
                if overlap < len(payload):
                    out += payload[overlap:]
            elif rel < len(out) + 1_000_000:
                out += b"\x00" * (rel - len(out))
                out += payload
        return bytes(out)

    if dump_id is not None:
        key, chunks = order[dump_id]
        data = reassemble(chunks)
        print(f"\n== stream {dump_id} {key} reassembled={len(data)} bytes")
        printable = sum(1 for b in data[:4096] if 32 <= b < 127 or b in (9, 10, 13))
        print(f"printable_ratio(first 4096)={printable/min(len(data),4096):.2f}")
        print("---- first 2048 bytes (hex+ascii) ----")
        for off in range(0, min(len(data), 2048), 16):
            chunk = data[off : off + 16]
            hexpart = " ".join(f"{b:02x}" for b in chunk)
            asciipart = "".join(chr(b) if 32 <= b < 127 else "." for b in chunk)
            print(f"{off:08x}  {hexpart:<47}  {asciipart}")

    if frames_id is not None:
        key, chunks = order[frames_id]
        data = reassemble(chunks)
        print(f"\n== FRAM timing for stream {frames_id} {key} ({len(data)} bytes)")
        pos = 0
        idx = 0
        stamps = []
        while True:
            i = data.find(b"FRAM", pos)
            if i < 0:
                break
            # FRAM + u8 channel + u8 status(hi) ... layout per docs: 8B header then media header
            if i + 8 <= len(data):
                ch = data[i + 4]
                status = struct.unpack_from(">H", data, i + 6)[0] if i + 8 <= len(data) else 0
                stamps.append((i, ch, status))
            idx += 1
            pos = i + 4
        print(f"fram_markers={len(stamps)}")
        for i, ch, status in stamps[:20]:
            print(f"  off={i} ch={ch} status=0x{status:04x}")
        if len(stamps) > 20:
            print(f"  ... {len(stamps)-20} more")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
