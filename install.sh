#!/usr/bin/env bash
# Install 8BitDo Linux for the current user (no root needed except for the udev rule).
#   ./install.sh             build + install to ~/.local
#   ./install.sh --uninstall remove it again
# Variables: PREFIX (default ~/.local)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
PREFIX="${PREFIX:-$HOME/.local}"
APP="$PREFIX/lib/8bitdo-linux"
BIN="$PREFIX/bin"
DESK="$PREFIX/share/applications/8bitdo-linux.desktop"
ICON="$PREFIX/share/icons/hicolor/256x256/apps/8bitdo-linux.png"
RULE=/etc/udev/rules.d/70-8bitdo.rules

if [[ ${1:-} == --uninstall ]]; then
  rm -rf "$APP" "$BIN/8bitdo-gui" "$BIN/8bitdo-cli" "$DESK" "$ICON"
  update-desktop-database "$PREFIX/share/applications" 2>/dev/null || true
  echo "Entfernt. Backups bleiben in ~/.local/share/8bitdo-linux/backups."
  [[ -f $RULE ]] && echo "udev-Regel entfernen (optional): sudo rm $RULE && sudo udevadm control --reload"
  exit 0
fi

command -v dotnet >/dev/null || { echo "dotnet SDK 8 fehlt (z. B. sudo dnf install dotnet-sdk-8.0)"; exit 1; }

rid=linux-x64; [[ $(uname -m) == aarch64 ]] && rid=linux-arm64
pub=(-c Release -r "$rid" --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
     -p:DebugType=none -o "$APP")
echo "==> Baue GUI und CLI ($rid) …"
rm -rf "$APP"
dotnet publish "$here/src/EightBitDo.Gui" "${pub[@]}" >/dev/null
dotnet publish "$here/src/EightBitDo.Cli" "${pub[@]}" >/dev/null

mkdir -p "$BIN" "$(dirname "$DESK")" "$(dirname "$ICON")"
ln -sf "$APP/8bitdo-gui" "$BIN/8bitdo-gui"
ln -sf "$APP/8bitdo-cli" "$BIN/8bitdo-cli"
install -m644 "$here/packaging/8bitdo-linux.png" "$ICON"
sed "s|@BIN@|$BIN|" "$here/packaging/8bitdo-linux.desktop" > "$DESK"
update-desktop-database "$PREFIX/share/applications" 2>/dev/null || true
gtk-update-icon-cache -q "$PREFIX/share/icons/hicolor" 2>/dev/null || true
echo "==> Installiert: $APP  (Startmenü: „8BitDo Linux“, Terminal: 8bitdo-cli)"

if ! cmp -s "$here/packaging/udev/70-8bitdo.rules" "$RULE" 2>/dev/null; then
  echo
  echo "Damit der Controller ohne root erreichbar ist, wird eine udev-Regel benötigt:"
  echo "  sudo install -m644 '$here/packaging/udev/70-8bitdo.rules' $RULE && sudo udevadm control --reload && sudo udevadm trigger"
  a=; [[ -t 0 ]] && read -rp "Jetzt mit sudo installieren? [j/N] " a
  if [[ $a == [jJyY]* ]]; then
    sudo install -m644 "$here/packaging/udev/70-8bitdo.rules" "$RULE"
    sudo udevadm control --reload && sudo udevadm trigger --subsystem-match=hidraw
    echo "udev-Regel installiert – Receiver einmal ab- und anstecken."
  fi
fi
