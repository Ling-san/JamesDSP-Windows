# JamesDSP for Windows

> 原生 Windows 10/11 全局音频处理引擎（APO COM DLL）+ 完整 `libjamesdsp` C 核心（全部 13 模块）+ Material You 桌面自适应 .NET 10 WPF 控制台。

[English](README.md) | **简体中文** | [更新日志](CHANGELOG.md)

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4?logo=windows&logoColor=white)](https://github.com/Ling-san/JamesDSP-Windows/releases/latest)
[![.NET](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Native Engine](https://img.shields.io/badge/Engine-C%2FC%2B%2B%20APO%20%28libjamesdsp%29-00599C?logo=cplusplus&logoColor=white)](native/)
[![License](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)
[![Release](https://img.shields.io/github/v/release/Ling-san/JamesDSP-Windows?label=Release)](https://github.com/Ling-san/JamesDSP-Windows/releases/latest)

---

## 项目简介与核心特性

**JamesDSP for Windows** 将完整的 JamesDSP 音频处理引擎原生移植到 Windows 10/11 —— 无需虚拟声卡、无需浏览器插件，也无需常驻音频转发宿主。DSP 直接作为原生 COM 音频处理对象（`JamesDSPAPO.dll`）运行在 Windows Session 0 音频服务（`audiodg.exe`）中。

- **原生 Windows APO 引擎**：64 位 COM DLL，支持 `EFX` / `MFX` / `SFX` 三种角色、`CompositeFX` 多 APO 共存、`ChildAPO` 串联、`APOInitSystemEffects3` 初始化尺寸兼容，以及无损备份/还原原始 `FxProperties`。
- **智能自动探测（`--mode auto`）**：针对 Windows 11 与蓝牙 A2DP 耳机端点，通过静音 WASAPI 实时探针自动尝试候选模式（`composite-mfx`、`composite-efx`、`direct-*`），自动选中真实生效的挂载槽位。
- **完整 13 个 DSP 音效模块**：覆盖 JamesDSP / RootlessJamesDSP 全部音效模块，内置脉冲响应、ViPER-DDC 耳机数据库与 Liveprog EEL2 脚本。
- **Material You 桌面自适应界面**：参考 RootlessJamesDSP 风格的现代 WPF 控制台，提供 8 套 Material You 配色、深色 / 浅色 / AMOLED 模式、可折叠侧边栏、实时 IN/OUT 电平表，以及免重启的 **简体中文 / English** 双语切换。
- **按设备自动切换配置 & ZIP 备份**：支持为不同播放设备保存并自动切换独立配置，支持预设/脚本/配置文件一键 ZIP 备份与还原。
- **预设自动同步与 GitHub 反馈入口**：自动识别并高亮匹配的已保存预设、官方 EQ/混响预设、内置 Liveprog 脚本与脉冲响应；内置 GitHub Bug 反馈与建议入口（自动附带脱敏诊断信息）及中英双语 Issue 模板。
- **内置自动检测更新**：默认对接 [GitHub Releases](https://github.com/Ling-san/JamesDSP-Windows/releases)，支持用户自主选择（下载更新 / 24 小时后提醒 / 跳过此版本），并自动校验 PE 文件头与 SHA-256。

---

## 全部 13 个 DSP 音效模块

| # | 模块 | 功能说明 |
|---|------|----------|
| 1 | **输出控制与限幅器** | 主开关旁通（位级一致）、后置增益（`-15` ~ `+15 dB`）、限幅器阈值（`-60` ~ `-0.1 dB`）与释放时间（`1.5` ~ `500 ms`）。 |
| 2 | **动态范围压缩（Compander）** | 7 段交互样条曲线（`-1.2` ~ `+1.2`）、粒度 `0–4`、全部 4 种时频变换模式（`tf 0–3`）、时间常数（`0.06–0.30 s`）。 |
| 3 | **动态低音增强（Bass Boost）** | 自适应低频增强（`0` ~ `15 dB`）。 |
| 4 | **多模式 15 段均衡器** | FIR（`0`）及 5 档 IIR 滤波器阶数（`4, 6, 8, 10, 12`）、PCHIP / Akima 插值、可自定义频点，内置**全部 18 套官方预设**。 |
| 5 | **参数均衡器（PEQ）** | Peaking / Low-Shelf / High-Shelf 滤波器、前置衰减（Preamp）、实时曲线预览、EqualizerAPO 导入/导出，以及与 GraphicEQ 自动合并。 |
| 6 | **任意频响 / AutoEQ** | 交互式节点列表、文本编辑、本地导入/导出，内置**在线 AutoEQ 搜索与一键应用**。 |
| 7 | **ViPER-DDC 耳机校正** | 内置 **446 款耳机数据库**（`DDCData.json`）+ **3 个内置 `.vdc` 文件**（`Butterworth`、`FrontRearContrast`、`mh750`）+ 本地 `.vdc` 导入。 |
| 8 | **卷积器（Convolver IR）** | **6 个内置脉冲响应**（`Church.wav`、`CorredHRTF_*`、`SwapChannels.wav`）、波形预览、3 种优化模式、6 滑块可视化波形编辑，以及**分采样率 IR 映射**（`44.1–192 kHz`）。 |
| 9 | **Liveprog EEL2 脚本引擎** | **47 个内置 `.eel` 脚本**、代码编辑器、结构化脚本参数面板、实时 VM 变量滑块、stdout 日志与脚本冻结。 |
| 10 | **模拟电子管（Vacuum Tube）** | 过采样谐波电子管染色与前置驱动增益（`-3` ~ `+12 dB`）。 |
| 11 | **声场宽度（Stereo Wideness）** | 子带立体声宽度调节（`0–100`：收窄至加宽）。 |
| 12 | **交叉馈送（Crossfeed）** | 全部 **7 种模式**：BS2B 弱/强、Out of Head HRTF、Surround 1/2 HRTF、Joe0Bloggs Realistic Surround，以及自定义 BS2B 截止频率（`300–2000 Hz`）/ 馈送量（`1.0–15.0 dB`）。 |
| 13 | **虚拟房间混响（Reverb）** | Progenitor 2 混响，内置**全部 19 套官方 `sf_reverb_preset` 预设**与**全部 17 项声学参数**（含过采样 `osf 1–2`）。 |

---

## 系统架构

```mermaid
flowchart LR
    UI["JamesDSP.App.exe\n(.NET 10 WPF 控制台)"] -->|"原子写入"| CONF["audio.conf\n(51+ 键)"]
    UI -->|"共享内存"| IPC["ipc_state.bin\n(电平表 / Liveprog IPC)"]
    UI -->|"AssetStaging\n(SHA-256 暂存)"| STAGE["%ProgramData%\\JamesDSP\\\nuser_assets\\"]
    CONF --> APO["audiodg.exe (LOCAL SERVICE)\nJamesDSPAPO.dll"]
    IPC <--> APO
    STAGE --> APO
    APO --> CORE["libjamesdsp C 核心\n(256 帧固定块环形缓冲)"]
    CORE --> ENDPOINT["WASAPI 播放端点\n(EFX / MFX / SFX)"]
```

- **UI 与引擎隔离**：桌面程序以普通用户权限运行，通过 `%ProgramData%\JamesDSP\audio.conf` 和 `ipc_state.bin`（`4600` 字节 ABI 严格校验）与 Session 0 的 APO 通信。
- **安全的资源读取**：由于 `audiodg.exe` 以 `NT AUTHORITY\LOCAL SERVICE` 身份运行（无权访问用户私有目录或未授权的 `Program Files` 子目录），`AssetStaging` 会将所选 IR / DDC 文件原子复制至 `%ProgramData%\JamesDSP\user_assets\`，安装器也会为内置资源授予 `LOCAL SERVICE` 只读权限。
- **UI 桥接库**：`libjamesdsp_ui.dll` 通过 P/Invoke 为界面提供 EQ/IIR/压缩曲线计算、IR 校验与波形解码、EEL2 编译校验及离线 WAV 试听渲染。

---

## 安装与使用

### 方式一：安装包安装（推荐）
1. 从 [GitHub Releases](https://github.com/Ling-san/JamesDSP-Windows/releases/latest) 下载 **`JamesDSP_Windows_Setup_1.1.1_x64.exe`**。
2. 运行安装程序（需要管理员权限以注册 `JamesDSPAPO.dll`）。
3. 可勾选 **「安装后自动启用默认音频设备的 APO 音效（智能自动匹配并实时验证）」** 自动挂载并验证当前播放设备。
4. 也可在安装完成后打开 **JamesDSP for Windows → Windows APO 设备**，选中目标设备，保持 **`auto`** 模式并点击 **安装到选中设备（管理员）**。

### Windows 11 与蓝牙 A2DP 说明
- 蓝牙耳机（如 A2DP 立体声端点）在不同系统/驱动下挂载的 APO 槽位（`MFX` / `EFX` / `SFX`）可能不同。`--mode auto` 会用静音 WASAPI 流实测各候选模式，自动选取心跳递增（`apoLive: true`）的生效模式。
- 卸载设备挂载或卸载程序时，会自动还原原始备份的 `FxProperties` 注册表项。

---

## 从源码构建与测试

### 环境要求
- Windows 10/11 x64
- MinGW-w64（`gcc`、`g++`、`ar` 已加入 `PATH`）
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php)（仅 `build_installer.ps1` 需要）

### 构建命令
```powershell
# 编译原生 DLL、运行全部原生与 C# 测试，并输出便携版到 dist\
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# 完整构建 + 测试 + 自包含 win-x64 Inno Setup 安装包 + release\latest.json
powershell -NoProfile -ExecutionPolicy Bypass -File .\build_installer.ps1
```

### 自动化验证结果
所有测试均在隔离的临时 `JAMESDSP_DATA_DIR` 中运行（不会修改系统真实声卡注册表）：
- **原生 APO 测试（`native/tests/apo_test_harness.cpp`）**：**`105/105` 通过** — 覆盖 `EFX`/`MFX`/`SFX` 三角色、Discovery/RAW 模式、`APOInitSystemEffects3` 初始化、格式协商、1ch/6ch 多声道安全、50 次并发热重载压力测试、`OFF→ON` 回归（电子管 / Crossfeed Mode 0 & 99 / 低音增强）、中文路径、分采样率 IR 切换、Liveprog IPC 变量/冻结，覆盖 **44.1 kHz (MFX)** 与 **48 kHz (EFX)** 双采样率。
- **C# 跨层测试（`tests/JamesDSP.Core.Tests/Program.cs`）**：**`149/149` 通过**（`0 警告 / 0 错误`）— 覆盖配置与 IPC ABI（`4600` 字节）、预设自动匹配（`19` 混响 / `18` EQ / 已保存 `.conf`）、`FeedbackHelper`（用户路径脱敏与 URL 长度截断）、`UpdateManager`（默认 GitHub 源、SemVer、SHA-256）、`AssetStaging`、`ApoInstallPlanner`、`UiPreferencesManager`、双语字典一致性（**535/535** 键），以及在 **44.1 kHz 与 48 kHz** 下通过真实 WAV 渲染验证**全部 13 个 DSP 模块**、**47/47 `.eel` 脚本**、**6/6 IR `.wav`** 和 **3/3 `.vdc` + 导出 `DDCData.json`**。

---

## 目录结构

| 路径 | 说明 |
|------|------|
| `native/common/` | Win32 APO COM 接口定义、`IpcSharedState`、`DspConfig`、`DspEngineWrapper` |
| `native/apo/` | 64 位 `JamesDSPAPO.dll` COM 服务端（`EFX` / `MFX` / `SFX`） |
| `native/ui_bridge/` | `libjamesdsp_ui.dll` P/Invoke 桥接库（曲线、IR 波形、EEL2 校验、WAV 渲染） |
| `native/tests/` | `apo_test_harness.cpp` 原生 COM 与 DSP 自动化测试 |
| `src/JamesDSP.Core/` | C# 核心库（配置、IPC、AutoEQ、PEQ、DDC 库、`AssetStaging`、`FeedbackHelper`、`UpdateManager`、设备配置） |
| `src/JamesDSP.Configurator/` | 提权命令行工具（DLL 注册、设备挂载 `--mode auto`、诊断、备份还原） |
| `src/JamesDSP.App/` | Material You 桌面自适应 .NET 10 WPF 应用（含 `Localization/` 中英双语资源） |
| `tests/JamesDSP.Core.Tests/` | C# 单元测试、ABI 校验、双语键校验及 44.1/48 kHz 跨层 WAV 音频测试 |
| `assets/` | 内置 `DDCData.json`（446 款）、6 个 IR WAV、3 个 `.vdc`、47 个 `.eel` 脚本、`default.conf` |
| `third_party/libjamesdsp/` | 上游 `libjamesdsp` C 核心源码与 GPL-3.0 许可证 |
| `installer/` | Inno Setup 6 安装脚本（`JamesDSP.iss`）、语言文件与应用图标 |
| `build.ps1` / `build_installer.ps1` | 一键编译、测试、便携包打包、安装包生成与 `latest.json` 清单生成脚本 |
| `.github/ISSUE_TEMPLATE/` | 中英双语 GitHub Issue 表单模板（`bug_report.yml`、`feature_request.yml`、`config.yml`） |
| `CHANGELOG.md` | 各版本完整更新日志与修复记录 |

---

## 常见问题排查

- **APO 状态停留在“就绪”而不是“实时处理中”**：请确认在「Windows APO 设备」中使用 **`auto`** 模式安装到选中设备，然后播放音频或点击 **运行诊断**。可查看 `%ProgramData%\JamesDSP\apo_trace.log` 中的 `LockForProcess` / `APOProcess` 日志。
- **未签名 APO 加载**：安装/注册阶段会自动设置 `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Audio\DisableProtectedAudioDG = 1`。
- **卷积器 / ViPER-DDC 文件未生效**：请通过界面选择文件，使 `AssetStaging` 将其暂存至 `%ProgramData%\JamesDSP\user_assets\`，确保 `audiodg.exe`（`LOCAL SERVICE`）有权限读取。

---

## 致谢与上游项目

本项目基于以下开源音频项目构建：
- [james34602/JamesDSPManager](https://github.com/james34602/JamesDSPManager) — JamesDSP 原始引擎与 DSP 算法。
- [Audio4Linux/JDSP4Linux](https://github.com/Audio4Linux/JDSP4Linux) — 上游 `libjamesdsp` C 核心、内置 IR、DDC 数据库与 Liveprog 脚本。
- [ThePBone/RootlessJamesDSP](https://github.com/ThePBone/RootlessJamesDSP) — UI/UX 风格、Material You 配色、参数均衡器、预设与 Liveprog 属性规范参考。
- [jaakkopasanen/AutoEq](https://github.com/jaakkopasanen/AutoEq) — 耳机频响测量与均衡生态。

---

## 开源许可证

本项目基于 **GNU General Public License v3.0** 协议开源，详见 [LICENSE](LICENSE)。
