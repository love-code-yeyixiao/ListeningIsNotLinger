# ListeningIsNotLinger（LINL）

[![CI](https://github.com/love-code-yeyixiao/ListeningIsNotLinger/actions/workflows/ci.yml/badge.svg)](https://github.com/love-code-yeyixiao/ListeningIsNotLinger/actions/workflows/ci.yml)

面向课堂英语听力播放的桌面程序：把听力文件夹、播放顺序、定时启动和课后续接串成一次可重复的听力流程。

> Listening is not lingering. 听而不留，专注当下。

当前版本：**v0.6.4 MVP**（.NET 10 + Avalonia 11 + LibVLC）

## 已实现功能

- **目标文件夹**：选择听力文件夹并自动扫描音频；支持包含子文件夹。递归扫描时按子文件夹分组排序，不同课本不会串播。
- **Windows x64 / ARM64**：同时提供 x64 与 Windows 11 ARM64 构建，CI 会自动校验可执行文件架构。
- **首次启动向导（OOBE）**：3 步完成欢迎、配置文件位置和默认听力设置，之后可随时从“设置向导…”重新打开。
- **标准 / 便携双模式**：标准模式把配置放在用户目录；便携模式把 `settings.json` 放在 `LINL.exe` 同目录，适合 U 盘和免安装环境。
- **按文件名序号播放**：自然排序，`1, 2, 10` 不会排成 `1, 10, 2`。
- **中文/异体序号**：识别 `一/二/…/十/百/千`、`壹/贰/…/拾`、天干 `甲/乙/…/癸`，可与阿拉伯数字混排；可在播放设置中关闭。
- **排除文件名特征**：按子串排除，支持 `*` / `?` 通配符。例如：
  - `答案`
  - `原文;听力原文`
  - `*.txt`
- **自定义列表顺序**：在播放列表中上移/下移文件，程序自动记录并切换到“自定义顺序”。这就是当前版本中“按指定列表播放”的实现方式。
- **每篇播放 1 / 2 / 3 遍**：可一键启用典型的“听力播放三遍”。
- **断点续播**：自动保存当前音频、播放位置和这一篇播到第几遍；退出后重新打开会恢复为暂停状态，点击播放即可从上次位置继续。保存时机约为每 5 秒、暂停时和关闭程序时。
- **定时自动播放**：单次、每周、每月或每年；支持多星期、多日期。应用内定时需要程序保持运行。
- **Windows 任务计划**：可将当前日程注册到任务计划程序，程序未运行时也能启动；注册/移除会通过 UAC 请求管理员授权。
- **单文件日程**：每次日程只播放一个文件，播完后停止；下一次日程继续下一个文件。
- **每个文件结束后执行任务**：打开文件夹、运行命令、关机或重启。
- **播完前提示**：当前文件夹剩余音频数达到阈值（默认 2 个）时，显示收尾提示和接续信息。
- **接续文件夹**：提前指定下一个文件夹；当前文件夹播完后自动接续，并清空一次性接续设置。
- **播放完成后自动执行任务**：
  - 不执行
  - 打开文件夹
  - 运行命令（`cmd /c`）
  - 关机 / 重启（60 秒倒计时，可在窗口内取消）
- **课堂播放控制**：播放/暂停、上一首/下一首、停止、拖动进度、音量、静音、0.5×–2.0× 速度、全屏。
- **Fluent 2 深色界面**：克制的单一绿色强调色、中性灰阶、紧凑排版；播放开始时自动收起设置侧栏，仅保留播放与列表。
- **状态持久化**：自动保存文件夹、顺序、播放遍数、音量、定时、完成动作等设置。
- **异常音频跳过**：无法解码的文件会提示并自动跳到下一篇。

## 快捷键

| 按键 | 功能 |
| --- | --- |
| `空格` | 播放 / 暂停 |
| `←` / `→` | 后退 / 前进 5 秒 |
| `PgUp` / `PgDn` | 上一首 / 下一首 |
| `↑` / `↓` | 音量 +5 / -5 |
| `M` | 静音开关 |
| `F11` | 进入 / 退出全屏 |
| `Esc` | 退出全屏 |

## 运行要求

- Windows 10 / 11 x64
- Windows 11 ARM64
- [.NET 10 SDK](https://dotnet.microsoft.com/)（light 包运行需要对应架构的 .NET 10 Desktop Runtime；full 包已内置 .NET 10 运行时）
- 首次构建需要访问 NuGet；播放依靠 NuGet 中的 LibVLC 3 native 运行库（输出目录较大，属正常现象）

## 构建与运行

```powershell
cd D:\Source\ListeningIsNotLinger
dotnet restore
dotnet build LINL.slnx -c Debug
dotnet run --project src\LINL\LINL.csproj
```

也可以直接运行：

```powershell
src\LINL\bin\Debug\net10.0\LINL.exe
```

测试：

```powershell
dotnet test LINL.slnx
```

发布便携包（按架构和 light/full 选择）：

```powershell
# Windows x64 light：依赖框架，需要 .NET 10 Desktop Runtime
dotnet publish src\LINL\LINL.csproj -c Release -r win-x64 --self-contained false -o publish\win-x64-light

# Windows x64 full：内置 .NET 10 运行时
dotnet publish src\LINL\LINL.csproj -c Release -r win-x64 --self-contained true -o publish\win-x64-full

# Windows ARM64 light / full
dotnet publish src\LINL\LINL.csproj -c Release -r win-arm64 --self-contained false -o publish\win-arm64-light
dotnet publish src\LINL\LINL.csproj -c Release -r win-arm64 --self-contained true -o publish\win-arm64-full
```

安装包由 Inno Setup 编译，脚本位于 `packaging\innosetup\LINL.iss`；GitHub Actions 会自动安装 Inno Setup 并生成 light/full 两套安装包。

> 不要使用单文件发布：LibVLC 需要同目录下的 native 文件夹。

## 持续集成

`main` 推送和 Pull Request 会通过 GitHub Actions 自动执行：

- 还原依赖、Release 构建、全部单元测试
- 矩阵构建 **Windows x64** 与 **Windows ARM64**，每个架构产出 light/full 两种便携包和 Inno Setup 安装包：
  - `LINL-<version>-<rid>-light.zip`：light 便携版，框架依赖，需要对应的 .NET 10 Desktop Runtime
  - `LINL-<version>-<rid>-full.zip`：full 便携版，内置 .NET 10 运行时
  - `LINL-Setup-<version>-<rid>-light.exe`：light 安装包（Inno Setup）
  - `LINL-Setup-<version>-<rid>-full.exe`：full 安装包（Inno Setup，内置 .NET 10 运行时）
- 校验 `LINL.exe` 的 PE 架构，确认 full 包含 .NET 运行时、light 不包含，并裁剪非目标架构的 LibVLC 文件
- 非 PR 推送上传 `LINL-win-x64-<run>`、`LINL-win-arm64-<run>` 两个产物集合，每个包含该架构的 2 个 zip 和 2 个安装包

构建产物下载：仓库 **Actions** → 对应运行 → 页面底部 **Artifacts**。

手动创建草稿 Release：

1. 打开 **Actions → CI → Run workflow**
2. 勾选 **Create a draft GitHub release with Windows x64/ARM64 light/full portable and setup packages**
3. 运行完成后到 **Releases** 检查草稿；4 个便携 zip 和 4 个安装包会自动作为资产上传

草稿标签格式为 `v<version>-ci.<run_number>.<run_attempt>`，不会自动发布正式版本。

## 变更记录

见 [CHANGELOG.md](CHANGELOG.md)。开发与代理协作约定见 [AGENTS.md](AGENTS.md)，界面设计规范见 [docs/DESIGN.md](docs/DESIGN.md)。

## 典型课堂流程

1. 点击“选择文件夹…”，选中本次听力音频目录。
2. 如需三遍播放，把“每篇播放”改为 **3 遍**。
3. 在“排除文件名特征”中填写 `答案;原文` 等，点击“应用筛选并重扫”。
4. 若有指定顺序，在播放列表中选中音频，用 `↑` / `↓` 调整。
5. 如需自动开始，设置重复方式、日期/星期/时间并勾选“启用定时启动”。
6. 如需程序关闭后仍能按日程启动，点击“应用任务”注册 Windows 任务计划；如当前不是管理员，会弹出 UAC 授权提示。
7. 如需每次日程只播一个文件，勾选“每次日程只播放一个文件”；下一次触发会继续下一个文件。
8. 如需课间衔接，设置“接续文件夹”，保持“当前文件夹播完自动接续”勾选。
9. 播放结束后可选择打开文件夹、运行命令或关机/重启；也可以设置每个文件结束后的动作。
10. 点击主播放按钮，或等待定时启动。

## 当前 MVP 的边界

- **定时依赖程序常驻**：应用内定时需要 LINL 保持运行；Windows 任务计划可在程序关闭时启动，但需要当前用户交互式登录，且注册/移除任务需要管理员授权。
- **日程时间粒度**：每个日程模式使用一个每日时间点；支持多星期、多每月日期、多每年日期，暂不支持同一天多个时间。
- **播完提示按文件数量计算**：默认在剩余 2 个文件时提示，不依赖音频总时长；因此文件数量很少时会较早提示。
- **接续为一次性单跳**：A → B 播完后不会自动继续到 C；如需长队列，可在后续版本加入多级队列。
- **“指定列表”是文件夹内自定义顺序**：暂不支持把多个文件夹中的任意文件拼成一个临时清单。
- **智能三遍尚未加入**：基于音高主频、静音切分和男女交替声的自动分段仍在下一阶段计划中；当前版本先通过“每个文件播放 3 遍”满足常见的一文件一题场景。

## 下一阶段计划

- 多文件夹队列与任意文件清单；可保存/命名多套“听力方案”。
- 按时长（而非文件数）计算剩余时间并提前提示。
- 智能三遍模式：
  1. 用 NAudio 解码为单声道 PCM；
  2. 通过静音检测得到候选分段；
  3. 用自相关/FFT 估计基频 F0，区分男声/女声并检测交替模式；
  4. 生成可人工校正的分段列表，再按段连续播放 3 遍；
  5. 全部离线处理，不上传音频。
- 更细的定时（秒级）、每日重复、随系统启动。
- 导出课堂播放记录。

## 项目结构

```text
src/LINL/
  Views/            Avalonia 窗口
  ViewModels/       播放流程、定时、提醒、完成动作
  Services/         LibVLC 播放封装、文件夹扫描、设置存储
  Models/           设置、播放项、枚举
  Styles/           深色课堂主题
tests/LINL.Tests/   自然排序、中文/异体序号、排除规则、自定义顺序测试
```

## 首次设置与配置位置

第一次启动会显示 3 步设置向导：欢迎 → 配置文件位置 → 默认文件夹 / 播放遍数。之后可以在主界面“播放设置”底部点击“设置向导…”重新打开，完成选择后程序会自动重启。

### 标准模式（默认）

```text
%APPDATA%\ListeningIsNotLinger\settings.json
```

配置跟随当前 Windows 用户，程序升级或移动后仍然保留。

### 便携模式

在程序目录创建标记文件：

```text
portable.mode
```

配置文件改为：

```text
<LINL.exe 所在目录>\settings.json
```

适合 U 盘、机房或免安装目录。程序目录必须可写；不建议放在 `Program Files` 等受保护目录。复制整个程序目录即可带走设置和播放进度。

主界面“播放设置”底部的“设置向导…”可以重新选择模式或修改默认设置；完成后程序会自动重启以加载新的配置位置。

### 保存与日志

程序关闭时会自动保存。若设置文件损坏，程序会回退到默认配置。

断点续播信息也保存在设置文件中，包括上次音频路径、播放位置、时长和播放遍数。恢复后不会自动出声，需要点击播放或继续。

未处理异常会写入当前配置模式的目录：

```text
%APPDATA%\ListeningIsNotLinger\error.log
<LINL.exe 所在目录>\error.log
```

## 说明

- 播放引擎使用 LibVLCSharp + LibVLC，支持 MP3、WAV、FLAC、M4A、AAC、OGG、WMA 等常见格式。
- 关机/重启属于高风险动作，请确认完成动作设置；执行后 60 秒内可通过窗口按钮取消。
- 本项目采用 [MIT 许可证](LICENSE)。
