#!/usr/bin/env python3
"""Build the embedded calendar offset table with the upstream IANA compiler."""

import gzip
import hashlib
import io
import os
from datetime import datetime, timezone
from pathlib import Path
import struct
import subprocess
import tarfile
import tempfile
import urllib.request
import xml.etree.ElementTree as ET


TZDB_VERSION = "2026c"
CLDR_VERSION = "48.2"
CLDR_RELEASE = "release-48-2"
IANA_RELEASES = "https://data.iana.org/time-zones/releases"
CLDR_RELEASE_FILES = f"https://raw.githubusercontent.com/unicode-org/cldr/{CLDR_RELEASE}"
SOURCE_HASHES = {
    f"{IANA_RELEASES}/tzdata{TZDB_VERSION}.tar.gz":
        "e4a178a4477f3d0ea77cc31828ff72aa38feff8d61aa13e7e99e142e9d902be4",
    f"{IANA_RELEASES}/tzcode{TZDB_VERSION}.tar.gz":
        "b1cffc3ace4c4c7cd0efba2f7add86ec3d0b79da48bcf03582671fd3c8feace8",
    f"{CLDR_RELEASE_FILES}/common/supplemental/windowsZones.xml":
        "9cf3db6a31fb382fee21b70be6feba1e82766b0fcd06e6261fb7936a73e537ff",
    f"{CLDR_RELEASE_FILES}/LICENSE":
        "b49d0e9f8ead51ca8b7df6fec89cc3ae6809198b4b9d43c74216da0118f23f5b",
}

# After the historical rules end, Gregorian dates and weekdays repeat every 400 years.
# Require two matching cycles from zic before storing just the first one.
CYCLE_START = int(datetime(2100, 1, 1, tzinfo=timezone.utc).timestamp())
CYCLE_END = int(datetime(2500, 1, 1, tzinfo=timezone.utc).timestamp())
CHECK_END = int(datetime(2900, 1, 1, tzinfo=timezone.utc).timestamp())
TZIF_HEADER = struct.Struct(">4sc15x6I")
TIME_TYPE = struct.Struct(">iBB")


def fetch(url):
    with urllib.request.urlopen(url, timeout=60) as response:
        contents = response.read()
    if hashlib.sha256(contents).hexdigest() != SOURCE_HASHES[url]:
        raise ValueError(f"Unexpected SHA-256 for {url}")
    return contents


def read_offsets(path):
    """Read the initial offset and offset-only changes from the 64-bit TZif block."""
    data = path.read_bytes()
    magic, version, ut, std, leap, time, types, chars = TZIF_HEADER.unpack_from(data)
    if magic != b"TZif" or version not in (b"2", b"3", b"4") or leap:
        raise ValueError(f"Expected a leap-second-free v2+ TZif file: {path}")
    block = TZIF_HEADER.size + ut + std + time * 5 + types * TIME_TYPE.size + chars
    _, _, _, _, leap, time, types, _ = TZIF_HEADER.unpack_from(data, block)
    if leap:
        raise ValueError(f"Unexpected leap-second records: {path}")
    instants_start = block + TZIF_HEADER.size
    type_indices_start = instants_start + time * 8
    types_start = type_indices_start + time
    offsets = [
        TIME_TYPE.unpack_from(data, types_start + index * TIME_TYPE.size)[0]
        for index in range(types)
    ]
    initial = offsets[0]
    transitions = []
    previous = initial
    for (instant,), index in zip(
        struct.iter_unpack(">q", data[instants_start:type_indices_start]),
        data[type_indices_start:types_start],
        strict=True,
    ):
        offset = offsets[index]
        if offset != previous:
            transitions.append((instant, offset))
            previous = offset
    if any(abs(offset) >= 86400 for offset in offsets):
        raise ValueError(f"Offset outside the supported one-day search window: {path}")
    return initial, transitions


def trim_repeating_offsets(name, initial, transitions):
    cycle_length = CYCLE_END - CYCLE_START
    first = [(at, offset) for at, offset in transitions if CYCLE_START <= at < CYCLE_END]
    second = [
        (at - cycle_length, offset)
        for at, offset in transitions
        if CYCLE_END <= at < CHECK_END
    ]
    before_first = next(
        (offset for at, offset in reversed(transitions) if at < CYCLE_START), initial
    )
    before_second = next(
        (offset for at, offset in reversed(transitions) if at < CYCLE_END), initial
    )
    if before_first != before_second or first != second:
        raise ValueError(f"{name} does not repeat across the checked 400-year cycles")
    offsets_by_phase = dict(first)
    if any(
        offsets_by_phase.get(CYCLE_START + (at - CYCLE_START) % cycle_length) != offset
        for at, offset in transitions
        if at >= CHECK_END
    ):
        raise ValueError(f"{name} has a later explicit transition outside the checked pattern")
    return initial, tuple((at, offset) for at, offset in transitions if at < CYCLE_END)


