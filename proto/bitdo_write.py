#!/usr/bin/env python3
"""Write-path prototype for the Pro 3 (see re/PROTOCOL.md, "Schreibpfad").

Default is a DRY RUN: frames are printed, nothing is sent.

  python3 proto/bitdo_write.py name-test            # dry run
  python3 proto/bitdo_write.py name-test --apply    # really write, then restore

name-test: backs up the full config, writes a test string into file_name[0]
(offset 0x14, 32 bytes), commits, reads back, then restores the original bytes,
commits again and verifies the config is byte-identical to the backup.
flag[0] is not touched, so the (unconfigured) profile stays inactive.
"""
import argparse
import os
import struct
import sys
import time

sys.path.insert(0, os.path.dirname(__file__))
from bitdo_probe import find_devices, hexdump  # noqa: E402
from bitdo_proto import (MAX_CHUNK, PRO3_CONFIG_SIZE, Advance,  # noqa: E402
                         crc16_modbus)

CMD_WRITE = 0x0001
CMD_COMMIT = 0x0006
COMMIT_SUB = 0x0123
OFF_NAME0 = 0x14
DUMPS = os.path.join(os.path.dirname(__file__), "..", "dumps")


def frame_write(offset, chunk, total=PRO3_CONFIG_SIZE):
    hdr = struct.pack("<HHHHII", CMD_WRITE, 0, len(chunk), crc16_modbus(chunk), total, offset)
    return bytes([0x81, 0x04]) + hdr + chunk


def frame_plain(cmd, sub):
    return bytes([0x81, 0x04]) + struct.pack("<HH", cmd, sub) + bytes(12)


class Writer:
    def __init__(self, dev, apply):
        self.dev, self.apply = dev, apply

    def _send(self, frame):
        if not self.apply:
            print("   TX", hexdump(frame))
            return
        os.write(self.dev.fd, frame + bytes(64 - len(frame)))

    def _ack(self, cmd, timeout):
        """FUN_1040c490: 02 04 | kind=4 | cmd | u32 value."""
        if not self.apply:
            return 0
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            data, raw = self.dev.recv(cmd, tries=1, timeout=0.1)
            if raw is not None:
                # only the low 16 bits are the accepted length; the high 16 bits carry a
                # checksum/echo (e.g. 0x01E0). Reading the full u32 skipped chunks!
                return struct.unpack_from("<H", raw, 6)[0]
        return None

    def write_range(self, offset, data):
        pos = 0
        while pos < len(data):
            chunk = data[pos:pos + MAX_CHUNK]
            for attempt in range(30):
                self._send(frame_write(offset + pos, chunk))
                accepted = self._ack(CMD_WRITE, 0.5)
                if accepted is not None:
                    break
            else:
                raise RuntimeError(f"kein Ack für Chunk @0x{offset + pos:x}")
            if self.apply and accepted == 0:
                raise RuntimeError(f"Gerät hat 0 Byte @0x{offset + pos:x} akzeptiert")
            pos += accepted if self.apply else len(chunk)
            if self.apply:
                time.sleep(0.01)

    def commit(self):
        self._send(frame_plain(CMD_COMMIT, COMMIT_SUB))
        if self._ack(CMD_COMMIT, 3.5) is None:
            raise RuntimeError("kein Ack auf Commit (cmd 6)")


def name_test(dev, apply):
    w = Writer(dev, apply)
    backup = dev.read_config()
    if backup is None:
        raise RuntimeError("Backup-Lesen fehlgeschlagen, breche ab")
    os.makedirs(DUMPS, exist_ok=True)
    path = os.path.join(DUMPS, f"backup_{time.strftime('%Y%m%d_%H%M%S')}.bin")
    open(path, "wb").write(backup)
    print(f"Backup: {os.path.normpath(path)} ({len(backup)} Byte)")

    original = backup[OFF_NAME0:OFF_NAME0 + 32]
    test = b"LinuxTest".ljust(32, b"\x00")
    print(f"[1] schreibe file_name[0] @0x{OFF_NAME0:x} = {test[:9]!r} + Commit")
    w.write_range(OFF_NAME0, test)
    w.commit()
    if apply:
        after = dev.read_config()
        got = after[OFF_NAME0:OFF_NAME0 + 32] if after else None
        print("    zurückgelesen:", hexdump(got) if got else None)
        print("    ✅ Schreiben bestätigt" if got == test else "    ❌ Rücklesen weicht ab")

    print(f"[2] stelle Original wieder her ({hexdump(original[:8])} …) + Commit")
    w.write_range(OFF_NAME0, original)
    w.commit()
    if apply:
        final = dev.read_config()
        same = final == backup
        print("    ✅ Config identisch mit Backup" if same else "    ❌ Config weicht vom Backup ab!")
        if not same:
            diff = [i for i in range(len(backup)) if final[i] != backup[i]]
            print("    abweichende Offsets:", ", ".join(f"0x{i:x}" for i in diff[:20]))
            return 2
    return 0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("test", choices=["name-test"])
    ap.add_argument("--apply", action="store_true", help="wirklich senden (sonst Trockenlauf)")
    args = ap.parse_args()
    devs = list(find_devices())
    if not devs:
        print("Kein 8BitDo-Config-Interface gefunden")
        return 1
    node, pid, name = devs[0]
    print(f"== {node} PID=0x{pid:04x} {name}  {'(APPLY)' if args.apply else '(Trockenlauf)'}")
    dev = Advance(node)
    try:
        return name_test(dev, args.apply)
    finally:
        dev.close()


if __name__ == "__main__":
    sys.exit(main())
