# MaxTool

[简体中文](README.md) · **English**

MaxTool is a Windows utility for managing games and handheld PCs. Use the main console to configure and inspect settings. The in-game panel offers quick controls available for the current game and device.

## Where to look

| Task | Where to find it |
| --- | --- |
| Check power, temperatures, fans or the overlay | **Quick controls**. A saved value is not proof that the device applied it. |
| Find games, work with saves or manage graphics components | **Game Center**. Removing a game from the list does not uninstall it. Graphics compatibility hints are based on local inspection, not per-game test results. |
| Pick processor limits or priority for a game | **CPU Scheduling → Core Scheduling → Deep Tuning**. The saved profile and the observed state of the running game are shown separately. |
| Review or change a Windows preference | **System Settings**. Preview native changes before applying them. Entries marked as Windows Settings shortcuts only open the corresponding page. Revert is available for confirmed changes this tool recorded. |
| Locate data, check the version or import old display preferences | **About → Version and data locations**. Review the differences first; only supported display preferences are imported when you confirm. |

Available hardware controls, controllers, shortcuts and external components depend on the device, driver and Windows version. This repository is source code, not an installer or a bundle of optional components.

## Build

Build on Windows with the .NET 8 SDK and Windows desktop build tools; the UI uses WebView2. See [build and verification](docs/build-053.md) and test a separate copy. Do not patch a live installation or overwrite its user configuration with a source delta.

## Attribution and licenses

- **Project License**: MaxTool is licensed under the **[PolyForm Shield License 1.0.0](LICENSE)** (source-available, non-compete; contact the copyright holder for separate commercial licensing).
  - `Required Notice: Copyright (c) 2026 Bn-Looo (https://github.com/Bn-Looo/MaxTool)`
- **Trademarks**: The `MaxTool` name and logo remain the property of the author and are not granted under the source license.
- **Third-Party & Upstream Notices**: Thanks to the PawnIO, OptiScaler, Fakenvapi, MFG-Unlocker and Frayxel projects. These are separate components; availability depends on what is installed and supported on the device. Parts of this project are derived from an earlier MIT-licensed HaloDeck version (Copyright (c) 2026 HaloDeck Contributors). See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) for all upstream and dependency license texts.
