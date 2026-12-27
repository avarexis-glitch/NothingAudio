# Nothing Audio for Windows

Change noise cancellation, tune the equalizer and check your battery without reaching for your phone. Nothing Audio connects directly to your paired headphones over Bluetooth. It runs offline as a single Windows executable.

**[Download the Windows app](https://github.com/avarexis-glitch/NothingAudio/releases/latest)** · [Build from source](#build-from-source) · [Report a problem](https://github.com/avarexis-glitch/NothingAudio/issues)

![Sound tab with noise cancellation, bass enhancement and spatial audio controls](docs/sound.png)

## What works

| Device | Controls | Testing |
| --- | --- | --- |
| Nothing Headphone (1) | Battery, noise control, bass, EQ, spatial audio and button assignments | Bluetooth connection and settings readout verified on Windows 11 ARM64. Some changes still need hardware testing. |
| Nothing Ear (2024) | Earbud and case battery when available, noise control, bass and EQ | Experimental. The interface has been tested with sample data. Hardware verification is pending. |

Available settings depend on your firmware. The **Device** tab also shows the firmware version and codec and lets you manage wear detection, low latency, dual connection and an existing personal sound profile when supported.

| Equalizer | Device |
| --- | --- |
| ![Advanced EQ with eight gain sliders](docs/equalizer.png) | ![Device preferences and button assignments](docs/device.png) |

Screenshots use sample data. This independent project is unaffiliated with Nothing Technology. Keep the official Nothing X mobile app for firmware updates and creating a personal sound profile.

## Get started

1. Pair your headphones in **Windows Settings → Bluetooth & devices**. Close other headphone controllers, including Ear (web), so they release the control connection.
2. Download the Windows ZIP, extract it and open **NothingAudio.exe**. The build is unsigned. You can also compile it locally using the instructions below.
3. The app first tries Headphone (1). To switch devices, choose **Disconnect** or **Cancel**, select a different pair and click **Connect**.
4. Open **Sound** for listening modes, **Equalizer** for presets and band levels, or **Device** for preferences. Click **Refresh** to read the latest values from your headphones.

Connecting only reads settings. Choosing a mode, preset or button assignment sends the change immediately. EQ sliders wait until you click **Apply levels**. **Revert** discards your slider edits. Switching presets or refreshing also discards unapplied edits.

## Troubleshooting

- **No device listed?** The app looks for the Bluetooth names `Nothing Headphone (1)` and `Nothing Ear` and the Nothing control service. Restore the original device name if you renamed it, reconnect in Windows and reopen the app.
- **Connection failed?** Check that the headphones are awake. Close other controllers and try again. Windows handles the Bluetooth channel automatically.
- **Spatial audio unavailable?** On Headphone (1), turn off bass enhancement and select a profile other than Advanced.

When opening an issue, include your device model, firmware, Windows version, what you tried and the result. Remove personal identifiers and Bluetooth addresses from screenshots.

## Build from source

The app uses C#, WPF and the Windows .NET Framework compiler. It targets AnyCPU and has been tested on Windows 11 ARM64. No NuGet packages or web runtime are required.

Download and extract the [source ZIP](https://github.com/avarexis-glitch/NothingAudio/archive/refs/heads/main.zip) or clone this repository. From the project folder in PowerShell, run

```powershell
.\Build.cmd test
.\Build.cmd
```

The first command runs offline tests for Bluetooth packets, battery decoding, EQ data and menus. It also regenerates the icon and renders preview images with simulated values. The second builds `NothingAudio.exe` in the project folder. Close any running copy before rebuilding.

## Privacy and design

The app reads paired device information from Windows and communicates with the selected device using Bluetooth RFCOMM. It has no account, analytics, cloud service or internet requirement. Choosing a black or white illustration saves only the two display preferences in `%LOCALAPPDATA%\NothingAudio\finishes.txt`.

The public build uses original vector illustrations. Its Bluetooth implementation draws on the protocol and device mappings documented in [Ear (web)](https://github.com/radiance-project/ear-web/tree/108c85457722f10475873f84425964cc0414bd1f) by the Radiance project contributors, including RapidZapper and Bendix.

## License

[GNU Affero General Public License v3.0](LICENSE.txt). Provided without warranty. Product names and trademarks belong to their respective owners.
