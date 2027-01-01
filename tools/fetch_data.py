"""Download PhotoQueue v1.0.0 research data and validate it before use."""
from argparse import ArgumentParser
import hashlib
import json
from pathlib import Path
import shutil
import sys
import tempfile
from urllib.request import Request, urlopen

ROOT = Path(__file__).resolve().parents[1]
BASE = "https://github.com/Nefenthes-2/PhotoQueue/releases/download/v1.0.0/"
CHUNK = 1024 * 1024


def copy_checked(source, dest, entry):
    hash_value = hashlib.sha256()
    size = 0
    while chunk := source.read(CHUNK):
        size += len(chunk)
        if size > entry["bytes"]:
            raise ValueError(f"{entry['asset']} exceeds its recorded length")
        hash_value.update(chunk)
        if dest is not None:
            dest.write(chunk)
    if size != entry["bytes"] or hash_value.hexdigest() != entry["sha256"]:
        raise ValueError(f"Incorrect size or SHA-256 for {entry['asset']}")


def process(entry, offline):
    target = ROOT / entry["path"]
    if not target.resolve().is_relative_to(ROOT / "experiments") or target.suffix != ".zip":
        raise ValueError(f"Unexpected data path: {target}")
    asset = entry["asset"]
    if not asset.isascii() or not all(c.isalnum() or c in ".-_" for c in asset) or not asset.endswith(".zip"):
        raise ValueError("Invalid asset name")
    if target.exists():
        with target.open("rb") as src:
            copy_checked(src, None, entry)
    elif offline:
        raise FileNotFoundError(f"Missing {target}")
    else:
        print(f"Downloading {asset} ({entry['bytes']:,} bytes)", flush=True)
        request = Request(BASE + asset, headers={"User-Agent": "PhotoQueue/1.0.0"})
        with tempfile.TemporaryFile() as staging:
            with urlopen(request, timeout=90) as src:
                copy_checked(src, staging, entry)
            staging.seek(0)
            with target.open("xb") as dst:
                shutil.copyfileobj(staging, dst)
    print(f"Verified {entry['path']}")


def main():
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("--fixtures", action="store_true", help="Also fetch the 550 synthetic input images")
    parser.add_argument("--history", action="store_true", help="Include the optional Studio 1.0 logs")
    parser.add_argument("--offline", action="store_true", help="Verify existing archives without connecting")
    args = parser.parse_args()
    assets = json.loads((ROOT / "experiments/assets.json").read_text(encoding="utf-8"))
    for entry in assets:
        if "fixtures" in entry["asset"] and not args.fixtures:
            continue
        if "history" in entry["asset"] and not args.history:
            continue
        process(entry, args.offline)


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError) as exc:
        sys.exit(f"Download or verification failed: {exc}")
