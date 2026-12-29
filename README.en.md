<div align="center">

# MaxTool

**Redefining the Windows Handheld & Gaming PC Control Center**

[简体中文](README.md) · **English**

[![Version](https://img.shields.io/badge/version-v0.72-blue.svg)](#)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-0078D6.svg)](#)
[![Runtime](https://img.shields.io/badge/.NET-8.0-512BD4.svg)](#)
[![License](https://img.shields.io/badge/license-PolyForm%20Shield%201.0.0-orange.svg)](LICENSE)

*From performance tuning to gameplay comfort, from dashboard layout to input methods — everything is yours to define.*

</div>

---

## Key Features

### 1. Freeform Home Canvas & Appearance Studio
- **Customize like a mobile home screen**: Drag, resize, group, and hide feature cards freely with 25-step undo, 6-axis snap alignment, accidental-touch lock, and multiple layout presets (e.g., portable handheld vs. docked eGPU).
- **Deep visual styling**: 8 color themes × 6 UI styles, custom wallpapers, glass translucency, and optional screen corner rounding.
- **On-demand memory control**: Toggle 14 functional modules individually and switch between `Instant / Memory Saver / Ultra Low Memory` WebView2 modes.

### 2. Fully Customizable Performance Overlay (OSD)
- **Make the HUD truly yours**: Pick from 22 telemetry metrics, reorder by index, rename labels, assign per-metric colors, customize fonts/opacity, and add contrast shadows with live preview.
- **Dual-engine support**: Seamless switching between MaxTool's built-in overlay and RTSS with clean field handback.

### 3. Controller-First In-Game Control (QAM / Dual-Mode IME / Radial Menu)
- **6-Page Quick Access Menu**: Adjust TDP, overlay, brightness, per-app volume, peripherals, and game utilities without leaving your game.
- **Dual-Mode 9-Key Input Method**: Designed for keyboardless Windows handhelds — type smoothly with either a gamepad or touch T9 layout.
- **Global Radial Wheel & Controller Tools**: 8-direction shortcut wheel for complex hotkeys, Joy-Con merge, virtual gamepad management, and audio-to-rumble haptics.

### 4. Performance Tuning, Battery Budget & eGPU Docking
- **Battery Runtime Power Budget**: Enter how long you want to play (e.g., 120 minutes) and calculate a recommended TDP target from your remaining battery.
- **Low-Level Hardware Tuning**: TDP limits, CPU boost & EPP, rebootless core parking, CPU/GPU undervolting (silent restore after initial verification with crash-safe fallback), and per-game core affinity rules.
- **eGPU Dock Integration**: Non-BIOS-flashing dGPU curve optimization with persistent auto-restore, hot-plug detection, and automatic background NVIDIA service pause/resume on undock/redock.

### 5. Built-In Task Manager & Sleep Guard
- **15-Minute Spike Replay**: Catch micro-stutters after they happen by reviewing a rolling 15-minute timeline of CPU, GPU, NPU, and FPS metrics.
- **Background Trimming & Game Freeze**: Suspend/freeze idle games, reclaim background memory, and persist per-process scheduling rules.
- **Sleep Guard**: Protects Windows handhelds from waking up and overheating inside a carrying case, with optional pre-sleep game pause.

### 6. Portable System Settings & Game Center
- **174 Native Windows Preferences**: Preview, apply, and revert verified tweaks; export/import `.mtcfg` bundles to restore your entire setup in one click after reinstalling Windows.
- **Game Center & App Store**: Game poster library, automated save backups, optional upscaling/frame-gen manager (OptiScaler / Frayxel / MFG-Unlocker), and a curated one-click app downloader.

### 7. Native AI Assistant Interface (MCP / Local HTTP)
- Exposes 54 local MCP (Model Context Protocol) and HTTP endpoints so local AI assistants can inspect system telemetry and assist with tuning (privileged and destructive actions are locked by default and require explicit confirmation).

---

## Building from Source

> This repository contains source code only; it does not bundle third-party proprietary installers or optional external components.

- **Requirements**: Windows 10 / 11, [.NET 8 SDK](https://dotnet.microsoft.com/), Windows Desktop build tools, and WebView2 Runtime.
- **Build & Test**: See [docs/build-053.md](docs/build-053.md). Always build and test in a separate copy rather than overwriting a live installation.

---

## Community & Feedback

- **Issues & Feature Requests**: [GitHub Issues](https://github.com/Bn-Looo/MaxTool/issues)
- **Official QQ Group (CN)**: `1140160067`

---

## License, Trademarks & Notices

- **Project License**: MaxTool is licensed under the **[PolyForm Shield License 1.0.0](LICENSE)** (source-available, non-compete; personal use and non-competing modifications are permitted, while competing products are prohibited. Contact the copyright holder for separate commercial or OEM licensing).
  - `Required Notice: Copyright (c) 2026 Bn-Looo (https://github.com/Bn-Looo/MaxTool)`
- **Trademarks**: The `MaxTool` name, logo, and icons remain the property of the author and are not granted under the source license.
- **Third-Party Notices**: Thanks to PawnIO, OptiScaler, Fakenvapi, MFG-Unlocker, Frayxel, Afterglow, simple-nvidia-undervolt, and other open-source projects. See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) for all third-party and historical upstream license texts.
