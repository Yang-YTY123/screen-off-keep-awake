# Lidless 需求规格（用户原文，权威版本）

> 本文档为用户提出的硬性需求，实现必须逐条满足。原文见对话，以下为完整转载。

## 二、需求（硬性要求）

1. 开盖使用，不合盖
2. 保持 S0 现代待机架构，不把机器切到 S3
3. 不改注册表
4. 内屏背光**真正熄灭**：不是 PWM 亮度 0% 后"暗着仍亮"，也不是显示纯黑画面而背光还开着；要求面板供电真正断开
5. 熄屏期间系统正常工作：CPU/网络/磁盘保持运行，数小时长任务（AI 负载）不被冻结或挂起
6. 纯软件方案
7. 期望熄屏与唤醒干脆利落（若硬件层面达不到，需明确说明差距在哪）

## 1. 交付物

- 一个有 GUI 的桌面程序；Windows 版完整交付至 `仓库根`（含源码与可直接运行的构建产物），附构建与运行说明
- 面向**笔记本**（对台式机无意义，GUI 无需为台式机留路径）
- 跨平台：自动识别 Windows / macOS / Linux 并执行对应实现，三系统用户操作与界面无区别。Windows 版是唯一必须严格验收的版本；macOS/Linux 上本问题域不存在本文故障，作为同架构的自然延伸

## 2. 三条体验红线（验收标准，不可协商）

1. **背光真灭**：内屏面板供电必须真正断开。PWM 亮度 0%、显示纯黑画面等"假熄屏"一律不合格
2. **任务零冻结**：熄屏期间 CPU/网络/磁盘全速运行数小时，任何冻结、挂起、假死均不合格
3. **唤醒一次性成功**：用户操作后必须一次亮屏并结束会话。**唤不醒、亮 1~2 秒又黑、需多次操作、循环拉锯——均不合格。** 这是本程序存在的意义，宁可砍功能不可破这条

另有一条实现红线：**严禁任何形式的自动锁屏动作**，熄屏与锁屏不得有任何绑定。

## 3. 核心交互模型

程序是一个熄屏会话状态机，GUI 主轴按状态呈现：
**待机中 → 倒计时中 → 熄屏中 → 已结束（统计）**

### 3.1 待机中

- 主按钮"开始熄屏"；设置区：倒计时开关与秒数 n（默认 5，范围 1~600，可跳过立即熄屏）、防误触模式开关（默认关）及快捷键、定时关机（可选，X 小时后关机）
- 上次会话卡片：时长、结束时间（精确到秒）、结束原因（正常唤醒 / 定时关机 / 意外中断），最近若干次会话可翻查
- 日志查看入口
- 常驻"这是什么"四行简介：是什么（笔记本过夜跑任务的灭背光工具）→ 怎么用（设好点开始，任意键回来）→ 一句话原理（告诉系统"我在工作别睡"，再断开显示器供电）→ 边界（进出熄屏瞬间的表现因机型而异，但三条红线必须成立）
- 首次运行有一次性引导

### 3.2 倒计时中

- 醒目倒计时数字；**任意键/点击即取消**（不熄屏）；另设"跳过倒计时立即熄屏"
- 若防误触模式开启，当前快捷键以最大字号常驻显示

### 3.3 熄屏中

- 背光真灭，系统全速运行
- 程序记录会话事件流，每 15~30 秒向磁盘写一次带时间戳的心跳，用于意外中断检测
- 若此时用户再次启动程序：单实例，直接弹出状态窗口——"会话进行中，已稳定运行 X 小时 X 分"，附"结束熄屏"按钮

### 3.4 唤醒（默认模式，无防误触）

- **用户的任意输入 = 结束熄屏会话**：一次性亮屏，回到程序"已结束"统计页
- 严禁：唤不醒、回黑循环、要求用户去点程序里某个按钮才能恢复

### 3.5 唤醒（防误触模式开启时，默认关闭）

