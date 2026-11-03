"""Independent stdlib-only verification of CH BIN/CSV exports. No device access."""
# Historical 16-byte PCUR v4 only. Restore archived results before using its
# default paths; current no-version PCUR is covered by the C# USART tests.
import csv
import hashlib
import json
from pathlib import Path
import struct
import sys
import zlib

root = Path(__file__).resolve().parents[1]
result = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else root / "tests/results/dynamic-channels-20261031"
ui = result / "ui-release/module"

def decode(path):
    raw = path.read_bytes()
    offset = 0
    frames = 0
    expected = None
    values = []
    while offset < len(raw):
        magic, first, groups, version, channels, crc = struct.unpack_from("<4sIHBBI", raw, offset)
        assert magic == b"PCUR" and version == 4 and 1 <= channels <= 64 and 1 <= groups <= 256
        size = 16 + groups * channels * 4
        frame = raw[offset:offset + size]
        assert len(frame) == size and zlib.crc32(frame[:12] + frame[16:]) == crc
        if expected is not None:
            assert first == expected
        expected = (first + groups) & 0xffffffff
        for group in range(groups):
            values.append(((first + group) & 0xffffffff, channels, struct.unpack_from("<" + "f" * channels, frame, 16 + group * channels * 4)))
        offset += size
        frames += 1
    return frames, values

def verify_csv(path, decoded):
    frames, samples = decoded
    with path.open(encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream)
        maximum = max(row[1] for row in samples)
        assert reader.fieldnames[9:] == ["CH" + str(channel) for channel in range(maximum)]
        for index, channels, values in samples:
            row = next(reader)
            assert int(row["sample_index"]) == index and int(row["channel_count"]) == channels and row["wire_version"] == "4"
            assert row["frame_type"] == "PCUR"
            for channel in range(maximum):
                text = row["CH" + str(channel)]
                if channel >= channels:
                    assert text == ""
                elif values[channel] == 0:
                    assert float(text) == 0  # .NET decimal CSV normalizes the sign of zero.
                else:
                    assert struct.pack("<f", float(text)) == struct.pack("<f", values[channel])
        assert next(reader, None) is None
    return {"frames": frames, "samples": len(samples), "maximum_channels": maximum}

simulation = verify_csv(ui / "usart-simulated.csv", decode(ui / "usart-simulated.bin"))
golden = verify_csv(ui / "channels-cache.csv", decode(root / "tests/data/dynamic-channels-float32.bin"))
closing, unused = decode(ui / "close-flush.bin")

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

references = json.loads((result / "reference-hashes.json").read_text(encoding="utf-8"))
drift = [name for name, value in references.items() if digest(Path(name)) != value]
assert not drift, drift
before = result / "before/src"
changed_can = [str(path.relative_to(before)) for path in before.glob("*.cs") if path.name != "MainForm.Module.cs" and digest(path) != digest(root / "src" / path.name)]
assert not changed_can, changed_can
report = {"status": "PASS", "decoder": "independent Python struct/zlib/csv", "simulation": simulation, "dynamic_golden": golden,
          "all_nonzero_raw_values_float32_bit_exact": True, "missing_channels_blank": True, "close_flush_frames": closing,
          "reference_files_unchanged": len(references), "reference_drift": drift, "can_core_changed": changed_can, "hardware_access": False}
(result / "independent-verification.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
print(json.dumps(report, indent=2))
