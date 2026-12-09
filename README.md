# ListeningIsNotLinger（LINL）

[![CI](https://github.com/love-code-yeyixiao/ListeningIsNotLinger/actions/workflows/ci.yml/badge.svg)](https://github.com/love-code-yeyixiao/ListeningIsNotLinger/actions/workflows/ci.yml)

面向课堂英语听力播放的桌面程序：把听力文件夹、播放顺序、定时启动和课后续接串成一次可重复的听力流程。

> Listening is not lingering. 听而不留，专注当下。

当前版本：**v0.1.1 MVP**（.NET 10 + Avalonia 11 + LibVLC）

## 已实现功能

- **目标文件夹**：选择听力文件夹并自动扫描音频；支持包含子文件夹。
- **按文件名序号播放**：自然排序，`1, 2, 10` 不会排成 `1, 10, 2`。
- **中文/异体序号**：识别 `一/二/…/十/百/千`、`壹/贰/…/拾`、天干 `甲/乙/…/癸`，可与阿拉伯数字混排；可在播放设置中关闭。
- **排除文件名特征**：按子串排除，支持 `*` / `?` 通配符。例如：
  - `答案`
  - `原文;听力原文`
  - `*.txt`
- **自定义列表顺序**：在播放列表中上移/下移文件，程序自动记录并切换到“自定义顺序”。这就是当前版本中“按指定列表播放”的实现方式。
- **每篇播放 1 / 2 / 3 遍**：可一键启用典型的“听力播放三遍”。
- **定时自动播放**：选择日期与 `HH:mm` 时间，启用定时后到点自动从第一个音频开始。程序需要保持运行。
- **播完前提示**：当前文件夹剩余音频数达到阈值（默认 2 个）时，显示醒目的收尾提示，并提示接续文件夹和完成动作。
- **接续文件夹**：提前指定下一个文件夹；当前文件夹播完后自动接续，并清空一次性接续设置。
- **播放完成后自动执行任务**：
  - 不执行
  - 打开文件夹
  - 运行命令（`cmd /c`）
  - 关机 / 重启（60 秒倒计时，可在窗口内取消）
- **课堂播放控制**：播放/暂停、上一首/下一首、停止、拖动进度、音量、静音、0.5×–2.0× 速度、全屏。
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
- [.NET 10 SDK](https://dotnet.microsoft.com/)（运行已编译版本需要 .NET 10 Desktop Runtime）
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

发布（依赖框架、Windows x64）：

```powershell
dotnet publish src\LINL\LINL.csproj -c Release -r win-x64 --self-contained false -o publish
```

> 不要使用单文件发布：LibVLC 需要同目录下的 native 文件夹。

## 持续集成

`main` 推送和 Pull Request 会通过 GitHub Actions 自动执行：

- 还原依赖、Release 构建
- 运行全部单元测试
- 发布 Windows x64 构建（依赖 .NET 10 Desktop Runtime）
- 非 PR 推送会上传 `LINL-win-x64-<run>` 构建产物

构建产物下载：进入仓库的 **Actions** → 选择对应运行 → 页面底部 **Artifacts**。

## 典型课堂流程

1. 点击“选择文件夹…”，选中本次听力音频目录。
2. 如需三遍播放，把“每篇播放”改为 **3 遍**。
3. 在“排除文件名特征”中填写 `答案;原文` 等，点击“应用筛选并重扫”。
4. 若有指定顺序，在播放列表中选中音频，用 `↑` / `↓` 调整。
5. 如需自动开始，设置日期与时间并勾选“启用定时启动”。
6. 如需课间衔接，设置“接续文件夹”，保持“当前文件夹播完自动接续”勾选。
7. 播放结束后可选择打开文件夹、运行命令或关机/重启。
8. 点击主播放按钮，或等待定时启动。

## 当前 MVP 的边界

- **定时依赖程序常驻**：当前版本尚未注册 Windows 任务计划；关闭 LINL 后定时不会触发。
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

## 设置位置

```text
%APPDATA%\ListeningIsNotLinger\settings.json
```

程序关闭时会自动保存。若设置文件损坏，程序会回退到默认配置。

未处理异常会写入：

```text
%APPDATA%\ListeningIsNotLinger\error.log
```

## 说明

- 播放引擎使用 LibVLCSharp + LibVLC，支持 MP3、WAV、FLAC、M4A、AAC、OGG、WMA 等常见格式。
- 关机/重启属于高风险动作，请确认完成动作设置；执行后 60 秒内可通过窗口按钮取消。
- 本项目采用 [MIT 许可证](LICENSE)。
