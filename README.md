# The Ultimate Share

Send files between your own phone, tablet and PC over the same Wi-Fi. Pair once, then just drop a file and it lands on the devices you picked.

- **Android**: share-sheet target, file picker, clipboard text, receives in the background into `Downloads/UltimateShare`
- **Windows**: drag and drop, tray icon, right-click → Send to → Ultimate Share, clipboard files/text
- **Pairing**: a 6-digit code shown on one device and typed on the other (ECDH P-256 key exchange authenticated by the code)
- **Transfers**: direct device-to-device over TCP, AES-256-GCM encrypted, no cloud, no server
- **Discovery**: UDP broadcast on the local network (port 48766), transfers on TCP 48765

Artifacts: `ultimateshare-android` (APK) and `ultimateshare-windows` (single exe, no install).
