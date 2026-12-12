#!/usr/bin/env python3
"""Pro 3 profile test: build profile 0 like the Windows software (Pro3Advance.temp_new +
Pro3AdvanceUI.enableFlagWithrecord + ANSI_CRC_16_Pro3) with A/B swapped, write it, restore later.

  python3 proto/bitdo_profile.py show [file.bin]       # decode a dump (default: read device)
  python3 proto/bitdo_profile.py ab-swap               # dry run: show what would change
  python3 proto/bitdo_profile.py ab-swap --apply       # backup + write + verify
  python3 proto/bitdo_profile.py feature-test [--apply] # profile like the Wine capture incl. macro on R4
  python3 proto/bitdo_profile.py slot                  # read current slot
  python3 proto/bitdo_profile.py restore BACKUP.bin --apply
"""
import argparse
import os
import struct
import sys
import time

sys.path.insert(0, os.path.dirname(__file__))
from bitdo_probe import find_devices  # noqa: E402
from bitdo_proto import PRO3_CONFIG_SIZE, Advance  # noqa: E402
from bitdo_write import DUMPS, Writer  # noqa: E402

ENABLE_FLAG = 0x20200911

# layout of custom_config_record_t (Pro 3), see re/PROTOCOL.md
OFF_FLAG, OFF_CRC, OFF_MODE, OFF_SLOT = 0x000, 0x00C, 0x010, 0x012
OFF_NAME, SZ_NAME = 0x014, 0x20
OFF_RUMBLE, SZ_RUMBLE = 0x074, 0x0C
OFF_JOY, SZ_JOY = 0x098, 0x08
OFF_TRIG, SZ_TRIG = 0x0B0, 0x08
OFF_SPECIAL, SZ_SPECIAL = 0x0C8, 0x08
OFF_MAP, SZ_MAP = 0x0E0, 0x5C
OFF_MACRO, SZ_MACRO = 0x1F4, 0x188
OFF_RECMACRO, SZ_RECMACRO = 0x68C, 0xD8
OFF_XRUMBLE, SZ_XRUMBLE = 0x914, 0x08
assert OFF_XRUMBLE + 3 * SZ_XRUMBLE == PRO3_CONFIG_SIZE

# Key bitmasks (BasicAdvanceUIData). On the Pro 3 R2 and HOME are swapped
# (AutoR2AndHome -> changeKey): R2=0x8000, HOME=0x20000 - verified with the Windows software.
K = dict(START=0x1, L3=0x2, R3=0x4, SELECT=0x8, X=0x10, Y=0x20, RIGHT=0x40, LEFT=0x80,
         DOWN=0x100, UP=0x200, L1=0x400, R1=0x800, B=0x1000, A=0x2000, L2=0x4000, R2=0x8000,
         MENU=0x10000, HOME=0x20000, SCREENSHOT=0x400000)
KEYNAME = {v: k for k, v in K.items()}

# gamepad_mode is NOT taken from the device header (it reads 0 when unconfigured) but from
# the platform chosen in the software. X-Input on the receiver (PID 0x310B) = 3.
MODE_XINPUT = 3


def default_keys(mode):
    """Pro3AdvanceUI.getKeys() / clearMapping(): key[i] = physical button i -> output bitmask."""
    if mode == 0:
        names = "A B X Y L1 R1 L2 R2 L3 R3 SELECT START SCREENSHOT HOME UP DOWN LEFT RIGHT"
    elif mode == 1:
        names = "A B X Y L1 R1 L2 R2 L3 R3 SELECT START MENU HOME UP DOWN LEFT RIGHT"
    else:
        names = "B A Y X L1 R1 L2 R2 L3 R3 SELECT START MENU HOME UP DOWN LEFT RIGHT"
    return [K[n] for n in names.split()] + [0, 0, 0, 0]


def zero_padding(c: bytearray):
    """C# re-marshals the whole struct: struct padding bytes become 0 in every profile."""
    for p in range(3):
        m = OFF_MACRO + SZ_MACRO * p
        c[m + 5:m + 8] = bytes(3)                    # after total_cnt
        for i in range(4):
            c[m + 8 + 96 * i + 95] = 0               # macro_key_record_t_Pro2: 95 -> 96
        r = OFF_RECMACRO + SZ_RECMACRO * p
        c[r + 5:r + 8] = bytes(3)
        for i in range(4):
            c[r + 8 + 0x34 * i + 0x26: r + 8 + 0x34 * i + 0x28] = bytes(2)  # record_macro_content_t


