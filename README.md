# FSW Monitor

IoT monitor for **Friction Stir Welding**: an ESP32 reads two thermocouples (MAX6675), a load cell (HX711) and
an accelerometer (ADXL345), and streams them over **Bluetooth LE** to a native Windows app.

```
firmware/FINAL_FSW_BLE   ESP32 firmware (your original FINAL_FSW + a Bluetooth layer)
windows-app/FswMonitor   Native Windows app (WinUI 3, C#)
android-app              Native Android app (Kotlin, Jetpack Compose)
supabase/ + docs/        Shared database (prepared, not connected yet)
tests/                   Windows-side logic tests (the Android tests are in android-app/app/src/test)
```
Both apps have the same screens: Live, Graphs, Analysis, Calibration, Sessions. Both connect over Bluetooth or WiFi.

## Get the built app (no tools needed)
1. Push this repo to GitHub (see below). 2. Open the **Actions** tab > latest run > **Artifacts**.
3. Download `FswMonitor-win-x64` (Windows app), `FswMonitor-android-apk` (Android app) and `FINAL_FSW_BLE-firmware` (compiled .bin files).
4. Windows: unzip the app, run `FswMonitor.exe`. Android: see `android-app/README.md`. Needs Windows 10/11 + Bluetooth 4.0+ and the **.NET 8 Desktop Runtime**
   (https://dotnet.microsoft.com/download/dotnet/8.0).

Tag a release to publish the zip on the Releases page: `git tag v1.0.0 && git push origin v1.0.0`.

## Flash the firmware
Arduino IDE, install library **NimBLE-Arduino (2.x)** plus ADXL345 / Unified Sensor / HX711, open
`firmware/FINAL_FSW_BLE/FINAL_FSW_BLE.ino`, upload. Serial Monitor @115200 should show `BLE advertising as: FSW-Monitor-XXXX`.

## Two ways to connect (same screens, same data)
The ESP32 sends the same readings two ways and the app can receive either one:

| | Bluetooth | WiFi |
|---|---|---|
| How | Connect > Bluetooth > pick `FSW-Monitor-XXXX` | Connect > WiFi (the app listens by itself) |
| Needs | PC Bluetooth, within about 10 m | ESP32 and PC on the same WiFi |
| Start / Stop | instant | picked up on the next poll (up to 0.5 s) |

**You do NOT need to start a separate server.** The app has the server built in: it listens on port 5000 and
understands the same three messages the ESP32 already sends (`/api/data`, `/api/event`, `/api/command`), so the
firmware does not change. `esp32_web_server.py` is no longer needed. Do not run it at the same time as the app
(both want port 5000).

WiFi setup, once:
1. Open the app > Connect > WiFi. It shows this PC's address, for example `192.168.1.20`.
2. In the firmware set `SERVER_IP` to that address (`SERVER_PORT` stays 5000), upload.
3. The first time, Windows asks to allow the app through the firewall: click Allow (private networks).

If both are connected the app uses one at a time (the one you connected last) so readings are never counted twice.
The firmware keeps sending WiFi even while Bluetooth is connected (`WIFI_MODE_WITH_BLE`: 0 always, 1 auto = default,
2 never). In auto mode it pauses WiFi for 30 s if the server does not answer, so Bluetooth is never slowed down.

## Shared database (later)
`supabase/schema.sql` and `docs/DATABASE.md` prepare a shared database (Supabase) so both apps can see the same
sessions and calibrations. Both apps already have a disabled hook for it. Nothing is uploaded today.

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
