# SMonitor

[🇬🇧 English](README.md) • [🇷🇺 Русский](README.ru.md)

**SMonitor** is a fast, modern Windows 11 desktop utility that combines multi-monitor & `Win+P` display switching, a searchable multi-clipboard with offline image OCR, an animated paste picker, and smart typing auto-correct with layout switching.

<p align="center">
  <a href="https://github.com/xFINISHx/SMonitor/releases/latest/download/SMonitor-win-Setup.exe">
    <strong>⬇ Download SMonitor Installer (Windows x64)</strong>
  </a>
  &nbsp;•&nbsp;
  <a href="https://github.com/xFINISHx/SMonitor/releases/latest">All Releases &amp; Portable ZIP</a>
</p>

---

## Features

- **Monitors & Display Modes (`Win+P`)**
  - Switch output directly between **1st Screen Only**, **2nd Screen Only**, **Extend**, **Duplicate**, or **Toggle 1st ↔ 2nd** via hotkeys, tray menu, UI, or `.lnk` desktop shortcuts.
  - Move cursor and active windows across monitors (`Extend` mode) with DPI-aware scaling, cursor position memory, and a click-through frosted HUD overlay.
  - Generate Desktop / Start Menu shortcuts and Windows Taskbar Jump List actions.

- **Multi-Clipboard with Offline OCR Search**
  - Automatically stores copied text, images, screenshots, and file paths in a local SQLite database (`%AppData%\SMonitor\history.db`).
  - Recognizes text inside images and screenshots offline using built-in **Windows OCR** so you can search screenshots by the words shown on them—even when typing in the wrong keyboard layout.
  - Pin favorites, inspect previews, copy/re-scan OCR text, and exclude password managers automatically.

- **Animated Paste Picker**
  - Hold `Ctrl+V` (or press `Ctrl+Alt+V`) to open a smooth floating glass picker right next to your text cursor.
  - Quick tap `Ctrl+V` pastes normally; holding lets you search, navigate with arrows, or press `1–9` to paste immediately.

- **Smart Auto-Correct & Layout Switcher**
  - Detects words typed in the wrong layout (`ghbdtn` → `привет`, `руддщ` → `hello`) using embedded Hunspell dictionaries (`ru_RU` + `en_US`), fixes the text, switches the system layout, and plays a synthesized mechanical click sound.
  - Fixes common typos, supports instant undo with `Backspace`, and automatically disables itself inside password fields, fullscreen apps, and excluded terminals/IDEs.

- **Modern Fluent UI & One-Click Auto-Updates**
  - Windows 11 Acrylic & Mica transparency, Dark / Light / System themes, and live **English / Russian** switching without restarting.
  - Built-in background updates via [Velopack](https://velopack.io) — notifies when a new version is released and updates in one click.

---

## Screenshots

| Monitors & Display Modes (RU) | Settings & Appearance (EN) |
|---|---|
| ![Monitors](docs/screenshots/monitors_ru.png) | ![Settings](docs/screenshots/settings_en.png) |

---

## Default Hotkeys

| Action | Default Shortcut |
|---|---|
| Toggle 1st ↔ 2nd screen | `Ctrl+Alt+M` |
| 1st screen only / 2nd screen only | `Ctrl+Alt+F1` / `Ctrl+Alt+F2` |
| Extend / Duplicate displays | `Ctrl+Alt+F3` / `Ctrl+Alt+F4` |
| Next / Previous monitor (cursor) | `Ctrl+Alt+Right` / `Ctrl+Alt+Left` |
| Move active window to next / prev monitor | `Ctrl+Alt+Shift+Right` / `Ctrl+Alt+Shift+Left` |
| Jump to monitor `1..9` / Move window | `Ctrl+Alt+1..9` / `Ctrl+Alt+Shift+1..9` |
| Animated paste picker | Hold `Ctrl+V` or `Ctrl+Alt+V` |
| Clipboard history | `Ctrl+Alt+H` |
| Convert last word / Convert line | `Pause` / `Shift+Pause` |

All shortcuts are customizable in the app.

---

## Installation & Updates

1. Download **`SMonitor-win-Setup.exe`** from [Releases](https://github.com/xFINISHx/SMonitor/releases/latest) and run it (no separate .NET runtime required).
2. Future versions are downloaded automatically in the background and applied in one click from the top banner or the **Updates** tab.

---

## Building from Source

Requirements: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 10/11 (`win-x64`).

```powershell
dotnet test tests\SMonitor.Tests -c Release
dotnet build SMonitor.sln -c Release
```

To package a release (and optionally upload it to GitHub Releases):

```powershell
# Local build into dist\releases\
powershell -ExecutionPolicy Bypass -File scripts\release.ps1 -Version 1.0.1

# Build & publish directly to GitHub Releases (uses $env:GITHUB_TOKEN)
$env:GITHUB_TOKEN = "ghp_..."
powershell -ExecutionPolicy Bypass -File scripts\release.ps1 -Version 1.0.1 -PublishGitHub
```

## License

[MIT](LICENSE)
