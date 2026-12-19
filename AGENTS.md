# AGENTS.md

本文件面向在本仓库工作的编码代理与新贡献者。开始修改前请先阅读本文件与 `README.md`。

## 项目概览

- 产品名：**ListeningIsNotLinger（LINL）**
- 用途：课堂英语听力播放、定时播放、文件夹接续、重复播放和课后动作
- 技术栈：.NET 10 / Avalonia 11 / CommunityToolkit.Mvvm / LibVLCSharp / LibVLC 3
- 支持平台：Windows 10/11 x64、Windows 11 ARM64
- 许可证：MIT

## 目录结构

```text
src/LINL/
  App.axaml(.cs)            应用启动、OOBE 与主窗口生命周期
  Program.cs                Avalonia 入口
  Views/                    MainWindow、OnboardingWindow
  ViewModels/               播放、定时、进度持久化、设置
  Services/                 LibVLC 封装、文件扫描、设置存储
  Models/                   AppSettings、TrackItem、枚举
  Styles/                   深色平滑风主题
tests/LINL.Tests/           自然排序、异体序号、排除规则等单元测试
.github/workflows/ci.yml    双架构构建、测试、打包、可选草稿 Release
```

## 构建、测试与发布

```powershell
dotnet restore
dotnet build LINL.slnx -c Release
dotnet test tests/LINL.Tests/LINL.Tests.csproj -c Release
```

本地发布（light / full）：

```powershell
dotnet publish src/LINL/LINL.csproj -c Release -r win-x64 --self-contained false -o publish\win-x64-light
dotnet publish src/LINL/LINL.csproj -c Release -r win-x64 --self-contained true -o publish\win-x64-full
dotnet publish src/LINL/LINL.csproj -c Release -r win-arm64 --self-contained false -o publish\win-arm64-light
dotnet publish src/LINL/LINL.csproj -c Release -r win-arm64 --self-contained true -o publish\win-arm64-full
```

- light：框架依赖版，需要对应架构的 .NET 10 Desktop Runtime。
- full：自包含版，内置 .NET 10 运行时，无需另装运行时。
- 不要使用单文件发布；LibVLC 需要同目录的 `libvlc/<rid>` native 文件。
- 安装包脚本在 `packaging/innosetup/LINL.iss`，由 ISCC 通过 `/D` 传入版本、light/full、源目录、架构等定义；Inno Setup 6.3+ 才支持 ARM64 指令。
- 仓库中的 `publish/`、`publish-*/`、`dist/`、`bin/`、`obj/` 不提交。

## 重要行为

### 配置存储

- 标准：`%APPDATA%\ListeningIsNotLinger\settings.json`
- 便携：`<LINL.exe 目录>\settings.json`，由同目录 `portable.mode` 标记启用
- `SettingsStore` 负责路径解析、写入与便携模式检测；变更后要同步更新 OOBE 和 README。
- 首次运行或 `OnboardingCompleted == false` 时显示 OOBE；OOBE 完成/跳过时写回设置。
- 便携目录不可写时必须回退/禁用便携选项并给出提示。

### 播放进度

- 断点信息保存在 `AppSettings.PlaybackTrackPath / PlaybackPositionSeconds / PlaybackDurationSeconds / PlaybackRepeatIndex`。
- 保存时机：约每 5 秒、暂停、关闭；恢复后保持暂停，点击播放时从保存位置继续。
- 修改播放/恢复逻辑时，务必验证退出重启后的恢复行为。
- 不要把测试音频、真实配置或用户路径提交到仓库。

### 日程与自动化

- 日程支持单次、每周、每月、每年；每周/每月/每年可配置多个日期。
- 应用内定时依赖进程常驻；Windows 任务计划通过 `LINL.exe --scheduled-run` 在程序关闭时启动。
- 任务计划由 `Services/WindowsTaskScheduler.cs` 生成 XML，并使用 `schtasks.exe` 注册/删除；任务名固定为 `ListeningIsNotLinger Scheduled Playback`。
- `schtasks /Create /XML` 的 XML 必须落盘为 UTF-16 LE + BOM，并声明 `encoding="UTF-16"`；不要改回 `XDocument.Save` 默认生成的 UTF-8，否则中文等 ANSI 代码页系统会报“任务 XML 格式不正确 / 无法切换编码”。`TryWriteTaskXmlFile` 负责写文件，测试会检查 `FF FE` 文件头。
- 触发器子元素按真实 Windows 导出顺序为 `StartBoundary` → `Enabled` → `ScheduleBy...`。微软文档里的 XSD 写成 `Enabled` 在前、且 `Task version` 固定 1.3，但该 XSD 与 `schtasks` 实际行为不一致；以 Windows 任务文件（`C:\Windows\System32\Tasks`）和官方示例为准。`TaskSchedulerXmlTests` 锁定顺序与编码。
- 递归扫描必须按完整路径自然排序，保证同一子文件夹（同一课本）的文件连续；不要改回按文件名优先排序。
- `schtasks /Create` 与 `/Delete` 需要管理员权限。`WindowsTaskScheduler.Register/Remove` 在非管理员进程中失败时会通过 `runas` 启动自身（`--register-task` / `--remove-task` 内部参数）完成操作，并读取临时结果文件回传状态；不要移除这条 UAC 回退路径。
- 单文件日程模式：每次触发只播一个文件，播完停止；游标保存在 `AutomationCursorFolder / AutomationCursorIndex`，下一次触发播放下一个。
- 单文件任务模式启动的进程播完后会自动退出；应用内定时触发则保持主窗口打开。
- 每个文件结束动作与全部结束后动作是两套独立配置，修改时注意不要混淆。
- `Program.cs` 使用单实例互斥；仅 `--register-task` / `--remove-task` 这两个 UAC 助手入口在互斥检查之前执行。新增启动入口时不要绕过互斥。

