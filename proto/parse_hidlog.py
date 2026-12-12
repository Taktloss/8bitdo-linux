#!/usr/bin/env python3
"""Evaluate a hidlog capture (Windows software under Wine, see re/PROTOCOL.md).

  python3 proto/parse_hidlog.py captures/X_hid.log [--base dumps/pro3_config_310b.bin] [--seq]

- splits the traffic into "saves" (WRITE chunks up to COMMIT) and reconstructs every image
- diffs each saved image against the previous one (the first against --base) with field names
- lists every command outside the known polling/read/write set with its payload (--seq: all of them
  in order, polling collapsed)
Images are stored as <log>_save<N>.bin.
"""
import argparse
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(__file__))
from bitdo_profile import (OFF_FLAG, OFF_JOY, OFF_MACRO, OFF_MAP, OFF_NAME, OFF_RECMACRO,  # noqa: E402
                           OFF_RUMBLE, OFF_SPECIAL, OFF_TRIG, OFF_XRUMBLE, SZ_JOY, SZ_MACRO,
                           SZ_MAP, SZ_NAME, SZ_RECMACRO, SZ_RUMBLE, SZ_SPECIAL, SZ_TRIG, SZ_XRUMBLE)
from bitdo_proto import PRO3_CONFIG_SIZE  # noqa: E402

NAMES = {0x0001: "WRITE", 0x0002: "READ", 0x0003: "KEYPOLL", 0x0006: "COMMIT", 0x0007: "REPORTSTATE",
         0x000B: "MEMREAD", 0x0013: "STARTCONFIG", 0x0014: "PREREAD", 0x0100: "VERSION", 0x0120: "CONNECTED"}
ROUTINE = {0x0001, 0x0002, 0x0003, 0x000B, 0x0100}

FIELDS = [("flag", OFF_FLAG, 4), ("name", OFF_NAME, SZ_NAME), ("rumble", OFF_RUMBLE, SZ_RUMBLE),
          ("joy", OFF_JOY, SZ_JOY), ("trig", OFF_TRIG, SZ_TRIG), ("special", OFF_SPECIAL, SZ_SPECIAL),
          ("map", OFF_MAP, SZ_MAP), ("macro", OFF_MACRO, SZ_MACRO), ("recmacro", OFF_RECMACRO, SZ_RECMACRO),
          ("x_rumble", OFF_XRUMBLE, SZ_XRUMBLE)]


def field(off):
    if off < OFF_NAME and off >= 0x0C:
        return {0x0C: "crc", 0x10: "gamepad_mode", 0x12: "cur_slot"}.get(off & ~1, "hdr") + f"+{off & 1}" \
            if off < 0x14 else "hdr"
    for nm, base, sz in FIELDS:
        if base <= off < base + 3 * sz:
            p, r = divmod(off - base, sz)
            return f"P{p}.{nm}+0x{r:x}"
    return "?"


def frames(path):
    for line in open(path, errors="replace"):
        parts = line.split()
        if len(parts) < 5 or parts[2] not in ("W", "R"):
            continue
        b = bytes.fromhex("".join(parts[5:]))
        t = float(parts[0])
        if parts[2] == "W" and b[:2] == b"\x81\x04" and len(b) >= 18:
            yield t, "OUT", b
        elif parts[2] == "R" and b[:2] == b"\x02\x04" and len(b) >= 18:
            yield t, "IN", b


def diff(a, b):
    out, i = [], 0
    while i < len(a):
        if a[i] != b[i]:
            j = i
            key = field(i).split("+")[0]
            while j < len(a) and a[j] != b[j] and field(j).split("+")[0] == key and j - i < 32:
                j += 1
            out.append((i, a[i:j], b[i:j]))
            i = j
        else:
            i += 1
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("log")
    ap.add_argument("--base", default=os.path.join(os.path.dirname(__file__), "..", "dumps", "pro3_config_310b.bin"))
    ap.add_argument("--seq", action="store_true")
    a = ap.parse_args()

    prev = bytearray(open(a.base, "rb").read())
    image = bytearray(prev)
    t0 = None
    saves = 0
    last_poll = None
    for t, d, b in frames(a.log):
        t0 = t0 or t
        rel = t - t0
        if d == "OUT":
            cmd, sub, ln, crc, total, off = struct.unpack_from("<HHHHII", b, 2)
            payload = b[18:18 + ln]
            if cmd == 0x0001:
                image[off:off + ln] = payload
                continue
            if cmd == 0x0006:
                saves += 1
                print(f"\n{rel:8.2f}s ==== SPEICHERN #{saves} (COMMIT sub=0x{sub:x}) ====")
                for o, old, new in diff(prev, image):
                    print(f"   0x{o:03x} {field(o):22} {old.hex(' ')}  →  {new.hex(' ')}")
                out = os.path.splitext(a.log)[0] + f"_save{saves}.bin"
                open(out, "wb").write(image)
                prev = bytearray(image)
                continue
            if cmd in ROUTINE:
                if a.seq and cmd != last_poll:
                    print(f"{rel:8.2f}s OUT {NAMES.get(cmd, hex(cmd))} …")
                last_poll = cmd
                continue
            last_poll = None
            print(f"{rel:8.2f}s OUT {NAMES.get(cmd, f'0x{cmd:04x}'):11} sub=0x{sub:04x} len={ln} total=0x{total:x} "
                  f"off=0x{off:x}" + (f"  {payload.hex(' ')}" if ln else ""))
        else:
            kind, cmd, ln = struct.unpack_from("<HHH", b, 2)
            if cmd in ROUTINE or cmd == 0x0001:
                continue
            print(f"{rel:8.2f}s  IN {NAMES.get(cmd, f'0x{cmd:04x}'):11} kind={kind} len={ln}  {b[18:18 + min(ln, 32)].hex(' ')}")
    print(f"\n{saves} Speichervorgänge")


if __name__ == "__main__":
    main()