- 仅快捷键正式结束会话（默认 Ctrl+F9+F10；用户可改，"按下即录入"式修改；内置常见快捷键冲突提示）
- 误触（非快捷键输入）：点亮提示界面——纯黑底、屏幕中央白色大字"防误触模式 · 按下 [当前快捷键] 结束熄屏"，10 秒后自动重新熄灭
- 误触按"一次按下并松开"计，按住不放不重复触发；提示关闭后 30 秒冷却期内，新误触直接忽略、不点亮屏幕（防桌面抖动/压键导致背光频闪）
- 提示界面显示期间按下快捷键：正常结束会话
- 首次启用该模式：5 秒醒目且不可跳过的警告（启用后除快捷键外无法结束熄屏；遗忘快捷键重启即可，无任何损失）。此后每次开始熄屏，倒计时界面已大字提示快捷键

### 3.6 定时关机（可选，会话级）

- 会话开始时可选"X 小时后关机"；到点且会话仍在：执行关机，该时刻精确到秒，计入统计与日志
- **会话因任意唤醒而结束 = 关机计划自动取消**，并弹窗告知："因你已唤醒，定时关机已取消"；日志同步记录
- 关机计划不跨会话存活

## 4. 窗口与实例规则

- X = 退出程序，任何时刻、无需确认
- 无系统托盘
- 单实例（见 3.3）
- 若退出时会话仍在进行（仅防误触模式可能），日志记"会话因程序退出终止"

## 5. 日志与统计

- 事件流：会话开始 / 倒计时取消 / 熄屏达成 / 唤醒 / 关机计划设定·取消·执行 / 意外中断 / 程序退出终止，全部带时间戳；GUI 内可查看，同时写入日志文件
- 统计：会话总时长与"已连续稳定运行时长"；结束原因三分类
- 意外中断检测：下次启动比对最后心跳与本次开机时间，不符则显示"上次会话于 [最后存活时间] 意外中断（疑似断电/强制关机）"，并**注明误差 ≤ 心跳间隔**；不得对意外中断虚报到秒
- 定时关机造成的结束时刻精确到秒

## 6. 输出要求

1. 完整源码 + Windows 可运行构建产物，置于 `仓库根`，附构建与运行说明
2. 自测报告：针对第 2 节三条红线，在靶机环境（Windows 11 26200.8246，ConnectedStandby=true）上的实测结果；某条无法完全达标时，如实写明现象、机理分析与缓解措施
3. 给出供用户复测的验证步骤

---

# 附：工程契约（implementer 必读）

## 技术栈
- .NET 10 + **Avalonia 11**（模板已 `dotnet new install Avalonia.Templates` 安装；`dotnet new avalonia.app` 可用）
- 单工程：`src\Lidless\Lidless.csproj`（net10.0），命名空间 `Lidless`
- 发布：`dotnet publish src\Lidless -c Release -r win-x64 --self-contained -p:PublishSingleFile=false -o dist\win-x64`
- 界面语言：简体中文（硬编码字符串，不做 i18n）
- 定位：笔记本熄屏保活会话工具。无托盘、无自动锁屏、不写注册表

