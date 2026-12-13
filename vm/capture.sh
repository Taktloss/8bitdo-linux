#!/usr/bin/env bash
# Capture all USB traffic of the 8BitDo receiver on the host (usbmon) while the VM uses it.
# Usage: sudo vm/capture.sh [name]      -> captures/<date>_<name>.pcapng  (Ctrl+C to stop)
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo "Bitte mit sudo starten: sudo $0 ${1:-}"; exit 1; }
here="$(cd "$(dirname "$0")" && pwd)"
out="$here/../captures"
mkdir -p "$out"
modprobe usbmon

bus=""
for d in /sys/bus/usb/devices/*; do
  [[ -f $d/idVendor && $(cat "$d/idVendor") == 2dc8 ]] || continue
  bus=$(cat "$d/busnum"); echo "8BitDo $(cat "$d/idProduct") auf Bus $bus (Gerät $(cat "$d/devnum"))"
done
[[ -n $bus ]] || { echo "Kein 8BitDo-Gerät gefunden"; exit 1; }

file="$out/$(date +%Y%m%d_%H%M%S)_${1:-capture}.pcapng"
echo "Schneide alle USB-Busse mit (usbmon0) -> $file  (Strg+C zum Beenden)"
# whole bus: the device address changes when the receiver re-enumerates (3109 <-> 310b)
# dumpcap may not write into the home directory (SELinux): capture to /tmp, then move
tmp="/tmp/$(basename "$file")"
# all buses (usbmon0): the controller may sit on another bus than the dock (cable vs. dock)
dumpcap -q -i usbmon0 -w "$tmp" || true
mv "$tmp" "$file"
chown "${SUDO_USER:-root}:" "$file" "$out" 2>/dev/null || true
echo "Gespeichert: $file"
echo "Auswerten:   python3 proto/parse_capture.py $file"