### 排序

- 自然排序在 `Services/NaturalStringComparer.cs`。
- 支持阿拉伯数字、中文小写/大写数字、天干序号，并与 `RecognizeVariantOrdinals` 开关联动。
- 排序规则变更必须补单元测试。

### 高风险动作

- “关机/重启”会调用系统 `shutdown.exe`。测试时不要实际触发；只验证界面与命令构造逻辑。
- 每个文件结束动作也可配置关机/重启；测试时不要选择这些选项。
- 不要在自动测试中真正启动 Explorer、cmd 命令或系统关机。

## 代码约定

- C# 使用文件级 namespace、可空引用类型、集合表达式；遵循现有代码风格。
- UI 必须遵循 `docs/DESIGN.md`：Fluent 2 深色、单一强调色、紧凑排版，不添加渐变光晕、大圆角卡片、装饰性编号或营销式文案。
- 设置区是可收起侧栏；播放开始时自动收起，顶部“设置”按钮可重新展开。
- UI 使用 Avalonia XAML + 编译绑定，保持现有视觉语言。
- 新增用户可见文本使用中文；代码标识符、提交信息使用英文。
- 核心逻辑优先放到可测试的 `Services`，不要把所有逻辑塞进窗口 code-behind。
- 修改设置字段时，同时处理：加载、保存、OOBE/向导、README/CHANGELOG。

## CI 与发布

`.github/workflows/ci.yml` 在 `windows-latest` 上运行：

- `build-test`：恢复、Release 构建、单元测试
- `package`：矩阵构建 `win-x64` 与 `win-arm64`，每个架构分别发布 light（`--self-contained false`）与 full（`--self-contained true`）；校验 PE Machine 与 full 运行时文件、裁剪其他架构 LibVLC、生成 2 个便携 zip 和 2 个 Inno Setup 安装包
- `draft-release`：仅手动 dispatch 且 `create_draft_release=true` 时运行，下载全部包并执行 `gh release create --draft`

包命名：

- 便携包：`LINL-<version>-<rid>-light.zip`、`LINL-<version>-<rid>-full.zip`
- 安装包：`LINL-Setup-<version>-<rid>-light.exe`、`LINL-Setup-<version>-<rid>-full.exe`

手动创建草稿 Release：

1. GitHub → Actions → CI → Run workflow
2. 勾选 `Create a draft GitHub release...`
3. 完成后在 Releases 中检查草稿、名称和 8 个资产（2 架构 × light/full × zip/安装包）

- 草稿标签格式：`v<version>-ci.<run_number>.<run_attempt>`
- 不要从 CI 自动发布正式 Release；正式发布保留人工操作。
- 修改版本号时，同步更新 `LINL.csproj`、主界面副标题、README 和 CHANGELOG。
- CI 通过 `choco upgrade innosetup --no-progress -y` 安装或升级 Inno Setup，再用 `packaging/innosetup/LINL.iss` 编译安装包；x64 使用 `x64compatible`，ARM64 使用 `arm64` 架构指令。

## 提交前检查清单

- [ ] `dotnet build LINL.slnx -c Release` 无警告/错误
- [ ] `dotnet test LINL.slnx` 通过
- [ ] x64 与 ARM64 都能发布 light 与 full
- [ ] Inno Setup 脚本可编译 light/full 安装包
- [ ] 更新 `CHANGELOG.md`（有用户可见变更时）
- [ ] 更新 README/AGENTS（涉及行为、构建或发布流程时）
- [ ] 清理本地测试配置与 `portable.mode`
- [ ] 使用 `love-code-yeyixiao` 提交身份
- [ ] 推送到 `main` 后确认 CI 成功

## 当前已知边界

- 应用内定时依赖程序常驻；Windows 任务计划需要当前用户交互式登录，注册/移除需要管理员授权。
- 每个日程模式只使用一个每日时间点；支持多星期/多日期，暂不支持同一天多个时间。
- 播完提示按文件数量而非总时长。
- 接续文件夹为一次性单跳。
- 指定列表目前是文件夹内自定义顺序。
- 基于男女声/音高的智能三遍分段仍未实现；当前是每个文件连续播放 3 遍。
