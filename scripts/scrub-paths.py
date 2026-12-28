# -*- coding: utf-8 -*-
"""Blank out the build machine's folder paths inside built binaries.

Compilers and configure scripts leave the folder a program was built in
inside it (debug info, ffmpeg's configuration line). That folder says who
built it and where, which a release has no need to carry. This overwrites
the part up to the project folder with underscores of the same length, so
nothing else in the file moves.

Usage: python3 scripts/scrub-paths.py FILE...      (Mach-O files need re-signing after)
       python3 scripts/scrub-paths.py --check FILE...   (exit 1 if a path is left)
"""
import re
import sys

# The folder before "app" in:
#   /Users/<name>/.../app/          (macOS)
#   /d/a/<repo>/<repo>/.../app/     (GitHub Actions, MSYS2 spelling)
#   D:\a\<repo>\<repo>\...\app\     (GitHub Actions, Windows spelling, also with /)
SEG = rb"[^/\\\x00\s'\"]+"
PATTERNS = [
    rb"/Users/" + SEG + rb"(?:/" + SEG + rb")*?/app(?=/)",
    rb"/[A-Za-z]/a/" + SEG + rb"(?:/" + SEG + rb")*?/app(?=/)",
    rb"[A-Za-z]:[\\/]a[\\/]" + SEG + rb"(?:[\\/]" + SEG + rb")*?[\\/]app(?=[\\/])",
]


REGEXES = [re.compile(p) for p in PATTERNS]


def scrub(data):
    count = 0
    for rx in REGEXES:
        def blank(m):
            nonlocal count
            count += 1
            return b"_" * len(m.group(0))
        data = rx.sub(blank, data)
    return data, count


def main(args):
    check = args[:1] == ["--check"]
    files = args[1:] if check else args
    left = 0
    for path in files:
        with open(path, "rb") as f:
            data = f.read()
        new, n = scrub(data)
        if check:
            if n:
                print(f"{path}: {n} build paths left")
                left += n
            continue
        if n:
            with open(path, "wb") as f:
                f.write(new)
            print(f"{path}: blanked {n}")
    return 1 if left else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
