"""Extract a GitHub source tarball on Windows.

Strips the top-level folder and skips paths Windows cannot store (AlphaDefect-Public has one
file whose name contains ':' under data/training/stats_archive/, which the engine does not need).

Usage: python -I scripts/untar_github.py <archive.tar.gz> <dest_dir>
"""
import sys
import tarfile
from pathlib import Path

BAD = '<>:"|?*'


def main() -> None:
    src, dest = sys.argv[1], Path(sys.argv[2])
    skipped = []
    with tarfile.open(src, "r:gz") as tf:
        members = []
        for m in tf.getmembers():
            parts = m.name.split("/", 1)
            if len(parts) < 2 or not parts[1]:
                continue
            rel = parts[1]
            if any(c in rel for c in BAD):
                skipped.append(rel)
                continue
            m.name = rel
            members.append(m)
        tf.extractall(dest, members=members, filter="data")
    print(f"extracted {len(members)} entries, skipped {len(skipped)}")
    for s in skipped:
        print("  skipped:", s)


if __name__ == "__main__":
    main()
