#!/usr/bin/env python3
"""Log gamepad button presses (evdev) and the Pro 3 cur_slot for a while.

Usage: python3 proto/watch_test.py [seconds]
"""
import os
import select
import struct
import sys
import time

import evdev

sys.path.insert(0, os.path.dirname(__file__))
from bitdo_probe import find_devices  # noqa: E402
from bitdo_proto import Advance  # noqa: E402

dur = float(sys.argv[1]) if len(sys.argv) > 1 else 120
def _is_real_pad(d):
    # the physical 8BitDo pad (xpad), not Steam's virtual pad (vendor 0x28de)
    caps = d.capabilities().get(evdev.ecodes.EV_KEY, [])
    return d.info.vendor == 0x2DC8 and evdev.ecodes.BTN_SOUTH in caps


pad = next(d for d in map(evdev.InputDevice, evdev.list_devices()) if _is_real_pad(d))
node = next(find_devices())[0]
adv = Advance(node)
print(f"pad={pad.path} ({pad.name}) config={node}", flush=True)


def slot():
    h = adv.read_config(0x14)
    return struct.unpack_from("<H", h, 0x12)[0] if h else None


last_slot = slot()
print(f"{0:6.1f}s  cur_slot={last_slot}", flush=True)
t0 = time.time()
next_poll = t0 + 1
while time.time() - t0 < dur:
    r, _, _ = select.select([pad.fd], [], [], 0.2)
    if r:
        for e in pad.read():
            if e.type == evdev.ecodes.EV_KEY and e.value == 1:
                name = evdev.ecodes.BTN.get(e.code) or evdev.ecodes.KEY.get(e.code) or e.code
                print(f"{time.time() - t0:6.1f}s  Taste {name}", flush=True)
    if time.time() >= next_poll:
        next_poll += 1
        s = slot()
        if s != last_slot:
            print(f"{time.time() - t0:6.1f}s  cur_slot {last_slot} -> {s}", flush=True)
            last_slot = s
adv.close()
print("Ende", flush=True)
