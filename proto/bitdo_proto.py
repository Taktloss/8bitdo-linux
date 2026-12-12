#!/usr/bin/env python3
"""8BitDo "Advance" protocol (Pro 3 family) - reconstructed from 8BitDoAdvance.dll.

Only READ commands are exposed on the CLI. See re/PROTOCOL.md.
"""
import contextlib
import os
import select
import struct
import sys
import time

sys.path.insert(0, os.path.dirname(__file__))
from bitdo_probe import find_devices, hexdump  # noqa: E402

CMD_READ_CONFIG = 0x0002     # readPro3 / getPro3CurrentSlot
CMD_CONNECTED = 0x0120       # getUltimate2Connect
CMD_VERSION = 0x0100         # IDLE_CMD / loadVersion3 (raw 81 04 00 01)
CMD_REPORTSTATE = 0x0007     # Reportstate: sub 0 = pause input reports, 1 = resume
PRO3_CONFIG_SIZE = 0x92C     # sizeof(custom_config_record_t_Pro3) = 2348
MAX_CHUNK = 0x2D             # 45 payload bytes per frame


def crc16_modbus(data: bytes) -> int:
    crc = 0xFFFF
    for b in data:
        for _ in range(8):
            crc = (crc >> 1) ^ (0xA001 if (crc ^ b) & 1 else 0)
            b >>= 1
    return crc


class Advance:
    def __init__(self, node):
        self.fd = os.open(node, os.O_RDWR | os.O_NONBLOCK)
        self.drain()

    def close(self):
        os.close(self.fd)

    def drain(self):
        while select.select([self.fd], [], [], 0.02)[0]:
            os.read(self.fd, 64)

    def send(self, cmd, sub=0, length=0, total=0, offset=0, payload=b""):
        """FUN_10408bd0 + FUN_1040d290 (Pro3 branch: report 0x81, then 0x04, then header)."""
        length = min(length, MAX_CHUNK)
        crc = crc16_modbus(payload[:length])
        hdr = struct.pack("<HHHHII", cmd, sub, length, crc, total, offset)
        frame = bytes([0x81, 0x04]) + hdr + payload[:length]
        frame += bytes(64 - len(frame))
        os.write(self.fd, frame)

    def recv(self, cmd, tries=10, timeout=0.3):
        """FUN_1040bcd0: wait for 02 04 | u16 4 | u16 cmd | u32 len | ... | data@18."""
        for _ in range(tries):
            if not select.select([self.fd], [], [], timeout)[0]:
                continue
            r = os.read(self.fd, 64)
            if len(r) < 18 or r[0] != 0x02 or r[1] != 0x04:
                continue
            kind, rcmd, rlen = struct.unpack_from("<HHI", r, 2)
            if kind == 4 and rcmd == cmd:
                n = rlen & 0xFFFF
                return r[18:18 + n], r
        return None, None

    def xfer(self, cmd, retries=5, **kw):
        for _ in range(retries):
            self.send(cmd, **kw)
            data, raw = self.recv(cmd)
            if data is not None:
                return data, raw
        return None, None

    @contextlib.contextmanager
    def reports_paused(self):
        """Reportstate 0 ... 1 around every write, exactly like the Windows software
        (S_ReadKey.s_swichReport(0) / (1)). Without the final 1 the pad stops sending input!"""
        self.send(CMD_REPORTSTATE, sub=0)
        time.sleep(0.03)
        self.drain()
        try:
            yield
        finally:
            time.sleep(0.005)
            self.send(CMD_REPORTSTATE, sub=1)
            time.sleep(0.03)
            self.drain()

    def is_connected(self):
        data, _ = self.xfer(CMD_CONNECTED)
        return data is not None and len(data) > 0 and data[0] == 1

    def read_config(self, total=PRO3_CONFIG_SIZE):
        buf = bytearray()
        fails = 0
        while len(buf) < total and fails < 30:
            self.send(CMD_READ_CONFIG, length=total - len(buf), offset=len(buf), total=total)
            data, _ = self.recv(CMD_READ_CONFIG)
            if not data:
                fails += 1
                continue
            fails = 0
            buf += data
        return bytes(buf) if len(buf) >= total else None


def main():
    devs = list(find_devices())
    if not devs:
        print("Kein 8BitDo-Gerät gefunden")
        return 1
    node, pid, name = devs[0]
    print(f"== {node} PID=0x{pid:04x} {name}")
    dev = Advance(node)
    try:
        print("verbunden:", dev.is_connected())
        head = dev.read_config(0x14)
        if head:
            print("Header:", hexdump(head))
            print("aktueller Slot:", struct.unpack_from("<H", head, 0x12)[0],
                  " gamepad_mode:", struct.unpack_from("<H", head, 0x10)[0])
        cfg = dev.read_config()
        if cfg:
            out = os.path.join(os.path.dirname(__file__), "..", "dumps", f"pro3_config_{pid:04x}.bin")
            os.makedirs(os.path.dirname(out), exist_ok=True)
            open(out, "wb").write(cfg)
            stored = struct.unpack_from("<I", cfg, 12)[0]
            print(f"Config gelesen: {len(cfg)} Byte -> {os.path.normpath(out)}")
            print(f"crc_value im Header: 0x{stored:08x}")
        else:
            print("Config-Lesen fehlgeschlagen")
    finally:
        dev.close()


if __name__ == "__main__":
    sys.exit(main())