## 目录结构（必须遵守）
```
src/Lidless/
  Lidless.csproj
  Program.cs                  # AppBuilder 入口
  App.axaml / App.axaml.cs
  Core/
    SessionState.cs           # 状态机枚举：Idle, Countdown, Off, Ended
    SessionController.cs      # 状态机核心逻辑（不依赖 UI 与 OS，用 IClock/接口注入）
    SessionRecord.cs          # 会话记录（开始/结束时间、原因、时长、定时关机）
    SessionReason.cs          # Normal, ScheduledShutdown, Unexpected
    EventLogEntry.cs          # 事件流条目
    AppLog.cs                 # 事件流 + 文件日志（线程安全，UTF-8，按天/按会话）
    Settings.cs / SettingsStore.cs  # JSON 持久化（含最近会话列表、首次引导标记）
    HeartbeatWriter.cs        # 15~30s 心跳文件写入 + 上次会话意外中断判定
  Platform/
    IPanelService.cs          # 面板电源接口（见下）
    ISystemKeepAlive.cs       # 保持系统不进入 sleep/CS 的租约接口
    IWakeSource.cs            # 用户输入检测接口
    IShutdownService.cs       # 定时关机接口
    PlatformServices.cs       # 工厂：按 OperatingSystem.IsWindows()/IsMacOS()/IsLinux() 选择实现
    Simulated/*.cs            # 无副作用模拟实现（仅供开发自测，运行时不得被用户选中）
    Windows/WindowsPanelService.cs      # 【lead 负责实现，勿改】
    Windows/WindowsKeepAlive.cs         # 【lead 负责实现，勿改】
    Windows/WindowsWakeSource.cs        # 【lead 负责实现，勿改】
    Windows/WindowsPlatformServices.cs  # 【lead 负责实现，勿改】
    Mac/MacPanelService.cs       # pmset displaysleepnow / 唤醒由输入触发
    Mac/MacKeepAlive.cs          # caffeinate 子进程或 IOKit assertion
    Linux/LinuxPanelService.cs   # X11 DPMS (xset dpms force off) 或 loginctl；Wayland 下不支持则报明确错误
    Linux/LinuxKeepAlive.cs      # systemd-inhibit --what=idle:sleep
  Ui/
    MainWindow.axaml(.cs)     # 主窗口：四态主轴
    OverlayWindow.axaml(.cs)  # 防误触提示界面（纯黑底、白字、无边框、置顶）
    SettingsView / SessionListView / LogView
```

## 接口契约（lead 与 implementer 的分界线）

```csharp
namespace Lidless.Platform;

public enum PanelOffOutcome { Success, Unsupported, Failed }

public sealed record PanelOffResult(PanelOffOutcome Outcome, string Detail);

public interface IPanelService
{
    // 断开内屏供电。返回 Success 时必须保证面板已熄灭（实现内部负责等待/校验）。
    Task<PanelOffResult> TurnOffAsync(CancellationToken ct);
    // 恢复内屏供电（唤醒）。幂等、可重入，失败要抛异常供上层重试/告警。
    Task TurnOnAsync(CancellationToken ct);
    // 诊断信息（写入日志与自测报告）
    string Diagnostics { get; }
}

public interface ISystemKeepAlive : IAsyncDisposable
{
    Task AcquireAsync(CancellationToken ct);   // 阻止系统进入 sleep/Connected Standby
}

public interface IWakeSource : IAsyncDisposable
{
    // 任意用户输入开始/结束时触发（实现内部去抖，仅一次按下计一次）
    event EventHandler? UserInput;
    Task StartAsync(CancellationToken ct);
    Task StopAsync();
}

public interface IShutdownService
{
    Task<PanelOffResult> ShutdownAsync();
}
```

## UI/状态机要求（防误触细节）
- 倒计时期间任意键/点击 → 取消回待机（并记日志）。
- 熄屏中默认模式：首次 `UserInput` → 立即 `TurnOnAsync` → 切到 Ended（统计页）。
- 防误触模式：`UserInput` 若不是配置的快捷键 → 显示 OverlayWindow 10 秒（每秒可更新剩余秒数）→ 自动 `TurnOffAsync` 重新熄灭；Overlay 关闭后 30 秒冷却，冷却期内输入完全忽略；快捷键命中 → 结束会话。快捷键录入：用户按下组合（2~4 个键同时按下）即录入，需检测常见冲突（如 Ctrl+Alt+Del、Win+L、Ctrl+Shift+Esc、Alt+F4、Ctrl+Esc）并给出提示文案。
- 定时关机：倒计时结束后若设定 X 小时，到点若仍在熄屏态 → 执行关机并记录精确到秒；任何唤醒都取消计划并弹窗"因你已唤醒，定时关机已取消"。
- 单实例：命名 Mutex `Local\Lidless.SingleInstance`；第二实例通过命名管道把"显示状态窗口"请求发给第一实例后退出。

## 关于平台实现的说明
- Windows 三个 `Windows/*.cs` 由 lead 提供，implementer 只需保证 `PlatformServices` 能正确分派、且编译通过。
- macOS/Linux 实现要"真实可用"（用系统命令/系统 API），失败时在 UI 明确报告原因，不得静默假装成功。
