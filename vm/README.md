# Referenz-Mitschnitt der Windows-Software

Ziel: Die Original-Software **8BitDo Ultimate Software V2** in einer Windows-VM laufen lassen, den
Pro 3 Receiver per USB in die VM durchreichen und dabei **auf dem Linux-Host** mit usbmon mitschneiden.
Anschließend vergleicht `proto/parse_capture.py` das Ergebnis mit unserem Protokoll.

Alles Nötige ist bereits installiert: qemu-kvm, libvirt, virt-manager, OVMF, swtpm, tshark, virtio-win-ISO.

## 1. Host vorbereiten (einmalig, root)

```bash
sudo vm/host-setup.sh
```

Das Skript installiert die udev-Regel aus `packaging/udev/70-8bitdo.rules` (USB-Zugriff für deinen
Benutzer, nötig fürs Durchreichen) und lädt das Kernelmodul `usbmon`.

## 2. Windows-ISO besorgen

**Windows 10** (Standard, keine TPM-/Secure-Boot-Anforderung): <https://www.microsoft.com/software-download/windows10ISO>.
Unter Linux bietet die Seite die ISO direkt zum Download an (Edition „Windows 10“, Sprache wählen, **64-bit**).
Für diesen Zweck reicht ein nicht aktiviertes Windows. Windows 10 bekommt seit Oktober 2025 keine regulären
Sicherheitsupdates mehr. Die VM daher nur für diesen Mitschnitt nutzen und nicht zum Surfen.

Windows 11 geht auch (`create-vm.sh … win11`, dann mit TPM und Secure Boot).

## 3. VM anlegen (ohne root)

```bash
vm/create-vm.sh ~/Downloads/Win10_22H2_German_x64.iso
virt-manager --connect qemu:///session --show-domain-console 8bitdo-win
```

- 6 GB RAM, 4 vCPUs, 64-GB-Disk (thin) unter `~/VMs/`, UEFI, SATA-Disk und e1000e-NIC (keine Extra-Treiber nötig).
- Eingehängt sind außerdem die virtio-win-ISO und eine kleine ISO **8BITDO** mit der Windows-Software.
- Windows 10: Beim Produktschlüssel „Ich habe keinen Product Key“ wählen und die Edition **Pro** nehmen.
  Dann bei der Kontoeinrichtung „Offlinekonto“ bzw. „Eingeschränkte Benutzeroberfläche“ wählen.

## 4. Software in der VM starten

1. Inhalt des CD-Laufwerks **8BITDO** z. B. nach `C:\8BitDo` kopieren und
   `8BitDo Ultimate Software V2.exe` starten. Das Programm bringt seine .NET-Runtime selbst mit.
2. Pro 3 einschalten (Receiver als `2dc8:310b`).
3. Im VM-Fenster **USB-Gerät umleiten** wählen (virt-manager: *Virtueller Rechner → USB-Gerät umleiten*,
   virt-viewer: *Datei → USB device selection*) und **8BitDo Pro 3 Receiver** auswählen.
   Unter Linux verschwindet der Receiver dann, solange er in der VM steckt.

## 5. Mitschneiden (zweites Terminal, root)

```bash
sudo vm/capture.sh ab-swap
```

Läuft, bis du **Strg+C** drückst. Gespeichert wird unter `captures/<datum>_ab-swap.pcapng`.

**Ablauf in der Windows-Software während des Mitschnitts** (möglichst nur das):
1. Pro 3 auswählen und warten, bis die Konfiguration geladen ist.
2. **Profil 1** anlegen bzw. auswählen.
3. Unter *Tastenbelegung* **A ↔ B tauschen**.
4. **Speichern/Synchronisieren** und auf die Bestätigung warten.
5. Mit der Profiltaste auf das Profil schalten und A/B testen. Die Software zeigt die Tasten oft live an.
6. Mitschnitt mit Strg+C beenden.

Danach den Receiver wieder an Linux zurückgeben (USB-Umleitung beenden).

## 6. Auswerten

```bash
python3 proto/parse_capture.py captures/<datei>.pcapng --compare dumps/abswap_v2_on_device.bin
```

Die Ausgabe zeigt:
- die komplette Befehlsfolge (unbekannte Befehle sind markiert)
- das rekonstruierte Image, das Windows schreibt
- Byte-Unterschiede zu unserem A/B-Image

Wichtige Daten sind vor allem neue Befehle zwischen WRITE und COMMIT sowie die Werte von `crc_value` und `gamepad_mode` im Image.
