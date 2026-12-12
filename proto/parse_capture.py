#!/usr/bin/env python3
"""Decode 8BitDo config traffic from a usbmon pcapng (see vm/capture.sh).

  python3 proto/parse_capture.py captures/X.pcapng [--compare dumps/abswap_v2_on_device.bin] [--all]

Prints the command sequence (report 0x81 OUT / 0x02 IN, header per re/PROTOCOL.md),
collapses cmd 0x01/0x02 chunk runs, reconstructs the written config image and
optionally diffs it against one of our images.
"""
import argparse
import os
import struct
import subprocess
import sys

sys.path.insert(0, os.path.dirname(__file__))
from bitdo_proto import crc16_modbus  # noqa: E402

KNOWN = {0x0001: "WRITE", 0x0002: "READ", 0x0006: "COMMIT", 0x0007: "REPORTSTATE",
         0x0013: "STARTCONFIG", 0x0100: "VERSION", 0x0120: "CONNECTED"}


def frames(path):
    fields = ["frame.number", "frame.time_relative", "usb.src", "usb.dst", "usb.capdata", "usbhid.data"]
    cmd = ["tshark", "-r", path, "-T", "fields", "-E", "separator=\t"]
    for f in fields:
        cmd += ["-e", f]
    out = subprocess.run(cmd, capture_output=True, text=True, check=True).stdout
    for line in out.splitlines():
        parts = (line.split("\t") + [""] * 6)[:6]
        no, t, src, dst, cap, hid = parts
        data = (cap or hid).replace(":", "")
        if not data:
            continue
        b = bytes.fromhex(data)
        if b[:2] == b"\x81\x04" and len(b) >= 18:
            yield int(no), float(t), "OUT", b, dst
        elif b[:2] == b"\x02\x04" and len(b) >= 18:
            yield int(no), float(t), "IN", b, src


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("pcap")
    ap.add_argument("--compare")
    ap.add_argument("--all", action="store_true", help="every frame, no collapsing")
    a = ap.parse_args()

    image = bytearray(b"\xff" * 0x92C)
    written = set()
    run = None  # (direction, cmd, first_offset, last_end, count, t)
    unknown = []

    def flush():
        nonlocal run
        if run:
            d, c, o0, o1, n, t = run
            print(f"{t:9.3f}s  {d:3} {KNOWN.get(c, hex(c)):11} 0x{o0:04x}..0x{o1:04x}  ({n} Chunks)")
            run = None

    for no, t, d, b, addr in frames(a.pcap):
        if d == "OUT":
            cmd, sub, ln, crc, total, off = struct.unpack_from("<HHHHII", b, 2)
            payload = b[18:18 + ln]
            if cmd == 0x0001:
                image[off:off + ln] = payload
                written.update(range(off, off + ln))
                bad = crc16_modbus(payload) != crc
            else:
                bad = False
            if cmd in (0x0001, 0x0002) and not a.all:
                if run and run[1] == cmd and run[0] == d:
                    run = (d, cmd, run[2], off + ln, run[4] + 1, run[5])
                    continue
                flush()
                run = (d, cmd, off, off + ln, 1, t)
                continue
            flush()
            extra = " CRC-FEHLER" if bad else ""
            print(f"{t:9.3f}s  OUT {KNOWN.get(cmd, hex(cmd)):11} sub=0x{sub:04x} len={ln} total=0x{total:x} "
                  f"off=0x{off:x} crc=0x{crc:04x}{extra}  [{addr}]")
            if cmd not in KNOWN:
                unknown.append((t, b[:18 + ln].hex(" ")))
                print("           ", b[:18 + ln].hex(" "))
        else:
            kind, cmd, ln = struct.unpack_from("<HHH", b, 2)
            if cmd in (0x0001, 0x0002) and not a.all:
                continue
            flush()
            print(f"{t:9.3f}s  IN  {KNOWN.get(cmd, hex(cmd)):11} kind={kind} len={ln}  {b[18:18 + min(ln, 24)].hex(' ')}")
    flush()

    print(f"\nGeschriebene Bytes (cmd 0x01): {len(written)}")
    if unknown:
        print(f"⚠ {len(unknown)} unbekannte Kommandos – siehe oben")
    if written:
        out = os.path.splitext(a.pcap)[0] + "_image.bin"
        open(out, "wb").write(image)
        print("Rekonstruiertes Image:", out)
    if a.compare and written:
        ref = open(a.compare, "rb").read()
        diff = [i for i in sorted(written) if i < len(ref) and image[i] != ref[i]]
        print(f"Abweichungen zu {a.compare} (nur geschriebene Bytes): {len(diff)}")
        for i in diff[:60]:
            print(f"  0x{i:04x}: Windows=0x{image[i]:02x}  wir=0x{ref[i]:02x}")


if __name__ == "__main__":
    main()
