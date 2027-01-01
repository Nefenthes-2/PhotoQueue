"""Rebuild the .NET simulator, run its tests, then compare the entire confirmation run."""
from pathlib import Path
import argparse
import csv
from itertools import zip_longest
import os
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
MODEL = ROOT / "simulator"
REFERENCE = ROOT / "experiments" / "model" / "runs.csv"


def dotnet(*args):
    env = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1",
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1")
    subprocess.run(["dotnet", *args], cwd=MODEL, check=True, env=env)


def compare(output):
    with REFERENCE.open(encoding="utf-8-sig", newline="") as src, \
            (output / "runs.csv").open(encoding="utf-8-sig", newline="") as actual:
        count = 0
        for line, (a, b) in enumerate(zip_longest(csv.reader(src), csv.reader(actual)), 1):
            if a != b:
                raise ValueError(f"runs.csv line {line}: expected {a}, got {b}")
            count += 1
        if count != 12801:
            raise ValueError(f"Expected a header and 12,800 runs, got {count} lines")
    print("Matched all 12,800 rows, including all six sensitivity scenarios.")


def generate(output):
    dotnet("src/PhotoQueue.Bounds/bin/Release/net9.0/PhotoQueue.Bounds.dll", "confirm",
           "configs/confirm.json", "configs/ceiling.json", str(output))
    compare(output)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--tests-only", action="store_true", help="Build and run tests only")
    mode.add_argument("--out", type=Path, help="Keep logs in a new directory")
    args = parser.parse_args()
    if args.out and args.out.exists():
        parser.error("--out must be a new directory")
    dotnet("build", "PhotoQueue.sln", "-c", "Release", "-m:1", "-p:BuildInParallel=false",
           "-p:UseSharedCompilation=false", "--disable-build-servers")
    dotnet("tests/PhotoQueue.Tests/bin/Release/net9.0/PhotoQueue.Tests.dll")
    if args.tests_only:
        return
    if args.out:
        output = args.out.resolve()
        output.mkdir(parents=True)
        generate(output)
    else:
        with tempfile.TemporaryDirectory(prefix="photoqueue-") as work:
            generate(Path(work))


if __name__ == "__main__":
    main()
