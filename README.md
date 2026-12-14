![Mini Player by GALDREN STUDIO](assets/cover.png)

[Русский](README.ru.md) · [Download for Windows](https://github.com/galdren1/galdren-mini-player/releases/latest)

# Mini Player

Control the active Windows media session from a compact window. See the track, artist, artwork and timeline whenever the source app supplies them.

![Mini Player window](assets/screenshot.png)

![Mini Player controls and Bluetooth Battery on the Windows taskbar](assets/taskbar.png)

## Install

Download the Windows x64 MSI from [GitHub Releases](https://github.com/galdren1/galdren-mini-player/releases/latest) and open it. Setup can use a folder you choose, adds a Start menu shortcut and offers **Start with Windows**. It installs for your account and includes the runtime. Compare the MSI with the release's SHA-256 file. This installer is unsigned.

Start playback in a compatible desktop app or browser tab. Open **Mini Player** from Start. You can move and resize the window or put it above other windows from Settings. Closing the window keeps Mini Player in the tray. Choose **Exit** in the tray menu to quit.

The optional strip places artwork, playback controls and the timeline on the main Windows taskbar. It uses the accessible bounds of app buttons and taskbar controls to shrink and expand as space changes. Click the timeline to seek or drag to preview a position before releasing. Click the artwork to reopen the main window. The strip hides in fullscreen mode, on a hidden taskbar or when it cannot identify enough space. Install Bluetooth Battery alongside Mini Player to show battery levels nearby.

On a computer with GALDREN WORKSTATION, close the older music panel before using this taskbar strip.

- Play and pause, skip and seek are available when the current session supports them.
- Compact mode, light/dark/system themes, English/Russian and startup are available in Settings.
- Optional shortcuts are **Ctrl+Alt+F9** for play/pause, **Ctrl+Alt+F10** for previous and **Ctrl+Alt+F11** for next.
- Update checks run on request and open GitHub only with your agreement.

**Requirements** · Windows 11 x64 and a playback source that exposes a Windows media session. Windows 10 and ARM64 are outside the tested configuration.

Mini Player uses Windows Global System Media Transport Controls. Artwork, track details, seeking and skip availability vary by source. Global shortcuts cannot take over combinations another app has registered.

## Build from source

Install the .NET 10 SDK and PowerShell 7 on Windows. The project restores WiX from NuGet.

```powershell
./scripts/build.ps1
```

The build runs the automated checks and writes the MSI and SHA-256 to `artifacts/release`. To remove the app use Windows **Settings → Apps → Installed apps**. Settings in `%LOCALAPPDATA%\GALDREN STUDIO\Mini Player` are kept for a reinstall and can be removed after uninstall.

[Changelog](CHANGELOG.md) · [Security](SECURITY.md) · [Licensing and notices](LICENSING.md)