# special_feature bits (BasicAdvanceUIData.HandleSpecial_feature)
SPECIAL = dict(LX_INVERT=0x1, LY_INVERT=0x2, RX_INVERT=0x4, RY_INVERT=0x8, SWAP_STICKS=0x10,
               SWAP_TRIGGERS=0x80, SWAP_LSTICK_DPAD=0x100, TRIGGER_ANDROID=0x200, RS_AS_TRIGGERS=0x400,
               MOTION_ENHANCE=0x800, DEADZONE=0x1000, FOUR_WAY=0x2000, SLEEP=0x4000, VIBRATION=0x8000,
               SOCD_UPWARD=0x10000, SOCD_FRONT=0x20000, SOCD_AFTER=0x40000)
# key slots 18..21 = back buttons; trigger masks for macros (KeyMap enum)
P_SLOT = dict(P1=18, P2=19, P3=20, P4=21)
P_MASK = dict(P1=0x2000000, P2=0x4000000, P3=0x200000, P4=0x40000000)
MACRO_FOREVER = 0xFFFFFFFF


def stick_pct(p):        # UI percent -> joy byte (0..128)
    return p * 128 // 100


def trig_pct(p):         # UI percent -> trigger byte (0..255)
    return p * 255 // 100


def macro_steps_bytes(steps):
    """steps: list of (ms, keymask[, trigger_value, left_joy, right_joy]) -> record_content_t[]"""
    out = bytearray()
    for st in steps:
        ms, k, t, lj, rj = (tuple(st) + (0, 0x7F7F, 0x7F7F))[:5] if len(st) == 2 else st
        out += struct.pack("<5H", ms, k, t, lj, rj)
    return bytes(out)


def build_profile(base: bytes, idx: int, name: str, keys, mode: int = MODE_XINPUT, *,
                  joy=(17, 128, 17, 128), trig=None, rumble=(1.0, 1.0), x_rumble=(1, 100, 1, 100),
                  special=0, macros=()) -> bytes:
    """Reproduces what the Windows software writes for a profile (verified byte-exact against
    captures, see re/PROTOCOL.md). crc_value and macro_fun are left untouched.
    joy/trig: (L.start, L.end, R.start, R.end) raw bytes; rumble: zoom_out floats L/R;
    macros: up to 4 dicts(name, trigger=P_MASK value, steps=[...], cycles=1, interval=0) -
    the step data itself goes over cmd 0x103 (see write_macros)."""
    c = bytearray(base)
    put = lambda off, fmt, *v: struct.pack_into(fmt, c, off, *v)  # noqa: E731

    put(OFF_MODE, "<H", mode)
    put(OFF_FLAG + 4 * idx, "<I", ENABLE_FLAG)
    raw = name[:16].encode("utf-16-be")                  # S_File.stringToBytes
    c[OFF_NAME + SZ_NAME * idx: OFF_NAME + SZ_NAME * (idx + 1)] = raw.ljust(SZ_NAME, b"\0")
    put(OFF_RUMBLE + SZ_RUMBLE * idx, "<Iff", ENABLE_FLAG, *rumble)
    put(OFF_JOY + SZ_JOY * idx, "<IBBBB", ENABLE_FLAG, *joy)
    if trig is None:
        t0 = 77 if mode == 0 else 0
        trig = (t0, 255, t0, 255)
    put(OFF_TRIG + SZ_TRIG * idx, "<IBBBB", ENABLE_FLAG, *trig)
    put(OFF_SPECIAL + SZ_SPECIAL * idx, "<II", ENABLE_FLAG, special)
    put(OFF_MAP + SZ_MAP * idx, "<I22I", ENABLE_FLAG, *keys)
    r = OFF_RECMACRO + SZ_RECMACRO * idx
    c[r:r + SZ_RECMACRO] = bytes(SZ_RECMACRO)
    put(r, "<IB", ENABLE_FLAG, 4)
    for i in range(4):
        c[r + 8 + 0x34 * i + 0x20] = mode & 0xFF
    for i, m in enumerate(macros):
        e = r + 8 + 0x34 * i
        c[e:e + 32] = m["name"][:16].encode("utf-16-be").ljust(32, b"\0")
        put(e + 0x20, "<BBHH", mode & 0xFF, 0, len(m["steps"]), i * 4096)
        put(e + 0x28, "<III", m["trigger"], m.get("cycles", 1), m.get("interval", 0))
    put(OFF_XRUMBLE + SZ_XRUMBLE * idx, "<IBBBB", ENABLE_FLAG, *x_rumble)
    zero_padding(c)
    return bytes(c)


def macro_frames(mode, slot, macro_idx, steps):
    """cmd 0x104 erase (4 KiB) + cmd 0x103 data chunks for one macro; COMMIT follows."""
    data = macro_steps_bytes(steps)
    data += bytes(-len(data) % 32)                  # Windows sends heap garbage here; we zero-pad
    sub = (mode << 8) | slot
    base = macro_idx * 4096
    return sub, base, data


