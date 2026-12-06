# Sahran · سهران

**English** | [العربية](README.ar.md)

Keep your Windows PC awake for as long as you choose. Sahran is a WPF app with an Arabic (right-to-left) glass-style interface. It has separate sleep and hibernate guards, shutdown blocking, an end-of-timer action, and a screen blackout that doesn't put the PC to sleep.

<p align="center">
  <img src="docs/screenshot.png" alt="Sahran main window" width="360">
</p>

## Features

- **Timer:** presets from 15 minutes to 8 hours, or no limit. You can also type a duration (`1:30`, `90`, `1.5`) or a finish time (`11:30 PM`, `23:30`). One click extends by 15 minutes.
- **Separate guards, each with its own switch:**
  - Block sleep
  - Block hibernate
  - Keep the display on
  - Block shutdown and restart
  - Ignore the laptop lid and power buttons
- **When the timer ends:** do nothing, sleep, hibernate, shut down, or restart. A one-minute warning comes first, and you can cancel or extend.
- **Screen off now:** darkens the screen and keeps the PC running (see below).
- **Tray icon** with a glass menu: status, start or stop, screen off, open window, close.
- **Single instance:** launching it a second time brings the open window forward.

## How it works

| Feature | Method |
| --- | --- |
| Block sleep, keep display on | `SetThreadExecutionState` plus a named power request (`PowerCreateRequest`) that shows up in `powercfg /requests` |
| Block hibernate | Sets "Hibernate after" in the power plan to "Never" while Sahran is awake |
| Ignore lid and buttons | Sets the lid, power button and sleep button actions to "Do nothing" in the power plan |
| Block shutdown | `ShutdownBlockReasonCreate` and refusing `WM_QUERYENDSESSION` |
| Screen off | See the next section |

Any change to the power plan is saved to `%LOCALAPPDATA%\Sahran\` before it is made. It is restored when you stop, when you exit, and on the next start if the app was killed.

## Screen off on Modern Standby laptops

On Modern Standby (S0 low power idle) laptops, turning the display off *is* the sleep transition. Windows logs it as `Kernel-Power` event 506 with the reason `SC_MONITORPOWER`. No program can turn the screen off there without the PC sleeping.

Sahran detects these machines and darkens the screen instead: a black window over each monitor, brightness set to 0, and the PC held awake. The first mouse movement or key press ends it and restores your original brightness. On other machines it uses a real display-off.

The blackout doesn't switch the panel off. It saves most of the backlight power, not all of it, and on external monitors it only hides the content.

## Limits no app can get around

- A sleep or hibernate you request yourself from the Start menu can't be blocked.
- A normal shutdown shows a confirmation with "Shut down anyway". Forced shutdowns (mandatory updates, holding the power button) are not blocked.
- Changing the power buttons or the hibernate setting may need administrator rights on some machines. If Windows refuses, the switch goes back off and the app says why.

## Build and run

Requirements: Windows 10 or 11 (the full glass effect needs Windows 11 22H2 or later) and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
# run
dotnet run --project Sahran.csproj -c Release

# one self-contained exe, no .NET install needed
dotnet publish Sahran.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist/Sahran
```

> The exe is unsigned. Machines with **Smart App Control** turned on may refuse to run it, and SmartScreen may show "Windows protected your PC" on first launch. The lasting fix is signing it with a code-signing certificate.

## Files and data

- Settings: `%LOCALAPPDATA%\Sahran\settings.json`
- Temporary backups of power-plan values, deleted once restored: `power-buttons.json`, `power-hibernate.json`, `power-brightness.json`

## Code layout

| Path | Contents |
| --- | --- |
| `MainWindow.xaml(.cs)` | Main window, timer, wiring of the guards |
| `TrayMenu.xaml(.cs)` | Tray icon menu |
| `Services/PowerGuard.cs` | Power requests for sleep and display |
| `Services/PowerPlanOverride.cs` | Temporary power-plan changes with save and restore |
| `Services/ScreenBlackout.cs` | Screen blackout and brightness |
| `Services/DisplayPower.cs` | Real display-off and Modern Standby detection |
| `Services/EndAction.cs` | Action at the end of the timer |
| `Services/TimeInput.cs` | Parsing the typed duration or finish time |
| `Controls/AirLayer.cs` | Moving air in the background |
| `Controls/FocusVisual.cs` | Focus highlight for keyboard navigation only |
| `Native/` | Win32 calls and the acrylic backdrop |
