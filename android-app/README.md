# FSW Monitor for Android

Native Android app (Kotlin + Jetpack Compose). Same features and the same screens as the Windows app:
Live, Graphs, Analysis, Calibration, Sessions. It connects to the ESP32 over **Bluetooth LE** or **WiFi**.

## Get the app (no tools needed)
1. Push this repo to GitHub. Open **Actions** > latest run > **Artifacts** > `FswMonitor-android-apk`.
2. Download it to the phone, open `app-debug.apk`, allow "install unknown apps" when asked.
   (Or tag a release: `git tag v1.0.0 && git push origin v1.0.0`, the APK is attached to the release.)

## Build it yourself
Open the `android-app` folder in Android Studio (Koala or newer) and press Run. Or on the command line:
```
cd android-app
./gradlew :app:testDebugUnitTest :app:assembleDebug
```
APK: `app/build/outputs/apk/debug/app-debug.apk`. Needs JDK 17 and the Android SDK (platform 34).

## Using it
- **Bluetooth**: Live > Connect > Bluetooth > allow the permission > pick `FSW-Monitor-XXXX`. Needs Android 8 or newer.
- **WiFi**: the app runs the receiver itself (port 5000), no separate server. Live > Connect > WiFi shows this phone's
  address. Put it in `SERVER_IP` in the firmware. If the ESP32 joins this phone's hotspot (like your "POCO M2 Pro"
  setup but with the app on that phone), use the hotspot address the app shows.
- **Start / Stop** work the same as on Windows. Runs are saved as CSV (same format as Windows, files open on both) in the
  app's Documents folder; Sessions > a run > **Share** sends the CSV anywhere.
- The screen stays on while recording so the connection is not cut. Keep the app open during a run.

## How it is organised
```
core/   no Android code, unit tested: protocol, calibration, analysis, CSV, WiFi server, session logic (MonitorCore)
link/   BleClient (Android Bluetooth API)
ui/     Compose screens, GPU-drawn LineChart
MonitorViewModel.kt   connects the pieces
```
The logic in `core/` is a port of the Windows app, so both apps behave the same. Tests are in `app/src/test`.

## Honest status
- The `core/` logic compiles and its 13 unit tests pass (they include the real firmware bytes, the WiFi server and a CSV
  written by the Windows app). The Bluetooth client and the Compose screens could not be compiled where this was written
  (no Android SDK), so the first GitHub build is their first real compile. Expect to fix a few small errors.
- Background use is not handled: if Android closes the app, recording stops. A foreground service would fix that later.
- Shared database: not connected yet, see `docs/DATABASE.md`.
