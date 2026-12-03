<h1>
  <img src="logo.png" width="48" height="48" alt="Iris logo" />
  Iris
</h1>

**Iris** is a touch dashboard for the [CORSAIR XENEON EDGE](https://www.corsair.com/xeneon-edge) 14.5" touchscreen on a Windows gaming PC. It fills the Edge with live PC monitoring next to media and audio controls, and you swipe between full-screen pages.

Named after Iris, the winged messenger goddess of the rainbow, who served Hera alongside the hundred-eyed watchman Argus. The monitoring is adapted from [Argus](https://github.com/kristianmatreolsen/Argus), the system monitor in the notification area by the same author.

---

## ✨ Features

- **📟 Made for the Edge only**: finds the 2560×720 screen, fills it, follows resolution changes and replugging, and stays out of the way on every other monitor.
- **👆 Never steals focus**: tapping the Edge leaves your game in the foreground, so the game keeps keyboard and mouse, and FPS keeps measuring the game.
- **↔️ Swipe between pages**: the pages follow your finger and snap into place. Pages other than home return to home after 45 seconds without a touch.

| Page | What it shows |
| :--- | :--- |
| **Monitoring** | Everything: CPU and GPU load, temperature and power, FPS with 1% lows, memory, network, fans, storage health, device batteries |
| **Home** (start page) | CPU, GPU, FPS and memory next to now playing, master volume and mic mute |
| **Media** | Large cover, title and touch controls for whatever is playing (Spotify, browsers, media players) |
| **Audio** | Master volume, output device switching, a big mic mute button, and volume per app |
| **Settings** | Graph history, home page layout, back-to-home timer, temperature colours, start with Windows |

- **📈 Grafana-style graphs** with warning colours; tap any graph to switch between 30 s, 2, 5 and 10 minutes.
- **🔒 Local only**: no network requests, no telemetry. Settings and log stay in `%LOCALAPPDATA%\Iris`.

---

## 🛠️ Requirements

| Requirement | Details |
| :--- | :--- |
| **Screen** | CORSAIR XENEON EDGE at its native 2560×720, extended (not mirrored) in Windows display settings, in **monitor mode** (not showing iCUE widgets) |
| **Operating system** | Windows 10 / 11 (64-bit) |
| **Permissions** | CPU temperature and motherboard fans need Iris to run as administrator and the free [PawnIO](https://pawnio.eu/) driver. Iris shows a "tap to run as admin" chip when they're missing. |
| **Developers** | [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) |

---

## 🚀 Install and run

### Download
1. Download `Iris.exe` from the latest [release](https://github.com/kristianmatreolsen/Iris/releases), or the `Iris-Standalone-Executable` artifact of the latest [build](https://github.com/kristianmatreolsen/Iris/actions).
2. Put it in a folder only administrators can change (e.g. `C:\Program Files\Iris`) and run it.
3. Right-click the Iris icon in the notification area → **Restart as administrator**, then **Start with Windows**.

### Build from source
```powershell
git clone https://github.com/kristianmatreolsen/Iris.git
cd Iris
dotnet run --project src/Iris/Iris.csproj
```

Standalone single-file build:
```powershell
dotnet publish src/Iris/Iris.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish/
```

---

## ⚙️ Settings

Swipe to the **Settings** page on the Edge: changes apply right away. Everything is stored in `%LOCALAPPDATA%\Iris\settings.json` (tray → **Open settings file**); fan names are only set there, since they need a keyboard. Changes made in the file apply the next time Iris starts.

| Setting | Default | Meaning |
| :--- | :--- | :--- |
| `CpuTempWarning` / `CpuTempCritical` | 85 / 95 | °C where CPU graphs turn amber / red |
| `GpuTempWarning` / `GpuTempCritical` | 80 / 87 | °C where GPU graphs turn amber / red |
| `GraphSpanSeconds` | 120 | Graph history (30, 120, 300 or 600); also changed by tapping a graph |
| `HomeMonitoringPercent` | 65 | Share of the home page used by monitoring (40–80) |
| `ReturnHomeAfterSeconds` | 45 | Back to home after this long without a touch (0 = off) |
| `FanNames` | `{}` | Custom fan names keyed by sensor id, e.g. `"/lpc/nct6701d/0/fan/2": "Front"` |

---

## 🧰 Troubleshooting

| Symptom | Fix |
| :--- | :--- |
| Nothing appears on the Edge | Check that the Edge runs at 2560×720 and is extended in **Windows Settings → Display**, and switched to monitor mode in iCUE. The log (tray → Open log folder) says whether it was found. |
| CPU temperature or fans show `--` | Run Iris as administrator and install [PawnIO](https://pawnio.eu/). Vendor tools such as ASUS Armoury Crate can block the sensor chip. |
| Running Iris and Argus together | Works, but both read the sensors and both run PresentMon. Use Argus on the PC and Iris on the Edge, or quit one while gaming if you see sensor dropouts. |
| Something else | Tray → **Open log folder** (`%LOCALAPPDATA%\Iris\iris.log`). |

---

## 🏷️ Releasing

Every push builds Iris on Windows with GitHub Actions. Pushing a version tag publishes a release:

```powershell
git tag v0.1.0
git push origin v0.1.0
```

---

## 📄 License and trademarks

Distributed under the MIT License. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for the bundled components.

*Iris is not affiliated with or endorsed by CORSAIR. CORSAIR, XENEON and XENEON EDGE are trademarks of CORSAIR.*
