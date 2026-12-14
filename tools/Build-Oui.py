"""Build OpenMAC's offline vendor list from https://standards-oui.ieee.org/oui/oui.csv."""
import csv
import io
import re
import struct
import sys
from pathlib import Path


def build(source):
    rows = {}
    with source.open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            prefix = row["Assignment"].upper()
            name = row["Organization Name"].strip()
            if row["Registry"] == "MA-L" and re.fullmatch("[A-F0-9]{6}", prefix) and name:
                rows.setdefault(prefix, (name, row["Organization Address"].strip()))
    if len(rows) < 30000:
        raise ValueError("Incomplete IEEE MA-L download")
    out = io.BytesIO()
    out.write(struct.pack("<Bdi", 1, 0, len(rows)))
    for prefix, (name, address) in sorted(rows.items()):
        key = int(prefix, 16)
        if 0x8000 <= key <= 0xffff:
            key |= 0xffff0000
        out.write(struct.pack("<I", key))
        for value in ("-".join((prefix[:2], prefix[2:4], prefix[4:])), name, address):
            data = value.encode()
            out.write(struct.pack("<H", len(data)))
            out.write(data)
    if out.tell() > 16 * 1024 * 1024:
        raise ValueError("Database exceeds the reader's size limit")
    print(f"{len(rows)} assignments")
    return out.getvalue()


if __name__ == "__main__":
    target = Path(__file__).resolve().parents[1] / "assets" / "oui.db"
    target.write_bytes(build(Path(sys.argv[1])))
