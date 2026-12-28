# -*- coding: utf-8 -*-
"""Keep this Mac's traces out of the disk image.

Finder saves the background picture in .DS_Store as an alias and a bookmark.
Both also record where the working image was: the ID and name of this Mac's
disk and its private temporary folder. A release has no need to carry them.

Usage: python3 scripts/scrub-dsstore.py .DS_Store          blank them, same length
       python3 scripts/scrub-dsstore.py --check IMAGE...   exit 1 if any is left
IMAGE must be uncompressed (hdiutil convert -format UDTO).
"""
import os
import plistlib
import re
import subprocess
import sys

ENCODINGS = ("utf-8", "utf-16-be", "utf-16-le")
UUID = r"[0-9A-Fa-f]{8}(?:-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}"


def this_mac():
    """IDs and names of the start-up disk, and the private temporary folder."""
    ids, names = set(), set()
    for mount in ("/", "/System/Volumes/Data"):
        out = subprocess.run(["diskutil", "info", "-plist", mount],
                             stdout=subprocess.PIPE, check=True).stdout
        info = plistlib.loads(out)
        ids.update(info[k] for k in ("VolumeUUID", "DiskUUID") if info.get(k))
        if info.get("VolumeName"):
            names.add(info["VolumeName"])
    temp = subprocess.run(["getconf", "DARWIN_USER_TEMP_DIR"],
                          stdout=subprocess.PIPE, check=True).stdout.decode()
    folder = re.search(r"/var/folders/[^/]+/([^/]+)/", temp)
    if not ids or not folder:
        sys.exit("scrub-dsstore: could not read this Mac's disk ID or temporary folder")
    return ids, names, folder.group(1)


def forms(text):
    """The text as it can appear in a file, IDs also as 16 raw bytes."""
    found = [text.encode(e) for e in ENCODINGS]
    if re.fullmatch(UUID, text):
        found += [text.lower().encode(e) for e in ENCODINGS]
        found.append(bytes.fromhex(text.replace("-", "")))
    return found


def zeros(match):
    """Letters and digits become 0, everything else and the length stay."""
    return re.sub(rb"[0-9A-Za-z]", b"0", match.group(0))


def scrub(path):
    ids, names, folder = this_mac()
    with open(path, "rb") as f:
        data = f.read()
    size, count = len(data), 0

    # Any ID written as text, and the folder name mktemp made up.
    for pattern in (UUID.encode(),
                    rb"tmp\.[0-9A-Za-z]{10}",
                    rb"\x00t\x00m\x00p\x00\.(?:\x00[0-9A-Za-z]){10}",
                    rb"t\x00m\x00p\x00\.\x00(?:[0-9A-Za-z]\x00){10}"):
        data, n = re.subn(pattern, zeros, data)
        count += n
    # "Data" is every Mac's name for that volume and too short to replace safely.
    for text in sorted(ids | (names - {"Data"}) | {folder}):
        for old in forms(text):
            count += data.count(old)
            raw_id = text in ids and len(old) == 16
            data = data.replace(old, bytes(16) if raw_id else re.sub(rb"[^\x00]", b"0", old))
    if len(data) != size:
        sys.exit("scrub-dsstore: the length changed, nothing written")
    with open(path, "wb") as f:
        f.write(data)
    print(f"{path}: blanked {count}")


def check(paths):
    ids, _, folder = this_mac()
    left = 0
    for path in paths:
        with open(path, "rb") as f:
            data = f.read()
        for what, texts in (("disk ID", ids), ("temporary folder", {folder}),
                            ("home folder", {os.path.expanduser("~")})):
            n = sum(data.count(b) for t in texts for b in forms(t))
            if n:
                print(f"{path}: {what} of this Mac left, {n} times")
                left += n
    return 1 if left else 0


if __name__ == "__main__":
    args = sys.argv[1:]
    if args[:1] == ["--check"] and args[1:]:
        sys.exit(check(args[1:]))
    if len(args) != 1 or args[0].startswith("--"):
        sys.exit(__doc__)
    scrub(args[0])
