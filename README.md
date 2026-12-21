# FSW Monitor

IoT monitor for **Friction Stir Welding**: an ESP32 reads two thermocouples (MAX6675), a load cell (HX711) and
an accelerometer (ADXL345), and streams them over **Bluetooth LE** to a native Windows app.

```
firmware/FINAL_FSW_BLE   ESP32 firmware (your original FINAL_FSW + a BLE layer, every addition tagged [BLE ADDED])
windows-app/FswMonitor   Native WinUI 3 (C#) app: live view, graphs, analysis, calibration, sessions
tests/                   Logic tests (run in CI)
```

## Get the built app (no tools needed)
1. Push this repo to GitHub (see below). 2. Open the **Actions** tab > latest run > **Artifacts**.
3. Download `FswMonitor-win-x64` (the app) and `FINAL_FSW_BLE-firmware` (compiled .bin files).
4. Unzip the app, run `FswMonitor.exe`. Needs Windows 10/11 + Bluetooth 4.0+ and the **.NET 8 Desktop Runtime**
   (https://dotnet.microsoft.com/download/dotnet/8.0).

Tag a release to publish the zip on the Releases page: `git tag v1.0.0 && git push origin v1.0.0`.

## Flash the firmware
Arduino IDE, install library **NimBLE-Arduino (2.x)** plus ADXL345 / Unified Sensor / HX711, open
`firmware/FINAL_FSW_BLE/FINAL_FSW_BLE.ino`, upload. Serial Monitor @115200 should show `BLE advertising as: FSW-Monitor-XXXX`.

## WiFi / Flask still works
The firmware is your original `FINAL_FSW.ino` with a BLE layer added (one original line changed). WiFi and the Flask
server work exactly as before. With a BLE app connected they run **at the same time**: the ESP32 keeps posting to
the server while the answer comes back, and if the server is not running it pauses WiFi for 30 s so Bluetooth data is
never stalled. Change `WIFI_MODE_WITH_BLE` at the top of the BLE section: `0` always send WiFi (original behaviour),
`1` auto (default), `2` never send WiFi while the app is connected.

## Push to GitHub
```
git init
git add .
git commit -m "FSW Monitor: BLE firmware + Windows app"
git branch -M main
git remote add origin https://github.com/<you>/<repo>.git
git push -u origin main
```
Or on github.com: New repository > "uploading an existing file" > drag in the contents of this folder
(make sure the `.github` folder is included; it is hidden on some systems).

More detail: `windows-app/README.md`.
