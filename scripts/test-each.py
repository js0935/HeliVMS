"""Run each test project separately (avoids Storage/Recording resource contention).

Adds a temporary xunit.runner.json with parallel disabled in each output dir,
because the existing Recording timing assertions are flaky under xUnit's default
parallel execution. The config file is removed afterwards; nothing in src/ is touched.

Usage: python scripts/test-each.py [project-name ...]
"""
from __future__ import annotations

import json
import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CONFIG = {"parallelizeTestCollections": False, "maxParallelThreads": 1}

DEFAULT_PROJECTS = [
    "HeliVMS.Alarms.Tests",
    "HeliVMS.Api.Tests",
    "HeliVMS.App.Tests",
    "HeliVMS.Devices.Tests",
    "HeliVMS.ExportVerify.Tests",
    "HeliVMS.LicenseProducer.Tests",
    "HeliVMS.Licensing.Tests",
    "HeliVMS.Media.Tests",
    "HeliVMS.Qctek.Tests",
    "HeliVMS.Recording.Tests",
    "HeliVMS.Rtc.Tests",
    "HeliVMS.Shared.Tests",
    "HeliVMS.Storage.Tests",
]


def main(argv: list[str]) -> int:
    projects = argv[1:] or DEFAULT_PROJECTS
    env = dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en")
    results = []
    for name in projects:
        csproj = ROOT / "tests" / name / f"{name}.csproj"
        out = ROOT / "tests" / name / "bin" / "Release" / "net10.0"
        cfg = out / "xunit.runner.json"
        cfg.write_text(json.dumps(CONFIG), encoding="utf-8")
        print(f"\n===== {name} =====", flush=True)
        proc = subprocess.run(
            [
                "dotnet", "test", str(csproj), "-c", "Release", "--nologo", "-v", "q",
            ],
            cwd=ROOT, env=env, capture_output=True, text=True, encoding="utf-8", errors="replace",
        )
        tail = (proc.stdout + proc.stderr).strip().splitlines()[-6:]
        for line in tail:
            print("   " + line, flush=True)
        results.append((name, proc.returncode))
        try:
            cfg.unlink()
        except OSError:
            pass

    print("\n===== SUMMARY =====", flush=True)
    failed = [n for n, rc in results if rc != 0]
    for name, rc in results:
        print(f"  {'OK ' if rc == 0 else 'FAIL'} {name}")
    print(f"total={len(results)} failed={len(failed)}")
    return 1 if failed else 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
