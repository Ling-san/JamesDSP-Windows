# JamesDSP for Windows

> Native system-wide Windows 10/11 Audio Processing Object (APO) powered by the full `libjamesdsp` C DSP core and a Material You desktop-adaptive .NET 10 WPF console.

**English** | [简体中文](README.zh-CN.md) | [Changelog](CHANGELOG.md)

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4?logo=windows&logoColor=white)](https://github.com/Ling-san/JamesDSP-Windows/releases/latest)
[![.NET](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Native Engine](https://img.shields.io/badge/Engine-C%2FC%2B%2B%20APO%20%28libjamesdsp%29-00599C?logo=cplusplus&logoColor=white)](native/)
[![License](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)
[![Release](https://img.shields.io/github/v/release/Ling-san/JamesDSP-Windows?label=Release)](https://github.com/Ling-san/JamesDSP-Windows/releases/latest)

---

## Overview & Highlights

**JamesDSP for Windows** brings the complete JamesDSP audio processing engine natively to Windows 10/11—no external virtual audio cables, no browser extensions, and no background audio routing host required. The DSP runs directly inside Windows' Session 0 audio engine (`audiodg.exe`) as a native COM Audio Processing Object (`JamesDSPAPO.dll`).

- **Native Windows APO Engine**: 64-bit COM DLL supporting `EFX`, `MFX`, and `SFX` roles, `CompositeFX` multi-APO coexistence, `ChildAPO` chaining, `APOInitSystemEffects3`-sized initialization, and lossless original `FxProperties` backup/restore.
- **Smart Auto-Probing (`--mode auto`)**: Automatically detects the optimal hook mode (`composite-mfx`, `composite-efx`, `direct-*`) on Windows 11 and Bluetooth A2DP endpoints using silent live WASAPI probing.
- **Full 13-Module DSP Suite**: Every effect from JamesDSP / RootlessJamesDSP with bundled IRs, ViPER-DDC database, and Liveprog EEL2 scripts.
- **Material You Desktop-Adaptive UI**: Modern WPF console inspired by RootlessJamesDSP with 8 Material You color palettes, Dark / Light / AMOLED modes, collapsible sidebar, real-time IN/OUT peak meters, and zero-restart **English / 简体中文** language switching.
- **Per-Device Profiles & ZIP Backup**: Save/auto-switch audio profiles per playback endpoint and back up/restore presets, scripts, and configs as a single ZIP archive.
- **Automatic Preset Sync & GitHub Feedback**: Auto-highlights matching saved presets, official EQ/reverb presets, bundled Liveprog scripts, and IRs across the UI; includes built-in GitHub bug-report/feedback entry points (with sanitized diagnostics) and bilingual Issue Templates.
- **Built-in Auto-Updater**: Checks [GitHub Releases](https://github.com/Ling-san/JamesDSP-Windows/releases) with user choice (Download / Snooze 24 h / Skip version), PE header validation, and SHA-256 verification.

---

## All 13 DSP Modules

| # | Module | Capabilities |
|---|--------|--------------|
| 1 | **Output Control & Limiter** | Master bypass, post-gain (`-15` to `+15 dB`), lookahead limiter threshold (`-60` to `-0.1 dB`) and release (`1.5` to `500 ms`). |
| 2 | **Dynamic Range Compander** | 7-band interactive spline curve (`-1.2` to `+1.2`), granularity `0–4`, all 4 time-frequency transforms (`tf 0–3`), time constant (`0.06–0.30 s`). |
| 3 | **Dynamic Bass Boost** | Adaptive low-frequency boost (`0` to `15 dB`). |
| 4 | **Multimodal 15-Band EQ** | FIR (`0`) and 5 IIR filter orders (`4, 6, 8, 10, 12`), PCHIP / Akima interpolation, flexible custom band frequencies, and **all 18 official presets**. |
| 5 | **Parametric EQ (PEQ)** | Peaking / Low-Shelf / High-Shelf bands with preamp, interactive curve preview, EqualizerAPO import/export, and automatic merge with GraphicEQ. |
| 6 | **Arbitrary Response / AutoEQ** | Interactive node list, text editor, local import/export, and built-in **online AutoEQ search & one-click apply**. |
| 7 | **ViPER-DDC** | Built-in **446-headphone database** (`DDCData.json`) + **3 bundled `.vdc` profiles** (`Butterworth`, `FrontRearContrast`, `mh750`) + local `.vdc` import. |
| 8 | **Convolver (IR)** | **6 bundled impulse responses** (`Church.wav`, `CorredHRTF_*`, `SwapChannels.wav`), waveform preview, 3 optimization modes, visual 6-slider waveform editor, and **per-sample-rate IR switching** (`44.1–192 kHz`). |
| 9 | **Liveprog EEL2 IDE** | **47 bundled `.eel` DSP scripts**, syntax-friendly editor, live script property controls, real-time VM variable sliders, stdout log, and script freeze. |
| 10 | **Vacuum Tube Modeling** | Oversampled harmonic tube saturation with pre-gain drive (`-3` to `+12 dB`). |
| 11 | **Soundstage Wideness** | Subband stereo width control (`0–100`: narrow to wide). |
| 12 | **Crossfeed** | All **7 modes**: BS2B Weak/Strong, Out of Head HRTF, Surround 1/2 HRTF, Joe0Bloggs Realistic Surround, and custom BS2B cutoff (`300–2000 Hz`) / feed (`1.0–15.0 dB`). |
| 13 | **Virtual Room Reverb** | Progenitor 2 reverb with **all 19 official `sf_reverb_preset` presets** and **all 17 acoustic parameters** (including oversampling `osf 1–2`). |

---

## Architecture

```mermaid
flowchart LR
    UI["JamesDSP.App.exe\n(.NET 10 WPF UI)"] -->|"Atomic write"| CONF["audio.conf\n(51+ keys)"]
    UI -->|"Shared memory"| IPC["ipc_state.bin\n(Meters, Liveprog IPC)"]
    UI -->|"AssetStaging\n(SHA-256 copy)"| STAGE["%ProgramData%\\JamesDSP\\\nuser_assets\\"]
    CONF --> APO["audiodg.exe (LOCAL SERVICE)\nJamesDSPAPO.dll"]
    IPC <--> APO
    STAGE --> APO
    APO --> CORE["libjamesdsp C Core\n(256-frame ring buffer)"]
    CORE --> ENDPOINT["WASAPI Playback Endpoint\n(EFX / MFX / SFX)"]
```

- **UI <-> Engine Isolation**: The desktop app runs unelevated in user space and communicates with the Session 0 APO through `%ProgramData%\JamesDSP\audio.conf` and `ipc_state.bin` (`4600`-byte ABI-verified struct).
- **Safe Asset Access**: Because `audiodg.exe` runs under `NT AUTHORITY\LOCAL SERVICE` (which cannot read user-private folders or ungranted `Program Files` paths), `AssetStaging` atomically stages selected IR/DDC files into `%ProgramData%\JamesDSP\user_assets\`, and `JamesDSP.Configurator` grants `LOCAL SERVICE` read/execute access to bundled assets.
- **UI Bridge**: `libjamesdsp_ui.dll` exposes native EQ/IIR/compander curve calculations, IR inspection/waveform decoding, EEL2 compile validation, and offline WAV rendering via P/Invoke.

---

## Installation & Usage

### Option 1: Windows Installer (Recommended)
1. Download **`JamesDSP_Windows_Setup_1.1.1_x64.exe`** from [GitHub Releases](https://github.com/Ling-san/JamesDSP-Windows/releases/latest).
2. Run the installer (requires administrator rights to register `JamesDSPAPO.dll`).
3. Optional installer task: enable **"Automatically enable APO on the default audio device (auto-detect and live-verify)"** to automatically hook and verify your active playback device.
4. Or open **JamesDSP for Windows → Windows APO Devices**, select your playback device, keep mode on **`auto`**, and click **Install to Selected Device (Admin)**.

### Notes on Windows 11 & Bluetooth A2DP
- Bluetooth headphones (e.g., A2DP stereo endpoints) often differ in which APO slot (`MFX` / `EFX` / `SFX`) `audiodg.exe` loads. `--mode auto` tests candidate modes with a silent WASAPI probe and selects the first slot that increments the live APO heartbeat (`apoLive: true`).
- Uninstalling from a device (or running the uninstaller) restores the original backed-up `FxProperties` registry values.

---

## Building & Testing from Source

### Prerequisites
- Windows 10/11 x64
- MinGW-w64 (`gcc`, `g++`, `ar` available on `PATH`)
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) (only required for `build_installer.ps1`)

### Build Commands
```powershell
# Compile native DLLs, run all native + C# tests, and stage portable dist\
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# Full build + tests + self-contained win-x64 Inno Setup installer + release\latest.json
powershell -NoProfile -ExecutionPolicy Bypass -File .\build_installer.ps1
```

### Automated Verification Summary
Every build runs both test suites in an isolated `JAMESDSP_DATA_DIR` temp directory (never touches live Windows audio registry keys):
- **Native APO Harness (`native/tests/apo_test_harness.cpp`)**: **`105/105` checks passed** — COM/CLSID (`EFX`/`MFX`/`SFX`), discovery/RAW modes, `APOInitSystemEffects3` init, format negotiation, 1ch/6ch safety, 50-reload concurrency stress test, `OFF→ON` regressions (`VacuumTube`, `Crossfeed` Mode 0/99, `BassBoost`), Unicode Chinese paths, per-SR IR switching, Liveprog IPC variable/freeze, across both **44.1 kHz (MFX)** and **48 kHz (EFX)**.
- **C# Cross-Layer Suite (`tests/JamesDSP.Core.Tests/Program.cs`)**: **`149/149` checks passed** (`0 warnings, 0 errors`) — config/IPC ABI (`4600` bytes), preset auto-matching (`19` reverb / `18` EQ / saved `.conf`), `FeedbackHelper` (path scrubbing & URL clamping), `UpdateManager` (default GitHub feed, SemVer, SHA-256 verification), `AssetStaging`, `ApoInstallPlanner`, `UiPreferencesManager`, bilingual dictionary parity (**535/535** keys), and real WAV audio processing across **all 13 DSP modules**, **47/47 `.eel` scripts**, **6/6 IR `.wav` files**, and **3/3 `.vdc` + exported `DDCData.json`** at **both 44.1 kHz and 48 kHz**.

---

## Project Structure

| Path | Description |
|------|-------------|
| `native/common/` | Win32 APO COM interfaces, `IpcSharedState`, `DspConfig`, `DspEngineWrapper` |
| `native/apo/` | 64-bit `JamesDSPAPO.dll` COM server (`EFX` / `MFX` / `SFX`) |
| `native/ui_bridge/` | `libjamesdsp_ui.dll` P/Invoke bridge for curves, IR waveforms, EEL2 validation, WAV preview |
| `native/tests/` | `apo_test_harness.cpp` native COM & DSP verification suite |
| `src/JamesDSP.Core/` | Shared C# core (config, IPC, AutoEQ, PEQ, DDC DB, `AssetStaging`, `FeedbackHelper`, `UpdateManager`, device profiles) |
| `src/JamesDSP.Configurator/` | Elevated CLI tool for DLL registration, endpoint installation (`--mode auto`), diagnostics, and rollback |
| `src/JamesDSP.App/` | Material You desktop-adaptive .NET 10 WPF application (`Localization/` EN/ZH XAML dictionaries) |
| `tests/JamesDSP.Core.Tests/` | C# unit, ABI, localization parity, and cross-layer 44.1/48 kHz WAV test suite |
| `assets/` | Bundled `DDCData.json` (446 entries), 6 IR WAVs, 3 `.vdc` profiles, 47 Liveprog `.eel` scripts, `default.conf` |
| `third_party/libjamesdsp/` | Upstream `libjamesdsp` C DSP core and GPL-3.0 license |
| `installer/` | Inno Setup 6 script (`JamesDSP.iss`), localization, and app icon |
| `build.ps1` / `build_installer.ps1` | End-to-end build, test, portable staging, installer compilation, and `latest.json` manifest generator |
| `.github/ISSUE_TEMPLATE/` | Bilingual EN/ZH GitHub Issue Forms (`bug_report.yml`, `feature_request.yml`, `config.yml`) |
| `CHANGELOG.md` | Release history and notable changes for each version |

---

## Troubleshooting

- **APO status stays "Ready" instead of "Live"**: Make sure you ran **Install to Selected Device** with **`auto`** mode, then play audio or click **Run Diagnostics** in **Windows APO Devices**. Check `%ProgramData%\JamesDSP\apo_trace.log` for `LockForProcess` / `APOProcess` trace lines.
- **Unsigned APO loading**: The configurator automatically sets `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Audio\DisableProtectedAudioDG = 1` during `--register-dll`.
- **Convolver / ViPER-DDC file not applied**: Always select files through the UI so `AssetStaging` copies them into `%ProgramData%\JamesDSP\user_assets\`, where `audiodg.exe` (`LOCAL SERVICE`) has read access.

---

## Acknowledgments & Upstream Credits

This Windows port stands on the shoulders of the open-source audio community:
- [james34602/JamesDSPManager](https://github.com/james34602/JamesDSPManager) — Original JamesDSP engine and DSP algorithms.
- [Audio4Linux/JDSP4Linux](https://github.com/Audio4Linux/JDSP4Linux) — Upstream `libjamesdsp` C core, bundled IRs, DDC database, and Liveprog scripts.
- [ThePBone/RootlessJamesDSP](https://github.com/ThePBone/RootlessJamesDSP) — UI/UX inspiration, Material You palettes, Parametric EQ, presets, and Liveprog property conventions.
- [jaakkopasanen/AutoEq](https://github.com/jaakkopasanen/AutoEq) — Headphone frequency response measurement and equalization ecosystem.

---

## License

Licensed under the **GNU General Public License v3.0** — see [LICENSE](LICENSE) for full details.
