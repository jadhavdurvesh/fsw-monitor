# FSW Monitor for Windows

Native WinUI 3 (C# / .NET 8) app. No browser/WebView: all UI is native XAML and the charts are drawn
on the GPU with Win2D. Talks to the ESP32 over Bluetooth LE using Windows' built-in BLE APIs.

## Requirements
- Windows 10 (2004+) or Windows 11, with a Bluetooth 4.0+ adapter (Bluetooth turned on)
- **.NET 8 SDK** and **Visual Studio 2022 17.8+** with the ".NET desktop development" workload
  (no extra WinUI workload needed: the Windows App SDK comes from NuGet)

## Build and run
Visual Studio: File > Open > Project/Solution > `FswMonitor.csproj`, set the platform to **x64**, press F5.

Command line:
```
dotnet build -c Release -p:Platform=x64
dotnet run  -c Release -p:Platform=x64
```
If a build error mentions a package version, change the `Version` of `Microsoft.WindowsAppSDK` /
`Microsoft.Graphics.Win2D` in `FswMonitor.csproj` to the newest stable shown on nuget.org.

## Using it
1. Flash `firmware/FINAL_FSW_BLE` to the ESP32 (see top-level README).
2. Open the app > **Live** > **Connect**, then choose a tab:
   - **Bluetooth**: pick `FSW-Monitor-XXXX`.
   - **WiFi**: nothing to click, the app is already listening on port 5000. Make sure `SERVER_IP` in the firmware is
     the PC address shown there. No Python server is needed (close it if it is running, it uses the same port).
3. **Start** sends the same READY command as before (baselines are captured, keep sensors still).
4. Watch the cards, **Graphs** (hover for values, pause, 30 s / 2 min / 10 min / all), **Analysis**.
5. **Stop** ends the run; it is saved automatically to `Documents\FSW Monitor\Sessions\*.csv`.

Both connection types give the same data and the same screens. The side bar shows which one is active.

## Screens
| Screen | What it does |
|---|---|
| Live | Connection, sensor-health chips, Start/Stop, 4 live cards with sparklines, temperature overview, activity log |
| Graphs | Temperature, ΔTemperature, Force, Vibration (X/Y/Z/resultant); time window, pause, hover tooltips |
| Analysis | Min/max/mean/RMS/σ/peak time for 9 channels, heating rate, T1−T2 gradient, force variation, alarm limits |
| Calibration | Per-channel 2-point or zero-offset calibration for T1, T2 and Force, live noise readout, history |
| Sessions | Saved runs: summary, review in Analysis, save a copy, delete, open folder |

## Calibration
Applied inside the app (gain and offset) to every new sample and stored in
`%LOCALAPPDATA%\FswMonitor\calibration.json` with history. Raw values are also saved in each CSV
(`raw_*` columns). The firmware is not changed. Capturing points requires the device to be streaming.

## Known limitations
- Sample rate is the firmware's 2 Hz, so there is no vibration FFT (it would only span 0-1 Hz).
  Real spectral analysis needs a faster firmware sample loop.
- Firmware sends |force|, |acceleration| and |temperature change| (absolute values), so direction is unknown.
- Start captures baselines in the firmware and takes a few seconds; the app shows "Starting...".
- Not compiled or run in the environment where it was written (no Windows/.NET available). Expect to fix a few
  small compile errors on the first build; they are most likely in XAML attribute names or package versions.
