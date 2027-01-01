"""Check local Markdown links and Lean source references in the Git tree."""
from pathlib import Path
import re
import subprocess
from urllib.parse import unquote, urlsplit

ROOT = Path(__file__).resolve().parents[1]


def main():
    tracked = subprocess.check_output(["git", "ls-files", "-z"], cwd=ROOT).decode("utf-8").split("\0")
    files = set(tracked) - {""}
    dirs = {p.as_posix() for f in files for p in Path(f).parents}
    if not {"README.md", "README.en.md", "CITATION.cff", "LICENSE"} <= files:
        raise ValueError("Missing publication metadata")
    count = 0
    for name in sorted(files):
        if not name.endswith(".md"):
            continue
        page = ROOT / name
        body = page.read_text(encoding="utf-8-sig")
        for label, raw in re.findall(r"\[([^\]\n]*)\]\(([^)\n]+)\)", body):
            link = urlsplit(raw)
            if link.scheme in {"https", "http", "mailto"}:
                continue
            if link.scheme or link.netloc or raw.startswith("/"):
                raise ValueError(f"{name}: unexpected URL {raw}")
            rel = (page.parent / unquote(link.path)).resolve().relative_to(ROOT).as_posix() if link.path else name
            if rel not in files | dirs:
                raise ValueError(f"{name}: missing {raw}")
            if link.fragment:
                dest = (ROOT / rel).read_text(encoding="utf-8-sig")
                if rel.endswith(".lean"):
                    if not re.fullmatch(r"L\d+", link.fragment):
                        raise ValueError(f"{name}: invalid line {raw}")
                    n = int(link.fragment[1:])
                    decl = dest.splitlines()[n - 1]
                    match = re.search(r"\b(?:theorem|lemma)\s+([^\s(:{]+)", decl)
                    if not match:
                        raise ValueError(f"{name}: expected theorem at {raw}")
                    if "." in label and not label.strip("`").endswith("." + match[1]):
                        raise ValueError(f"{name}: stale declaration name at {raw}")
                elif rel.endswith(".md"):
                    anchor = unquote(link.fragment)
                    headings = {re.sub(r"[^\w -]", "", x.lower()).replace(" ", "-")
                                for x in re.findall(r"^#+ (.+)$", dest, re.MULTILINE)}
                    if anchor not in headings:
                        raise ValueError(f"{name}: missing heading {raw}")
            count += 1
    print(f"Checked {count} local Markdown links and figure references against the Git tree.")


if __name__ == "__main__":
    main()
