# Iris

Touch dashboard for the CORSAIR XENEON EDGE (14.5", 2560×720 touchscreen) on the owner's Windows gaming PC.
.NET 8 / WPF, single-file `Iris.exe`. Sibling of [Argus](https://github.com/kristianmatreolsen/Argus)
(the owner's system monitor in the notification area); the monitoring code was copied from Argus and
renamed, and the two repos are deliberately independent: never change Argus from here.

## Build and run

```powershell
dotnet build src/Iris/Iris.csproj
dotnet run --project src/Iris/Iris.csproj
```

- Iris shows its window only on a monitor running at exactly 2560×720 (or 720×2560). Without the Edge it
  sits in the tray and logs "No XENEON EDGE found".
- CPU temperature and motherboard fans need Iris elevated (tray → Restart as administrator) and the
  PawnIO driver. Everything else works unelevated.
- Single instance (`Local\Iris.SingleInstance`): quit the running Iris (tray → Exit) before starting another.
- Log: `%LOCALAPPDATA%\Iris\iris.log`. Settings: `%LOCALAPPDATA%\Iris\settings.json`.
- CI (`.github/workflows/build.yml`) builds every push on windows-latest; tags `v*` publish a release.

## Architecture

- `App.xaml.cs`: tray icon and menu, single instance, starts the services, finds the Edge
  (`EdgeDisplayLocator`) and shows/moves/hides `IrisWindow` on display changes.
- `IrisWindow`: borderless, never activated (`WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`, so tapping it doesn't
  take focus from a game), placed with `SetWindowPos` over the whole monitor. Content is a fixed
  2560×720 design surface in a `Viewbox`. Pages sit side by side in `PageStrip` (inside a `Canvas`, so it
  isn't clipped to one page) and a `TranslateTransform` moves it. Swipe = preview mouse events (touch is
  promoted to mouse), finger-follow, snap with velocity; ignores drags that start on a `Slider`.
  Pages: 0 Monitoring · 1 Home (start) · 2 Media · 3 Audio · 4 Settings. Returns home after
  `ReturnHomeAfterSeconds` without a touch.
- `Controls/MonitoringPanel`: the monitoring tiles; `Pairs` = number of two-tile columns next to the
  status tile (full page 5, home 3 or 4). Tap a graph to cycle the graph span.
- `Controls/NowPlayingPanel` (home), `Pages/MediaPage`, `Pages/AudioPage`, `Pages/SettingsPage`.
- `Services/TelemetryService`: 1 s refresh loop on a background task (hardware every second, system info
  every 30 s, batteries every minute), `TelemetryHistory` for graphs, `Updated` event on the UI thread.
- `Services/MediaService`: Windows media sessions (`GlobalSystemMediaTransportControlsSessionManager`),
  polled every second; properties re-read on change.
- `Services/AudioService`: NAudio Core Audio (master volume/mute, communications mic mute, per-app session
  volume) polled every second; default output switching through the undocumented `IPolicyConfig` COM
  interface (same approach as EarTrumpet/SoundSwitch).
- Copied from Argus (keep in sync by hand only when wanted): `HardwareMonitorService` (LibreHardwareMonitor +
  PawnIO), `FrameRateService` (bundled PresentMon, session name `IrisTelemetry-<user>`),
  `DeviceBatteryService`, `SystemInfoService`, `SystemCapabilities`, `StartupService` (Task Scheduler,
  task "Iris"), `AppLog`.
- `Themes/Styles.xaml`: shared colours and touch styles (`Tile`, `TouchButton`, `PillButton`,
  `TouchSlider`). `Tag="On"` / `Tag="Danger"` switch a button's look.

## Conventions

- Sized for fingers on a 2560×720 surface: touch targets ≥ 64 design px, body text ≥ 17 px.
- Everything local: no network requests besides what the copied Argus code already does (none at runtime).
- Avoid type names that clash with WPF (`System.Windows.Controls.MediaState` broke the first build).
- Comments explain why, in plain English, like the existing code.
- Commit messages: short imperative subject, body explaining why.

## Status (v0.1, not yet tagged)

- First real run on the Edge: Monitoring worked; the other pages rendered blank. Fixed by putting
  `PageStrip` in a `Canvas` (needs verifying on the Edge).
- Not yet verified on hardware: swipe feel, media controls, audio sliders and output switching, settings
  page, sharpness at the Edge's Windows scale (app is PerMonitorV2 DPI aware), FPS while a game is in front.
- Test checklist: startup on the Edge only · admin restart removes the warning chip · real sensor values ·
  FPS follows a game when the Edge is tapped · swipe between all five pages, taps don't change page by
  accident, back to home after the timeout · media title/cover/controls · master and per-app volume,
  mic mute, output switching · settings apply immediately · text crisp.
- Next: README screenshots from the real Edge (Win+Shift+S), new social preview with a real screenshot,
  tag v0.1.0 with `docs/releases/v0.1.0.md` as release notes.
- Ideas for later (owner's wishes, keep Iris separate from Argus): Discord voice panel, game launcher,
  WoW combat-log companion, game clock / break reminder, night dimming.