def write_macros(dev, mode, slot, macros):
    from bitdo_write import CMD_COMMIT
    for i, m in enumerate(macros):
        sub, base, data = macro_frames(mode, slot, i, m["steps"])
        # erase: header only, len field = 4096 (block size), crc 0 - Advance.send() would clamp len
        frame = bytes([0x81, 0x04]) + struct.pack("<HHHHII", 0x0104, sub, 4096, 0, 0, base)
        os.write(dev.fd, frame.ljust(64, b"\0"))
        if dev.recv(0x0104, timeout=3.0)[1] is None:
            raise IOError("EraseMacro: kein Ack")
        pos = 0
        while pos < len(data):
            chunk = data[pos:pos + 32]
            dev.send(0x0103, sub=sub, length=len(chunk), total=(base + len(data)) & 0xFFFF,
                     offset=base + pos, payload=chunk)
            _, raw = dev.recv(0x0103, timeout=1.0)
            if raw is None:
                raise IOError(f"WriteMacro: kein Ack bei 0x{base + pos:x}")
            pos += struct.unpack_from("<H", raw, 6)[0] or len(chunk)
        dev.send(CMD_COMMIT, sub=0x123)
        if dev.recv(CMD_COMMIT, timeout=3.0)[1] is None:
            raise IOError("Macro-Commit: kein Ack")


def read_macro(dev, mode, slot, macro_idx, nbytes):
    """cmd 0x102 (ReadMacro), same sub/offset scheme as 0x103. Experimental."""
    sub, base, buf = (mode << 8) | slot, macro_idx * 4096, bytearray()
    fails = 0
    while len(buf) < nbytes and fails < 10:
        dev.send(0x0102, sub=sub, length=min(nbytes - len(buf), 32), total=base + nbytes,
                 offset=base + len(buf))
        data, _ = dev.recv(0x0102)
        if not data:
            fails += 1
            continue
        buf += data
    return bytes(buf[:nbytes]) if len(buf) >= nbytes else None


def feature_test_profile(base):
    """Final state of captures/features_20261205_104630_hid.log (save #8) + macro 'MacroTest'."""
    keys = default_keys(MODE_XINPUT)
    keys[0], keys[1] = keys[1], keys[0]                 # A <-> B
    keys[P_SLOT["P2"]] = K["SELECT"]                    # L4 -> Select
    A, B, L1, R1, L2, R2 = (K[n] for n in "A B L1 R1 L2 R2".split())
    steps = [(164, A), (4026, 0), (122, B), (5760, 0), (288, L1), (5264, 0), (208, R2), (1136, 0),
             (256, L2), (1108, 0), (128, R1), (1488, 0), (128, A), (0, 0)]
    macros = [dict(name="MacroTest", trigger=P_MASK["P1"], steps=steps)]   # R4
    img = build_profile(base, 0, "Test", keys, MODE_XINPUT, joy=(15, 62, 15, 86),
                        trig=(0, trig_pct(49), 0, trig_pct(69)), rumble=(0.6, 0.6),
                        special=SPECIAL["SWAP_TRIGGERS"] | SPECIAL["SWAP_LSTICK_DPAD"], macros=macros)
    return img, macros


def show(c: bytes):
    flags = struct.unpack_from("<3I", c, OFF_FLAG)
    crc, mode, slot = struct.unpack_from("<IHH", c, OFF_CRC)
    print(f"gamepad_mode={mode} cur_slot={slot} crc=0x{crc:08x}")
    for i in range(3):
        on = flags[i] == ENABLE_FLAG
        print(f"Profil {i}: flag=0x{flags[i]:08x} {'AKTIV' if on else '-'}")
        if not on:
            continue
        nm = c[OFF_NAME + SZ_NAME * i: OFF_NAME + SZ_NAME * (i + 1)].decode("utf-16-be", errors="replace")
        print(f"   Name: {nm.split(chr(0))[0]!r}")
        _, z0, z1 = struct.unpack_from("<Iff", c, OFF_RUMBLE + SZ_RUMBLE * i)
        print(f"   Vibration zoom_out: {z0:.2f} / {z1:.2f}")
        print("   Sticks: L {}..{} R {}..{}".format(*struct.unpack_from("<4B", c, OFF_JOY + SZ_JOY * i + 4)))
        print("   Trigger: L {}..{} R {}..{}".format(*struct.unpack_from("<4B", c, OFF_TRIG + SZ_TRIG * i + 4)))
        keys = struct.unpack_from("<22I", c, OFF_MAP + SZ_MAP * i + 4)
        dk = default_keys(mode)
        changed = [f"{KEYNAME.get(dk[j], j)}→{KEYNAME.get(keys[j], hex(keys[j]))}"
                   for j in range(22) if keys[j] != dk[j]]
        print("   Mapping-Abweichungen:", ", ".join(changed) or "keine")


