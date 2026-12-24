"""Summarize a Windows minidump (MDMP) without WinDbg.

Why this exists
---------------
QCC's player process (`QC_Playback.exe`) writes `C:\\QCTek\\QCC\\log\\Crash.dmp`
when it crashes. The operator playbook (`docs/QCC-A1-REPRO-PLAYBOOK.md`) needs
two facts before anyone can blame OOM or the HeliVMS server:

  * which process crashed and with what exception;
  * whether the crash thread was in QCC, a Windows DLL, or an allocator failure.

This script reads the MDMP streams with the Python standard library only
(no dbghelp/cdb/WinDbg required): SystemInfo, MiscInfo, ModuleList,
Exception, ThreadList and the crash thread's stack bytes. It prints the
exception code, the module+offset containing the faulting RIP, the access
type/fault address for access violations, and module hits found on the
crashing thread's stack.

Usage:
    python scripts/qcc-crash-dump-summary.py C:\\QCTek\\QCC\\log\\Crash.dmp
"""
from __future__ import annotations

import argparse
import datetime
import struct
import sys
from pathlib import Path

STREAM_THREAD_LIST = 3
STREAM_MODULE_LIST = 4
STREAM_EXCEPTION = 6
STREAM_SYSTEM_INFO = 7
STREAM_MEMORY64_LIST = 9
STREAM_MISC_INFO = 15

EXCEPTION_NAMES = {
    0xC0000005: "EXCEPTION_ACCESS_VIOLATION",
    0xC00000FD: "EXCEPTION_STACK_OVERFLOW",
    0xC0000409: "EXCEPTION_STACK_BUFFER_OVERRUN",
    0xC0000374: "STATUS_HEAP_CORRUPTION",
    0xE06D7363: "C++ exception (MSVC)",
    0xC0000008: "EXCEPTION_INVALID_HANDLE",
    0x80000003: "EXCEPTION_BREAKPOINT",
}


def read_streams(data: bytes) -> dict[int, tuple[int, int]]:
    if data[:4] != b"MDMP":
        raise SystemExit("not a minidump (missing MDMP signature)")
    _, _, count, directory_rva, _, _, _ = struct.unpack_from("<4sIIIIII", data, 0)
    streams: dict[int, tuple[int, int]] = {}
    for i in range(count):
        stream_type, size, rva = struct.unpack_from("<III", data, directory_rva + i * 12)
        if stream_type and stream_type not in streams:
            streams[stream_type] = (size, rva)
    return streams


def read_modules(data: bytes, streams: dict[int, tuple[int, int]]) -> list[tuple[int, int, str]]:
    if STREAM_MODULE_LIST not in streams:
        return []
    _, rva = streams[STREAM_MODULE_LIST]
    count = struct.unpack_from("<I", data, rva)[0]
    off = rva + 4
    modules = []
    for _ in range(count):
        base, size, _, _, name_rva = struct.unpack_from("<QIIII", data, off)
        off += 108  # MINIDUMP_MODULE (x64/x86; BaseOfImage is ULONG64)
        name_len = struct.unpack_from("<I", data, name_rva)[0]
        name = data[name_rva + 4:name_rva + 4 + name_len].decode("utf-16le", "replace")
        modules.append((base, size, name))
    return modules


def module_of(modules: list[tuple[int, int, str]], address: int) -> tuple[str, int] | None:
    for base, size, name in modules:
        if base <= address < base + size:
            return name, address - base
    return None


def format_module(modules: list[tuple[int, int, str]], address: int) -> str:
    hit = module_of(modules, address)
    if not hit:
        return f"{address:#018x}"
    name, offset = hit
    return f"{Path(name).name}+0x{offset:x} ({name})"


def parse_exception(data: bytes, streams: dict[int, tuple[int, int]]):
    if STREAM_EXCEPTION not in streams:
        return None
    _, rva = streams[STREAM_EXCEPTION]
    thread_id, _ = struct.unpack_from("<II", data, rva)
    off = rva + 8
    code, flags, _, address, nparams, _ = struct.unpack_from("<IIQQII", data, off)
    params = struct.unpack_from("<15Q", data, off + 32)
    ctx_size, ctx_rva = struct.unpack_from("<II", data, off + 32 + 15 * 8)
    rsp = rbp = rip = None
    if ctx_size >= 0x100 and ctx_rva:
        rsp = struct.unpack_from("<Q", data, ctx_rva + 0x98)[0]
        rbp = struct.unpack_from("<Q", data, ctx_rva + 0xA0)[0]
        rip = struct.unpack_from("<Q", data, ctx_rva + 0xF8)[0]
    return {
        "thread_id": thread_id,
        "code": code,
        "flags": flags,
        "address": address,
        "nparams": nparams,
        "params": params[:nparams],
        "rsp": rsp,
        "rbp": rbp,
        "rip": rip,
    }


def parse_threads(data: bytes, streams: dict[int, tuple[int, int]]):
    if STREAM_THREAD_LIST not in streams:
        return []
    _, rva = streams[STREAM_THREAD_LIST]
    count = struct.unpack_from("<I", data, rva)[0]
    off = rva + 4
    threads = []
    for _ in range(count):
        tid, _, _, _, _, stack_start, stack_size, stack_rva, _, ctx_rva = struct.unpack_from(
            "<IIIIQQIIII", data, off
        )
        off += 48
        threads.append({
            "tid": tid,
            "stack_start": stack_start,
            "stack_size": stack_size,
            "stack_rva": stack_rva,
            "ctx_rva": ctx_rva,
        })
    return threads