def write_mapping(output, mapping):
    output.write(struct.pack("<i", len(mapping)))
    for name, index in sorted(mapping.items()):
        name_bytes = name.encode("ascii")
        # A 7-bit length below 128 is a single byte in BinaryReader's string format.
        if not 0 < len(name_bytes) < 128:
            raise ValueError(f"Unsupported time-zone identifier length: {name}")
        output.write(bytes([len(name_bytes)]))
        output.write(name_bytes)
        output.write(struct.pack("<i", index))


def build_table(compiled, windows_zones):
    table = []
    series_index = {}
    names = {}
    for path in sorted(compiled.rglob("*")):
        if not path.is_file():
            continue
        name = path.relative_to(compiled).as_posix()
        # Factory represents an unspecified zone, outside the existing IANA calendar domain.
        if name == "Factory":
            continue
        series = trim_repeating_offsets(name, *read_offsets(path))
        if series not in series_index:
            series_index[series] = len(table)
            table.append(series)
        names[name] = series_index[series]
    if len({name.lower() for name in names}) != len(names):
        raise ValueError("IANA zone names contain a case-insensitive collision")

    mappings = {}
    for entry in ET.fromstring(windows_zones).findall(".//mapZone[@territory='001']"):
        mappings[entry.attrib["other"]] = names[entry.attrib["type"]]
    if len({name.lower() for name in mappings}) != len(mappings):
        raise ValueError("Windows zone names contain a case-insensitive collision")

    payload = io.BytesIO()
    payload.write(struct.pack("<4sqqi", b"HAT1", CYCLE_START, CYCLE_END, len(table)))
    for initial, transitions in table:
        payload.write(struct.pack("<ii", initial, len(transitions)))
        for instant, offset in transitions:
            payload.write(struct.pack("<qi", instant, offset))
    write_mapping(payload, names)
    write_mapping(payload, mappings)
    print(f"{len(names)} IANA names, {len(mappings)} Windows mappings, {len(table)} offset histories")
    compressed = io.BytesIO()
    with gzip.GzipFile(fileobj=compressed, mode="wb", mtime=0) as archive:
        archive.write(payload.getvalue())
    return compressed.getvalue()


def main():
    output = Path(__file__).resolve().parents[1] / "Sources/HomeAssistantX/Protocol/TimeZones"
    windows_zones = fetch(f"{CLDR_RELEASE_FILES}/common/supplemental/windowsZones.xml")
    unicode_license = fetch(f"{CLDR_RELEASE_FILES}/LICENSE").decode("utf-8").strip()
    with tempfile.TemporaryDirectory(prefix="HomeAssistantX-tzdb-") as directory:
        source = Path(directory) / "source"
        source.mkdir()
        for archive in ("tzdata", "tzcode"):
            contents = fetch(f"{IANA_RELEASES}/{archive}{TZDB_VERSION}.tar.gz")
            with tarfile.open(fileobj=io.BytesIO(contents), mode="r:gz") as bundle:
                bundle.extractall(source, filter="data")
        subprocess.run(
            ["make", "-s", "DATAFORM=main", "PACKRATDATA=", "PACKRATLIST=", "zic", "tzdata.zi"],
            cwd=source, check=True,
        )
        compiled = Path(directory) / "compiled"
        subprocess.run(
            [str(source / "zic"), "-b", "fat", "-R", f"@{CHECK_END}",
             "-d", str(compiled), "tzdata.zi"],
            cwd=source, check=True, env={**os.environ, "LC_ALL": "C"},
        )
        table = build_table(compiled, windows_zones)
        iana_license = (source / "LICENSE").read_text(encoding="utf-8").strip()
    output.mkdir(parents=True, exist_ok=True)
    (output / "TimeZoneData.bin.gz").write_bytes(table)
    (output / "TimeZoneData.Notices.txt").write_text(
        f"IANA Time Zone Database {TZDB_VERSION}\n"
        "https://www.iana.org/time-zones\n\n"
        f"{iana_license}\n\n"
        f"Unicode CLDR {CLDR_VERSION} Windows time-zone mappings\n"
        f"{CLDR_RELEASE_FILES}/common/supplemental/windowsZones.xml\n\n"
        f"{unicode_license}\n",
        encoding="utf-8", newline="\n",
    )


if __name__ == "__main__":
    main()
