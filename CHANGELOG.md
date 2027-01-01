# Changelog / 更新日志

All notable changes to **JamesDSP for Windows** are documented in this file.  
本项目采用 [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) 风格记录每个版本的重要变更，版本号遵循 [Semantic Versioning](https://semver.org/)。

---

## [1.1.1] - 2027-01-01

### Fixed / 修复
- **Lock-safe overwrite upgrades (`installer/JamesDSP.iss`)**:
  - Fixed `DeleteFile failed; code 5 (Access Denied)` on `C:\Program Files\JamesDSP\JamesDSPAPO.dll` when upgrading while `audiodg.exe` holds the DLL loaded.
  - Stops `Audiosrv` before extracting the updated `JamesDSPAPO.dll`, retries deletion briefly, falls back to safe renaming (`JamesDSPAPO.dll.old_*`), and marks `JamesDSPAPO.dll` with `restartreplace`.
  - Restarts `Audiosrv` before `[Run]` `--install-default-device --mode auto` (`BeforeInstall: EnsureAudioServiceRunning`) so default-device APO hooking is never silently skipped on upgrades.
  - Guarantees `Audiosrv` restart recovery in both `ssPostInstall` and `DeinitializeSetup` (with service-state check, retry, logging, and localized warning dialog on unexpected failure).
  - Automatically cleans up leftover `JamesDSPAPO.dll.old_*` files on subsequent installs and uninstalls.
- **中文摘要**：修复覆盖安装时因 `audiodg.exe` 占用 `JamesDSPAPO.dll` 导致的错误代码 5（拒绝访问）；提取前自动停用 `Audiosrv` 并带重试删除、重命名避让与 `restartreplace` 兜底；在 `--install-default-device` 前提前恢复服务，并在 `ssPostInstall` / `DeinitializeSetup` 双重保障重启与残留 `.old_*` 清理。

---

## [1.1.0] - 2027-01-01

### Added / 新增
- **Preset Auto-Display & Real-Time Sync**:
  - Top-bar **Quick Preset** dropdown (`CmbQuickPreset`) and **Presets** list (`LstPresets`) now persist (`ActivePresetName`) and automatically match the active saved preset across startup, tab switches, save/load/delete, backup restore, reset, and device-profile auto-switching.
  - Added metadata-cached canonical lookup (`LastWriteTimeUtc` + `Length`) in `PresetManager.FindMatchingPreset()` to prevent UI-thread stalls during slider debounce ticks.
  - Added an actionable **`+ Save / Manage Presets...`** entry at the bottom of `CmbQuickPreset`.
  - **Reverb** (`CmbReverbPreset`) automatically detects and displays the matching preset among all 19 official `sf_reverb_preset` presets.
  - **Multimodal EQ** automatically highlights the active preset chip among all 18 official EQ presets (theme-aware).
  - **Liveprog** (`CmbBundledEel`) and **Convolver** (`LstBundledIr`) automatically highlight matching bundled scripts and IRs (with strict `hash8_` staged-filename matching to avoid false positives on custom files).
- **Direct GitHub Bug Report & Feedback Entry Points**:
  - Top-bar **Feedback** dropdown menu (*Report Bug*, *Suggest Feature*, *Copy Diagnostics*, *Open GitHub Issues*).
  - Dedicated **Feedback & Bug Report (GitHub)** card in Settings and a system tray menu shortcut.
  - Crash dialog (`App.xaml.cs`) offers one-click sanitized GitHub bug reporting with pre-filled exception summary.
  - Added `FeedbackHelper` with PII scrubbing for local (`C:\Users\<user>`), forward-slash (`C:/Users/<user>`), and UNC paths (`\\host\Users\<user>`, `\\host\C$\Users\<user>`) plus `<= 1900`-char URL clamping.
  - Added bilingual EN/ZH GitHub Issue Forms under `.github/ISSUE_TEMPLATE/` (`bug_report.yml`, `feature_request.yml`, `config.yml`).
- **中文摘要**：新增全部预设自动显示与实时同步（顶部快速预设与列表、19 套混响预设、18 套 EQ 预设胶囊、内置 Liveprog/IR 自动选中、设备切换同步及缓存加速）；新增顶栏、设置页、托盘、崩溃弹窗四大 GitHub 反馈入口与双语 Issue 模板（自动脱敏用户路径）。

### Changed / 变更
- Bumped assembly/installer/APO minor version from `1.0.0` to `1.1.0` (`JamesDSPAPO.dll` `u32MinorVersion = 1`).
- Expanded C# automated test suite to **`149/149` passing checks** (including **`535/535`** bilingual localization key parity).

---

## [1.0.0] - 2026-12-26

### Added / 新增
- **Native Windows 10/11 APO Engine (`JamesDSPAPO.dll`)**:
  - 64-bit COM DLL supporting `EFX`, `MFX`, and `SFX` roles, `CompositeFX` multi-APO coexistence, `ChildAPO` chaining, `APOInitSystemEffects3`-sized initialization, and lossless `FxProperties` backup/restore.
  - Smart **`--mode auto`** installer mode with silent WASAPI live probing for Windows 11 and Bluetooth A2DP endpoints.
- **Full 13-Module `libjamesdsp` DSP Suite**:
  - Output Control & Limiter, Dynamic Range Compander (4 TF modes), Dynamic Bass Boost, Multimodal 15-Band FIR/IIR EQ (18 official presets + flexible bands), Parametric EQ (EqualizerAPO import/export + GEQ merge), Arbitrary Response / online AutoEQ search, ViPER-DDC (446-headphone DB + 3 `.vdc`), Convolver (6 IRs + 6-slider waveform editor + per-SR IR switching), Liveprog EEL2 IDE (47 bundled scripts + live VM variables/freeze), Vacuum Tube Modeling, Soundstage Wideness, Crossfeed (7 modes + custom BS2B), and Progenitor 2 Reverb (19 presets + 17 params).
- **Material You Desktop-Adaptive WPF Console**:
  - 8 Material You palettes, Dark / Light / AMOLED modes, collapsible sidebar, real-time IN/OUT peak meters, per-device auto-switching profiles, ZIP backup/restore, and instant **English / 简体中文** language switching (`515/515` keys).
- **Built-in GitHub Releases Auto-Updater**:
  - Defaults to `Ling-san/JamesDSP-Windows` with user choices (Download / Snooze 24 h / Skip version), PE header validation, and SHA-256 verification.

### Fixed / 修复
- Fixed `VacuumTube` and `Crossfeed` (Mode 0 / Mode 99 custom BS2B) parameter resets on `OFF→ON` transitions and hardened `BassBoost`, `MultimodalEQ`, `Compander`, and `Reverb` `OFF→ON` re-application.
- Added `AssetStaging` to atomically stage user-selected IR/DDC files into `%ProgramData%\JamesDSP\user_assets\` and granted `LOCAL SERVICE` read/execute access to bundled assets so `audiodg.exe` can load them.
- Fixed Liveprog script selection compilation (validate-before-write atomic save so broken scripts never poison active config), Convolver optimization/waveform slider publishing, and Crossfeed BS2B slider auto-switching to Mode 99.
- Ported bundled `assets/liveprog/highpass200Hz.eel` from REAPER JSFX syntax to valid JamesDSP EEL2 with independent stereo filter states.
- **Automated Verification**: **`105/105`** native COM/APO checks + **`142/142`** C# cross-layer checks at both `44.1 kHz` and `48 kHz` (`47/47` `.eel`, `6/6` IR `.wav`, `3/3` `.vdc` + exported `DDCData.json`).
- **中文摘要**：首个开源正式版，提供原生 Windows 10/11 APO（含 `--mode auto` 蓝牙实时探测）、全部 13 个 DSP 模块、Material You 双语桌面界面、内置 GitHub 自动更新、`LOCAL SERVICE` 资源暂存、多项 `OFF→ON` / UI / 脚本修复与全量自动化验证。

---

[1.1.1]: https://github.com/Ling-san/JamesDSP-Windows/compare/v1.1.0...v1.1.1
[1.1.0]: https://github.com/Ling-san/JamesDSP-Windows/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/Ling-san/JamesDSP-Windows/releases/tag/v1.0.0
