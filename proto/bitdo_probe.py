#!/usr/bin/env python3
"""Read-only probe for 8BitDo devices via hidraw (no writes to config).

Usage: python3 proto/bitdo_probe.py [/dev/hidrawN]
"""
import glob
import os
import select
import sys

VID = 0x2DC8


def find_devices():
    for path in sorted(glob.glob("/sys/class/hidraw/hidraw*")):
        try:
            uevent = open(os.path.join(path, "device/uevent")).read()
        except OSError:
            continue
        info = dict(l.split("=", 1) for l in uevent.splitlines() if "=" in l)
        hid_id = info.get("HID_ID", "")
        parts = hid_id.split(":")
        if len(parts) == 3 and int(parts[1], 16) == VID:
            # only the vendor config interface: it declares output report ID 0x81 (85 81 ... 91)
            try:
                desc = open(os.path.join(path, "device/report_descriptor"), "rb").read()
            except OSError:
                continue
            if b"\x85\x81" not in desc:
                continue
            yield "/dev/" + os.path.basename(path), int(parts[2], 16), info.get("HID_NAME", "")


def xfer(fd, payload, timeout=0.5, want_id=0x02):
    """Send a 64-byte output report (first byte = report ID) and wait for an input report."""
    buf = bytes(payload) + bytes(64 - len(payload))
    os.write(fd, buf)
    while True:
        r, _, _ = select.select([fd], [], [], timeout)
        if not r:
            return None
        data = os.read(fd, 64)
        if data and data[0] == want_id:
            return data


def hexdump(b):
    return " ".join(f"{x:02x}" for x in b)


def main():
    devs = list(find_devices())
    if len(sys.argv) > 1:
        devs = [d for d in devs if d[0] == sys.argv[1]]
    if not devs:
        print("Kein 8BitDo-Gerät gefunden")
        return 1
    for node, pid, name in devs:
        print(f"== {node}  PID=0x{pid:04x}  {name}")
        fd = os.open(node, os.O_RDWR | os.O_NONBLOCK)
        try:
            # drain pending input
            while select.select([fd], [], [], 0.05)[0]:
                os.read(fd, 64)
            # IDLE_CMD / loadVersion3 (Dinput.cs): 81 04 00 01
            resp = xfer(fd, [0x81, 0x04, 0x00, 0x01])
            if resp is None:
                print("  keine Antwort auf Versionsabfrage")
                continue
            print("  raw:", hexdump(resp))
            ver = (resp[18] | resp[19] << 8) / 100
            print(f"  Firmware: {ver:.2f}  beta={resp[20]}  Pad-PID(?)=0x{resp[22] | resp[23] << 8:04x}")
        finally:
            os.close(fd)
    return 0


if __name__ == "__main__":
    sys.exit(main())
