"""Dump PE export tables for the QCTek playback stack.

Usage:
    python scripts/rea-exports.py [dll ...]

With no arguments, scans the QCC/QCV8001 playback-related DLLs.
"""
from __future__ import annotations

import os
import sys

import pefile

DEFAULT_TARGETS = [
    r"C:\QCTek\QCC\bin_release\QC_IPCAM_Aver.dll",
    r"C:\QCTek\QCC\bin_release\QC_RM_Player.dll",
    r"C:\QCTek\QCC\bin_release\QC_Player.dll",
    r"C:\QCTek\QCC\bin_release\QC_Media.dll",
    r"C:\QCTek\QCC\bin_release\QC_Stream.dll",
    r"C:\QCTek\QCC\bin_release\QC_Playback.exe",
    r"C:\QCTek\QCC\bin_release\QCC.exe",
]


def dump(path: str) -> None:
    pe = pefile.PE(path, fast_load=True)
    pe.parse_data_directories(
        directories=[pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_EXPORT"]]
    )
    symbols = []
    exports = getattr(pe, "DIRECTORY_ENTRY_EXPORT", None)
    if exports is not None:
        for entry in exports.symbols:
            symbols.append(entry.name.decode("ascii", "replace") if entry.name else f"ord{entry.ordinal}")
    print(f"\n== {os.path.basename(path)} exports={len(symbols)}")
    for i in range(0, len(symbols), 6):
        print("   " + ", ".join(symbols[i : i + 6]))


def main(argv: list[str]) -> int:
    targets = argv[1:] or DEFAULT_TARGETS
    for path in targets:
        try:
            dump(path)
        except Exception as exc:  # noqa: BLE001 - report and continue
            print(f"{path}: ERR {exc}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
