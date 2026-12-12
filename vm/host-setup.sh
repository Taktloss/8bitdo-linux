#!/usr/bin/env bash
# One-time host preparation (needs root): udev rule for 8BitDo USB access + usbmon module.
# Usage: sudo vm/host-setup.sh
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo "Bitte mit sudo starten: sudo $0"; exit 1; }
here="$(cd "$(dirname "$0")" && pwd)"

install -m 0644 "$here/../packaging/udev/70-8bitdo.rules" /etc/udev/rules.d/70-8bitdo.rules
udevadm control --reload-rules
udevadm trigger --subsystem-match=usb --attr-match=idVendor=2dc8
udevadm trigger --subsystem-match=hidraw
echo "✓ udev-Regel installiert (/etc/udev/rules.d/70-8bitdo.rules)"

modprobe usbmon
echo "✓ usbmon geladen"

for d in /sys/bus/usb/devices/*; do
  [[ -f $d/idVendor && $(cat "$d/idVendor") == 2dc8 ]] || continue
  dev="/dev/bus/usb/$(printf %03d "$(cat "$d/busnum")")/$(printf %03d "$(cat "$d/devnum")")"
  echo "  8BitDo $(cat "$d/idProduct") auf Bus $(cat "$d/busnum") -> $dev"
  getfacl -p "$dev" 2>/dev/null | grep -E "^user:" || true
done
