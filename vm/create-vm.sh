#!/usr/bin/env bash
# Create a Windows VM (user session libvirt, no root needed) for running the original
# 8BitDo Ultimate Software V2 as a protocol reference.
#
# Usage: vm/create-vm.sh /path/to/Windows.iso [win10|win11]   (default: win10)
set -euo pipefail
ISO="${1:?Pfad zur Windows-ISO angeben}"
OS="${2:-win10}"
NAME="8bitdo-win"
VMDIR="$HOME/VMs"
DISK="$VMDIR/$NAME.qcow2"
VIRTIO_ISO="${VIRTIO_ISO:-$HOME/Downloads/virtio-win-0.1.285.iso}"
here="$(cd "$(dirname "$0")" && pwd)"
TOOLS_ISO="$VMDIR/8bitdo-tools.iso"

[[ -f $ISO ]] || { echo "ISO nicht gefunden: $ISO"; exit 1; }
mkdir -p "$VMDIR"

# small ISO with the Windows software so it can be copied into the VM without network
if command -v xorriso >/dev/null || command -v genisoimage >/dev/null || command -v mkisofs >/dev/null; then
  src="$here/../8BitDo_Ultimate_Software_V2_Windows_V1.38"
  if command -v xorriso >/dev/null; then
    xorriso -as mkisofs -quiet -J -R -V 8BITDO -o "$TOOLS_ISO" "$src"
  else
    "$(command -v genisoimage || command -v mkisofs)" -quiet -J -R -V 8BITDO -o "$TOOLS_ISO" "$src"
  fi
fi

extra=()
[[ -f $VIRTIO_ISO ]] && extra+=(--disk "path=$VIRTIO_ISO,device=cdrom")
[[ -f $TOOLS_ISO ]] && extra+=(--disk "path=$TOOLS_ISO,device=cdrom")
if [[ $OS == win11 ]]; then
  extra+=(--tpm "backend.type=emulator,backend.version=2.0,model=tpm-crb" --boot "uefi,firmware.feature0.name=secure-boot,firmware.feature0.enabled=yes")
else
  extra+=(--boot uefi)
fi

virt-install --connect qemu:///session \
  --name "$NAME" --osinfo "$OS" \
  --memory 6144 --vcpus 4 --cpu host-passthrough \
  --disk "path=$DISK,size=64,format=qcow2,bus=sata" \
  --cdrom "$ISO" \
  "${extra[@]}" \
  --network user,model=e1000e \
  --graphics spice --video qxl \
  --controller type=usb,model=qemu-xhci \
  --redirdev usb,type=spicevmc --redirdev usb,type=spicevmc \
  --noautoconsole

echo
echo "VM '$NAME' angelegt. Konsole öffnen mit:"
echo "  virt-manager --connect qemu:///session --show-domain-console $NAME"
