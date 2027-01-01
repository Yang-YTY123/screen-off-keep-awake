[English](README.en.md) | **简体中文**

# Lidless · 内屏熄屏工具

**把笔记本内屏真正关掉（连背光合上），机器继续全速跑；按任意键一次点亮，永不锁屏。**

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Release](https://img.shields.io/github/v/release/Yang-YTY123/screen-off-keep-awake?label=release)](https://github.com/Yang-YTY123/screen-off-keep-awake/releases)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/platform-Windows%2011%20%C2%B7%20macOS%20%C2%B7%20Linux-lightgrey)](#平台现状)
[![CI](https://github.com/Yang-YTY123/screen-off-keep-awake/actions/workflows/ci.yml/badge.svg)](https://github.com/Yang-YTY123/screen-off-keep-awake/actions/workflows/ci.yml)

![Lidless 主界面](docs/screenshots/main-zh.png)

---

## 这是什么

Lidless 是一个只干一件事的小工具：**让笔记本在屏幕真正黑掉的情况下，通宵把任务跑完**——不睡眠、不冻结、不假死、唤醒时不会掉进锁屏循环。

它不是屏幕保护程序，不是"亮度调到 0%"，不是盖一层黑窗口。它让 Windows 切断内屏面板的供电——背光跟着灭，因为面板本身断电了——同时用一个系统保活请求把机器按住，不许它睡。

## 解决什么问题

想让笔记本晚上挂着跑任务的人，基本都会撞上同一堵墙：

- 合上盖子 → 机器睡眠，任务全停；
- 电源计划改成"从不关闭显示器" → 整夜亮着，费电、晃眼、烧屏；
- 用"关屏"小工具 → 在支持现代待机（S0）的机器上，多半会把整机推进连接待机，键盘鼠标没反应，任务跟着冻住；有些还会在唤醒时蓝屏；
- 亮度拉到 0% → 背光还在，只是"暗着的亮"。

Lidless 做的是在这台机器上**实测活下来**的那条路（见[为什么不用最直觉的做法](#为什么不用最直觉的做法)），并且绝不假装成功：面板没灭就如实报错，不会给你一个假的"已熄屏"。

## 核心特性

| | |
|---|---|
| **内屏真断电** | 面板进入 D3、背光真正熄灭，不是调暗、不是纯黑画面。以 `GUID_CONSOLE_DISPLAY_STATE` 电源通知作为"已熄灭"的判据。 |
| **系统全程全速** | 会话期间同时持有 `ES_SYSTEM_REQUIRED` 与 `PowerRequestSystemRequired`，不睡眠、不进现代待机、不冻结。 |
| **一次点亮** | 任意键鼠结束会话，内屏一次亮起。没有"亮 1 秒又黑"、没有来回拉锯、不需要按十次。 |
| **不锁屏** | 全程不调用 `LockWorkStation`；会话期间临时把 Windows 的「离开后要求重新登录」延迟（`HKCU\Control Panel\Desktop\DelayLockInterval`）设为永不，阻止 Modern Standby 在空闲灭屏时锁屏，会话结束立即恢复原值。 |
| **不需要管理员权限** | 普通用户运行，无服务、无驱动；只临时调整当前电源计划的「关闭屏幕」超时与上述 `DelayLockInterval`，会话结束全部恢复原值。 |
| **失败也诚实** | 有程序占着显示器（手机投屏、视频播放器、演示模式、远程桌面）时，14 秒后如实报"熄屏失败"，提示疑似占用的进程，并把电源计划恢复原样。 |
| **崩溃也不留烂摊子** | 改动系统"关闭屏幕"超时前先备份到本地文件，结束后恢复；若程序被强杀，下次启动自动把备份恢复回去。 |
| **会话记录与统计** | 每次会话的起点、熄屏达成、唤醒原因、定时关机设定/取消/执行、意外中断、退出，全部带时间戳，界面可查、日志可翻。 |
| **防误触模式** | 可选。开启后只有快捷键（默认 `Ctrl+F9+F10`）能结束会话；误触只点亮 10 秒黑色提示屏，之后自动重新熄灭；每次新的误触都会重新显示提示界面。 |
| **定时关机** | 可选的"X 小时后关机"，只对本次会话有效；期间任意唤醒都会取消计划并弹窗告知。 |
| **中英双语** | 首次跟随系统显示语言，界面内一键切换（立即生效、全量生效），选择会记住。 |
| **单实例** | 会话进行中再次启动，只会弹出状态窗口（"会话进行中，已稳定运行 X 小时 X 分"），不会出现第二个引擎。 |

**如果它正好解决了你的问题，点个 ⭐ 能让更多人搜到它。**

## 与同类方案的差异

| 方案 | 背光真灭 | 熄屏期间任务全速 | 唤醒一次成功 | 结论 |
|---|---|---|---|---|
| 手动把"关闭屏幕"改成 1 分钟 | 是 | 是 | 是 | 能用，但每次都要进控制面板改回来；忘了改回来，工作时屏幕突然黑掉。 |
| `nircmd monitor off` / 广播 `SC_MONITORPOWER` | 短暂是 | **否** | **否** | 本机实测整机冻结 79 秒～468 秒，其中一次以 `0x00000116`（VIDEO_TDR_FAILURE）蓝屏收场。 |
| PowerToys Awake / Caffeine 类保活工具 | 否（屏幕常亮） | 是 | — | 正好没解决"屏幕太亮"这件事。 |
| 亮度 0% / 全屏纯黑窗口 | **否**（背光仍亮） | 是 | 是 | 暗房间里看着像关了，面板还在供电。 |
| 锁屏 + 关显示器 | 是 | 视实现 | **否** | 唤醒要过锁屏；本机上正是"亮→锁→黑→蜂鸣→再来一次"的循环来源。 |
| **Lidless** | **是** | **是** | **是** | 实测活下来的那条路线。 |

## 为什么不用最直觉的做法

最直觉的实现就是调一次 `SC_MONITORPOWER`（`nircmd monitor off` 和几乎所有同类工具都是这么做的），而它正是这台机器上翻车的那条路。下面是这个项目的技术核心，完整实验记录在 [`docs/self-test-report.md`](docs/self-test-report.md) 与 [`docs/engine-decision.md`](docs/engine-decision.md)。

### 直觉路线在这台机器上的实测结果

靶机：一台 RTX 5070 Ti Laptop 独显直连的游戏本，Windows 11 26200，**Connected Standby（S0 现代待机）= 开启**，RTX 5070 Ti Laptop 直接驱动内屏 2560×1600。

| 实验 | 结果 |
|---|---|
| 广播 `WM_SYSCOMMAND / SC_MONITORPOWER`（原工具与最初的测试脚本做法） | 调用被卡住 **79 秒 / 171 秒 / 468 秒**，期间整机无响应；事件日志里成对的 `Kernel-Power 506/507`，原因文本明写 **"SC_MONITORPOWER"**——每个顶层窗口都处理一次广播，每处理一次就触发一次现代待机进入尝试。 |
| 只对自己窗口定向发 `SC_MONITORPOWER` | 面板 0.44 秒左右变黑，紧接着整机冻结 **305 秒**；另一次冻结 **81 分钟**（用户按键才结束）。`Kernel-Power 506` 原因仍是 `SC_MONITORPOWER`，期间用户态计时器、线程、网络全停。 |
| 再发一次 `SC_MONITORPOWER(-1)` 把屏幕唤醒 | **蓝屏 `0x00000116`（VIDEO_TDR_FAILURE）**，minidump `120626-14312-01.dmp`，WER `6f639f9b-…`，`param3 = 0xC000009A`；`TdrDelay = 10 秒`。显示驱动的 D3→D0 切换在这条路径上直接失败。 |
| DDC/CI `VCP 0xD6`（DPMS） | `GetVCPFeatureAndVCPFeatureReply` 全部失败，错误码 `0xC0262582`（`ERROR_GRAPHICS_I2C_ERROR_TRANSMITTING_DATA`）——内屏 eDP 不响应 DDC/CI。 |
| 传统 `\\.\LCD` + `IOCTL_VIDEO_SET_OUTPUT_DEVICE_POWER_STATE` | `ERROR_NOT_SUPPORTED`（50）。WDDM 下没有传统 DPMS 后门。 |
| `SetDisplayConfig` 传零路径 | `ERROR_INVALID_PARAMETER`（87）——系统拒绝禁用唯一的显示器。 |
| `DisplaySwitch.exe /external` | 没有外接屏时是空操作，屏幕始终不灭。 |
| `ES_AWAYMODE_REQUIRED` | 在 S0 机型上被忽略，照样进连接待机。 |

结论：在这台机器上，所有"命令式"关屏手段要么冻结整机、要么把显示驱动打崩。

### Lidless 的做法

**让系统按它自己的超时机制去关屏，同时按住它别睡。**

1. 读取当前"关闭屏幕"超时（交流/电池）并备份；
2. 临时改成 **2 秒**；
3. 会话全程同时持有 `ES_SYSTEM_REQUIRED`（`SetThreadExecutionState`）与 `PowerRequestSystemRequired`（`PowerCreateRequest`/`PowerSetRequest`）；
4. 等 `GUID_CONSOLE_DISPLAY_STATE` 通知报告显示器已关闭——这才是"成功"判据，而不是 `Thread.Sleep` 猜；
5. 唤醒时释放请求、恢复超时、删除备份。

机理：显示空闲计时器到期后，电源管理器会**请求**进入现代待机，原因是 `Idle Timeout`；这个请求可以被"系统必需"保活取消，这里就被取消了。而面板断电本身发生在显示栈里（内屏进 D3），并不要求整机进入连接待机。事件日志正是这个形状：面板灭的瞬间一条 `506 Idle Timeout`，亮起时一条 `507`，中间**没有任何冻结**（实测：250ms 心跳循环节奏不变、1 秒自检日志无空洞、独立负载进程持续运行）。

### 实现里值得说的巧思

- **强制重挂计时器**：写入新的 2 秒超时后，旧的计时器可能还在按原周期走，灭屏会拖很久。先 `SetThreadExecutionState(ES_DISPLAY_REQUIRED)` 再立刻 `ES_CONTINUOUS`，逼系统按新超时重新计时。实测把灭屏时间从 4.2–12.4 秒（抖动）压到 **2.5–3.4 秒**（稳定）。
- **不谎报成功**：`TurnOffAsync` 只有等到"显示器已关闭"的电源通知才返回成功；14 秒等不到就恢复电源计划、返回失败并点名可疑进程。界面敢写"内屏已熄灭"，是因为它真的确认过了。
- **取消是即时的**：启动序列整段持有状态机信号量，"结束熄屏"按钮原本要排队 15 秒。现在先取消一个 linked `CancellationTokenSource`，让等待中的面板调用退出来，`catch` 里先把电源计划恢复，按钮 **0.21 秒**就回到待机中。
- **唤醒源只在"确认熄灭后"才武装**：熄灭等待期内按键盘不会误杀会话；面板灭了之后的任何输入才会结束会话。实现是 80ms 轮询 `GetLastInputInfo`，外加一个 `WH_KEYBOARD_LL` 低层键盘钩子识别快捷键（注入的键盘事件会被系统过滤，钩子是唯一可靠方式）。
- **崩溃自愈**：改动超时前把原值写进 `%LOCALAPPDATA%\Lidless\video-idle-backup.txt`；启动时若发现孤儿备份（上次被强杀），自动恢复。
- **不重复两份文案的本地化**：5 个内嵌 JSON、322 个键，切语言时所有控件即时重绘。Avalonia 的索引器绑定不会响应 `Item[]` 通知（实测踩过），所以每个键包一层可观察的 `LocText` 对象、用属性绑定——这才让语言按钮无需重启就真正生效。
- **单文件自包含发布**：`Lidless.exe` 一个约 94 MB 的文件，运行时打包在内，拷到任何 Win10/11 x64 上双击即用；无安装器、无管理员；不留下持久化的系统设置改动。

## 快速上手

环境要求：Windows 10/11 x64。发布版是自包含的，**不需要安装 .NET**。

1. 从 [Releases](https://github.com/Yang-YTY123/screen-off-keep-awake/releases) 下载 `Lidless-v1.0.2-win-x64.zip`，解压到任意目录；
2. 双击 `Lidless.exe`，首次运行会显示一次性引导；
3. 点 **开始熄屏**：5 秒倒计时（任意键取消），倒计时结束后内屏断电熄灭，约 **2–4 秒**；
4. 按任意键或动鼠标：内屏 **一次** 点亮（约 0.2 秒），会话写入统计。

可选：

- **防误触模式**：设置里开启。首次开启会有 5 秒不可跳过的警告，说明此后只有 `Ctrl+F9+F10` 能结束会话；误触只点亮 10 秒黑色提示屏，之后自动重新熄灭；每次输入都会再次显示提示界面。
- **定时关机**：开始前选"X 小时后关机"。到点前若你唤醒，计划自动取消并弹窗告知。
- **界面语言**：右上角按钮在中文 / English 之间切换，选择会记住。

## 从源码构建

需要 .NET 10 SDK。

```pwsh
git clone https://github.com/Yang-YTY123/screen-off-keep-awake.git
cd screen-off-keep-awake

# 运行
dotnet build src/Lidless/Lidless.csproj -c Release
dotnet run --project src/Lidless/Lidless.csproj -c Release

# 单元测试（36 个）
dotnet test tests/Lidless.Tests/Lidless.Tests.csproj -c Release

# 单文件、自包含发布
dotnet publish src/Lidless/Lidless.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o out
```

## 诚实的限制清单

- **它依赖系统的"关闭屏幕"路径。** 任何持有 `ES_DISPLAY_REQUIRED` 的程序（OPPO/ophone 助手这类手机投屏、视频播放器、演示模式、远程桌面工具）都会让内屏无法熄灭。Lidless 无法绕过，所以它会在 14 秒后如实报失败、恢复设置，并告诉你哪些进程看起来是嫌疑对象。
- **熄屏不是瞬时的。** 从倒计时结束到面板断电约 2–4 秒。命令式的"立刻关屏"（`SC_MONITORPOWER`）确实存在，但它正是让这台机器冻结的东西，因此不用。
- **只在一种机器上验证过。** Windows 11 26200、现代待机、RTX 5070 Ti 直连内屏。其他笔记本、独显直连/MUX 组合、传统 S3 睡眠的机器需要自行验证——机制上 S3 机器应该更安全（没有现代待机可进），但我没有实测数据。
- **macOS 与 Linux 实现存在，但没有真机验证。** 界面与状态机完全一致，平台层在 Linux 用 `xset`/Wayland DPMS、在 macOS 用 `pmset displaysleepnow`。请当作实验性功能。
- **不做安全防护。** Lidless 从不锁屏，唤醒也不需要密码。离开座位请自己锁屏——这件事它按设计不会替你做。
- **锁屏之上无法显示提示。** 手动 Win+L 后，防误触提示界面画不到锁屏之上（Windows 安全桌面限制），因此锁定期间 Lidless 选择保持熄屏而不是点亮锁屏；解锁后恢复正常，详见上一节。
- **定时关机只有代码审查与单元测试，没有做破坏性实测。** 到点仍处于熄屏时它会调用 `shutdown.exe /s /t 0 /f`；我不想真把测试机断电，所以这条留给你按验证步骤自验。
- **意外中断的统计精度有上限**："上次会话于 HH:MM:SS 意外中断（误差不超过 20 秒）"，因为心跳是 20 秒写一次，不可能精确到秒。
- **只管内屏。** 外接显示器不会被关闭。

## 手动锁屏（Win+L）时会发生什么

Lidless 从不自己锁屏，但你可以随时按 Win+L 把机器锁上。两种模式下的行为：

- **普通模式**：锁屏后系统接管显示，任何输入都会点亮锁屏界面（这是 Windows 的行为，应用无法阻止）；会话仍在进行，系统按 2 秒超时很快再把屏幕关掉。
- **防误触模式**：Lidless 通过 Windows 的 WTS 会话通知感知到锁屏，**锁定期间不再显示防误触提示界面**——Windows 会把锁屏切到「安全桌面」，任何普通应用窗口都无法绘制在锁屏之上。此时若仍按 10 秒点亮，只会出现「锁屏被照亮 10 秒却看不到提示」的怪象。所以锁定期间它忽略输入、保持熄屏，解锁后立即恢复。
- **解锁后的第一次按键**：把画面从锁屏唤回桌面的那一次输入由锁屏界面自己消费，不会进入任何应用。Lidless 在收到解锁通知时会清空残留按键状态并重挂键盘钩子，因此正常情况下**解锁后按一次快捷键即可结束会话**；如果第一次按下的正好是「唤回桌面」的那一下，请再按一次。

一句话：锁屏期间屏幕该黑就黑着，不会为了显示一个你看不见的提示而亮屏。
## 如果你正在寻找……

**中文**：如果你搜的是"笔记本怎么关屏继续跑程序"、"Windows 关掉屏幕但电脑继续运行"、"笔记本挂机跑 AI 模型屏幕太亮怎么关"、"合盖不休眠 关屏保活"——这个项目就是为这件事写的：内屏真断电、机器不睡、一按就回来、绝不锁屏。它不是把屏幕变黑，也不是把亮度调到 0。

**English**: if you searched for "turn off laptop screen but keep it running", "Windows turn off display without sleeping", "keep laptop awake with screen off overnight", "run a long job with the lid open and the screen dark", this is that tool: the panel is really powered down, the machine keeps working, one key brings it back, and it never locks the screen.

## 平台现状

| 平台 | 状态 |
|---|---|
| Windows 11（S0 现代待机 / 传统 S3） | 核心实现，已在靶机实测；S3 机器逻辑上更简单但未实测 |
| macOS | 实现完成（`pmset displaysleepnow` + `caffeinate`），未真机验证 |
| Linux（X11 / Wayland） | 实现完成（`xset dpms force off` / `swayidle` 类路径），未真机验证 |

三个平台共用同一套界面与状态机；界面语言跟随系统，行为与判断标准完全一致。

## 维护声明

这是个人项目，我每天晚上都在自己的笔记本上用它，所以会持续维护：issue 我会认真看，尤其是"别的机型不工作"的反馈——那正是这套方案最需要补的数据。响应时间不承诺，但它不会烂尾。

## 测试与质量

### 常规软件测试

| 层次 | 内容 | 结果 |
|---|---|---|
| 单元测试 | 36 个 xUnit 用例：两语言键位对齐、系统语言判定表、归一化、缺键兜底、格式化兜底、可观察文案对象、XAML 引用的键全部存在 | **36/36 通过**（`dotnet test`） |
| 构建 | Release 构建 | **0 警告 0 错误** |
| CI | GitHub Actions（`windows-latest`）：restore → build → test → 上传结果 | 见顶部徽章 |
| 端到端 | PowerShell + UI Automation 驱动真实窗口：开始、倒计时、跳过、等待期取消、输入唤醒、防误触全周期、单实例、定时关机取消、退出、意外中断 | 8 条流程，每次改动后回归 |
| 静态检查 | 仓库无本机绝对路径/用户名/token；用户可见文案全部走资源文件（`src` 下注释外的中文字面量 grep 为 0） | 通过 |

### 本项目特有的实测证据

三条红线在靶机上的实测：

| 指标 | 测法 | 结果 |
|---|---|---|
| **背光真灭** | `GUID_CONSOLE_DISPLAY_STATE` 电源通知 + 目视确认背光熄灭 | 跳过路径 **2.5–3.4 秒**、倒计时路径 **2.9–3.7 秒** |
| **任务零冻结** | 1 秒自检日志 + 20 秒心跳文件 + 独立 1 秒负载进程（30ms CPU 自旋 + ping + 时间戳） | 10 分 12 秒浸泡：负载 551 行、最大间隔 **1251 ms**；16 分 7 秒浸泡：1134 行、最大间隔 5016 ms（`Test-Connection` 偶发，无分钟级空洞）；内核日志只有 1 条 `506 Idle Timeout` 与 1 条 `507 Input`，**没有进入连接待机、没有 `SC_MONITORPOWER` 原因** |
| **一次点亮** | 真实按键 / 真实快捷键 / 注入鼠标 | **0.2 秒**亮起，会话一次结束，不再回黑（30+ 次会话验证） |
| 不锁屏 | 全代码无 `LockWorkStation`；会话期间临时 `DelayLockInterval=0xFFFFFFFF`，结束后恢复；`Winlogon 811/812` 锁屏通知 0 条 | 通过（2027-01-01 实测） |
| 失败路径 | 一个辅助程序持有 `ES_DISPLAY_REQUIRED` 时启动会话 | **14 秒**后失败、设置恢复、提示指认可疑进程 |

排除性实验（广播 `SC_MONITORPOWER`、定向 `SC_MONITORPOWER`、DDC/CI、传统 IOCTL、CCD 零路径、`ES_AWAYMODE_REQUIRED`）的全部数字、事件日志片段与蓝屏参数，见 [`docs/self-test-report.md`](docs/self-test-report.md)。

## 目录结构

```
src/Lidless/            Avalonia 应用（界面、状态机、平台层）
  Core/                 会话状态机、设置、日志、本地化
  Platform/             Windows / macOS / Linux / 模拟实现
  Ui/                   窗口、视图模型、样式
tests/Lidless.Tests/    xUnit 测试
docs/                   自测报告、引擎决策记录、需求存档、复测步骤、截图
.github/workflows/      CI
```

更多截图：

![倒计时](docs/screenshots/countdown-zh.png)
![英文界面](docs/screenshots/main-en.png)
![防误触提示](docs/screenshots/overlay-zh.png)

## 许可证

MIT，见 [LICENSE](LICENSE)。