def open_dev():
    devs = list(find_devices())
    if not devs:
        sys.exit("Kein 8BitDo-Config-Interface gefunden")
    node, pid, name = devs[0]
    print(f"== {node} PID=0x{pid:04x} {name}")
    return Advance(node)


def write_full(dev, img, apply):
    w = Writer(dev, apply)
    if not apply:
        w.write_range(0, img)
        w.commit()
        return True
    with dev.reports_paused():
        w.write_range(0, img)
        w.commit()
    back = dev.read_config()
    ok = back is not None and back[:OFF_SLOT] == img[:OFF_SLOT] and back[OFF_NAME:] == img[OFF_NAME:]
    print("✅ zurückgelesen = geschrieben" if ok else "❌ Rücklesen weicht ab")
    if back and not ok:
        diff = [i for i in range(len(img)) if back[i] != img[i]]
        print("   abweichende Offsets:", ", ".join(f"0x{i:x}" for i in diff[:30]))
    return ok


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("cmd", choices=["show", "ab-swap", "slot", "restore", "feature-test"])
    ap.add_argument("file", nargs="?")
    ap.add_argument("--apply", action="store_true")
    a = ap.parse_args()

    if a.cmd == "show" and a.file:
        show(open(a.file, "rb").read())
        return 0
    dev = open_dev()
    try:
        if a.cmd == "show":
            show(dev.read_config())
        elif a.cmd == "slot":
            head = dev.read_config(0x14)
            print("cur_slot =", struct.unpack_from("<H", head, OFF_SLOT)[0] if head else None)
        elif a.cmd == "ab-swap":
            base = dev.read_config()
            if base is None:
                sys.exit("Backup-Lesen fehlgeschlagen")
            path = os.path.join(DUMPS, f"backup_{time.strftime('%Y%m%d_%H%M%S')}.bin")
            os.makedirs(DUMPS, exist_ok=True)
            open(path, "wb").write(base)
            print("Backup:", os.path.normpath(path))
            keys = default_keys(MODE_XINPUT)
            keys[0], keys[1] = keys[1], keys[0]
            img = build_profile(base, 0, "Linux A/B", keys, MODE_XINPUT)
            print("--- neues Image ---")
            show(img)
            print(f"{'APPLY' if a.apply else 'Trockenlauf'}: schreibe {len(img)} Byte + Commit")
            if not write_full(dev, img, a.apply) and a.apply:
                return 2
            if not a.apply:
                print("(Trockenlauf, nichts gesendet)")
        elif a.cmd == "feature-test":
            base = dev.read_config()
            if base is None:
                sys.exit("Backup-Lesen fehlgeschlagen")
            path = os.path.join(DUMPS, f"backup_{time.strftime('%Y%m%d_%H%M%S')}.bin")
            open(path, "wb").write(base)
            print("Backup:", os.path.normpath(path))
            img, macros = feature_test_profile(base)
            show(img)
            if not a.apply:
                print("(Trockenlauf, nichts gesendet)")
                return 0
            with dev.reports_paused():
                w = Writer(dev, True)
                w.write_range(0, img)
                w.commit()
                write_macros(dev, MODE_XINPUT, 0, macros)
            back = dev.read_config()
            ok = back is not None and back[:OFF_SLOT] == img[:OFF_SLOT] and back[OFF_NAME:] == img[OFF_NAME:]
            print("✅ Config zurückgelesen = geschrieben" if ok else "❌ Config weicht ab")
            want = macro_steps_bytes(macros[0]["steps"])
            with dev.reports_paused():
                got = read_macro(dev, MODE_XINPUT, 0, 0, len(want))
            print("Makro zurückgelesen:", "✅ identisch" if got == want else f"❌/? {got.hex(' ') if got else None}")
            return 0 if ok else 2
        elif a.cmd == "restore":
            img = open(a.file, "rb").read()
            assert len(img) == PRO3_CONFIG_SIZE
            print(f"{'APPLY' if a.apply else 'Trockenlauf'}: stelle {a.file} wieder her")
            if a.apply:
                with dev.reports_paused():
                    Writer(dev, True).write_range(0, img)
                    Writer(dev, True).commit()
                back = dev.read_config()
                same = back is not None and back[:OFF_SLOT] == img[:OFF_SLOT] and back[OFF_NAME:] == img[OFF_NAME:]
                print("✅ wiederhergestellt (identisch bis auf cur_slot)" if same else "❌ weicht ab")
                return 0 if same else 2
    finally:
        dev.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