def parse_memory64(data: bytes, streams: dict[int, tuple[int, int]]):
    """Return [(start, size, file_offset)] for Memory64List, or []."""
    if STREAM_MEMORY64_LIST not in streams:
        return []
    _, rva = streams[STREAM_MEMORY64_LIST]
    count, base_rva = struct.unpack_from("<QQ", data, rva)
    off = rva + 16
    cur = base_rva
    regions = []
    for _ in range(count):
        start, size = struct.unpack_from("<QQ", data, off)
        off += 16
        regions.append((start, size, cur))
        cur += size
    return regions


def read_memory(data: bytes, regions, address: int, length: int) -> bytes:
    for start, size, file_offset in regions:
        if start <= address < start + size:
            end = min(address + length, start + size)
            return data[file_offset + (address - start):file_offset + (end - start)]
    return b""


def stack_hits(stack: bytes, rsp_offset: int, modules: list[tuple[int, int, str]], limit: int = 30):
    hits = []
    for i in range(max(0, rsp_offset), max(0, len(stack) - 8), 8):
        value = struct.unpack_from("<Q", stack, i)[0]
        hit = module_of(modules, value)
        if hit:
            name, mod_off = hit
            hits.append((i, value, Path(name).name, mod_off))
            if len(hits) >= limit:
                break
    return hits


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Summarize a Windows minidump (MDMP).")
    parser.add_argument("dump", help="path to Crash.dmp")
    parser.add_argument("--stack-hits", type=int, default=30, help="max stack module hits to print")
    args = parser.parse_args(argv)

    path = Path(args.dump)
    data = path.read_bytes()
    streams = read_streams(data)

    _, _, _, _, _, timestamp, _ = struct.unpack_from("<4sIIIIII", data, 0)
    when = datetime.datetime.fromtimestamp(timestamp, datetime.timezone.utc)
    print(f"dump: {path} ({len(data):,} bytes)")
    print(f"timestamp: {when.isoformat()} (local {when.astimezone().isoformat()})")

    if STREAM_SYSTEM_INFO in streams:
        _, rva = streams[STREAM_SYSTEM_INFO]
        arch, _, _, ncpu, _, major, minor, build, _, _, _, _ = struct.unpack_from(
            "<HHHBBIIIIIHH", data, rva
        )
        print(f"system: arch={arch} cpus={ncpu} version={major}.{minor}.{build}")

    if STREAM_MISC_INFO in streams:
        _, rva = streams[STREAM_MISC_INFO]
        size_of_info, flags, pid, create_time, _, _ = struct.unpack_from("<IIIIII", data, rva)
        created = datetime.datetime.fromtimestamp(create_time, datetime.timezone.utc)
        print(f"process: pid={pid} created={created.isoformat()} misc_size={size_of_info} flags=0x{flags:x}")

    modules = read_modules(data, streams)
    exes = [Path(name).name for base, size, name in modules if name.lower().endswith(".exe")]
    print(f"modules: {len(modules)} exe={', '.join(exes)}")

    exception = parse_exception(data, streams)
    if exception:
        code = exception["code"]
        name = EXCEPTION_NAMES.get(code, "unknown")
        print()
        print(f"exception: 0x{code:08x} {name} flags=0x{exception['flags']:x}")
        print(f"  thread: {exception['thread_id']}")
        print(f"  rip: {exception['address']:#018x} -> {format_module(modules, exception['address'])}")
        print(f"  rsp: {exception['rsp']:#018x} rbp: {exception['rbp']:#018x}")
        if code == 0xC0000005 and len(exception["params"]) >= 2:
            access = {0: "read", 1: "write", 8: "execute"}.get(exception["params"][0], str(exception["params"][0]))
            print(f"  access: {access} fault_address={exception['params'][1]:#018x}")
        elif exception["params"]:
            print("  params: " + " ".join(f"{p:#x}" for p in exception["params"]))

        threads = parse_threads(data, streams)
        thread = next((t for t in threads if t["tid"] == exception["thread_id"]), None)
        if thread:
            stack = b""
            if thread["stack_rva"] and thread["stack_size"]:
                stack = data[thread["stack_rva"]:thread["stack_rva"] + thread["stack_size"]]
            if not stack:
                stack = read_memory(data, parse_memory64(data, streams), thread["stack_start"], thread["stack_size"])
            print(f"  stack: start={thread['stack_start']:#x} size={thread['stack_size']} bytes_read={len(stack)}")
            rsp_offset = 0
            if exception["rsp"] and thread["stack_start"] <= exception["rsp"] < thread["stack_start"] + thread["stack_size"]:
                rsp_offset = exception["rsp"] - thread["stack_start"]
            print(f"  stack module hits from rsp (first {args.stack_hits}):")
            for off, value, mod_name, mod_off in stack_hits(stack, rsp_offset, modules, args.stack_hits):
                print(f"    rsp+0x{off - rsp_offset:04x}  {value:#018x}  {mod_name}+0x{mod_off:x}")

    return 0


if __name__ == "__main__":
    sys.exit(main())
