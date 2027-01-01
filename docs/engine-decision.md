# 引擎选型记录：为什么是「系统空闲熄屏 + 保活请求」

记录日期：2026-12-06　靶机：一台 RTX 5070 Ti Laptop 独显直连笔记本 / Win11 26200.8246 / ConnectedStandby=true /
RTX 5070 Ti Laptop（32.0.16.2114）/ 内屏 BOE NE160QDM-NM9 2560x1600@300Hz，eDP 直连独显。

本文记录的是**实测**，不是推测。每一行「否决」背后都有可复现的命令与日志，证据文件在
`_research\` 下（探针源码 `PanelProbe\`、日志 `probe-*.log`，浸泡测试 `soak\`）。

---

## 1. 起点：原开源项目为什么炸

原项目 `StayAwake-Windows-1.0.1` 的「仅关屏」做的事是：

```csharp
SendMessageTimeout(HWND_BROADCAST, WM_SYSCOMMAND, SC_MONITORPOWER, 2,
                   SMTO_ABORTIFHUNG, 250, out _);
```

实测（四轮，`<故障现场日志目录>\awake-test-*.log`）发现：调用返回被卡住 79 秒 ~ 7 分 48 秒，
事件日志在同一时刻出现成对的 Kernel-Power 506/507，且事件消息直接写明原因：

> 系统正在进入新型待机状态　原因: **SC_MONITORPOWER**
> 系统正在退出新型待机状态　原因: Input Mouse

机制推断（已被后续实验证实）：广播会把 `SC_MONITORPOWER` 投递给**每一个顶层窗口**，每个窗口的
`DefWindowProc` 各自触发一次「显示器断电」流程；在本机，这一流程的实际语义是**进入连接待机**，
于是广播一次 → 十几个窗口 → 十几次连接待机进入/退出 → 1 秒级风暴 → 用户态全线冻结、
USB 重新枚举（蜂鸣）、锁屏进程 `LockApp.exe` 被挂起（Application Hang 1002）。
用户描述的「亮 1–2 秒又黑、循环拉锯」就是这套风暴 + 唤醒竞争的表现。

## 2. 逐个排除的方案（全部实测）

| # | 方案 | 实测结果 | 结论 |
| --- | --- | --- | --- |
| 1 | `SC_MONITORPOWER(2)` 定向发给自己的窗口（非广播） | 面板灭；**整机冻结 305 秒**（心跳 18:44:52.857 → 18:49:57.316）；无 PBT_APMSUSPEND，但事件日志 506/507 成对出现 | ✗ |
| 2 | 同上 + 每 50ms 重发 `SetThreadExecutionState` / `PowerSetRequest` | **仍然冻结 305 秒**（20:16:46 → 20:21:56），保活请求完全无效 | ✗ |
| 3 | 同上 + 先把显示器切到 60Hz | 切换成功，但**冻结 81 分钟**（18:50:58 → 20:12:03），独立监视进程同时停写 | ✗ |
| 4 | 唤醒时再发 `SC_MONITORPOWER(-1)` | 唤醒后 **蓝屏 VIDEO_TDR_FAILURE 0x116**（`C:\Windows\Minidump\120626-14312-01.dmp`，param3=0xC000009A） | ✗ |
| 5 | `DisplaySwitch.exe /external`（显示拓扑切换） | 无外接屏时是空操作，屏幕**从未熄灭** | ✗ |
| 6 | `SetDisplayConfig` 零路径（彻底禁用唯一显示器） | 返回 **87 ERROR_INVALID_PARAMETER**，Windows 不允许禁用最后一个显示器 | ✗ |
| 7 | 传统视频 IOCTL `IOCTL_VIDEO_SET_OUTPUT_DPMS`（`\\.\LCD`） | 句柄能打开，`DeviceIoControl` 返回 **50 ERROR_NOT_SUPPORTED**（WDDM 下没有传统 DPMS 后门） | ✗ |
| 8 | DDC/CI `VCP 0xD6`（DPMS）/ `0x10`（亮度） | 内屏 `GetMonitorCapabilities`/`GetVCPFeature` 全部失败，错误 **0xC0262582 ERROR_GRAPHICS_I2C_ERROR_TRANSMITTING_DATA** | ✗ |
| 9 | NVAPI `NvAPI_Disp_DpAuxChannelControl` 写 DPCD 0x600=D3 | 接口 ID 已知（`0x8EB56969`），但结构体 `NV_DPCD_PARAMS_VER3` 无公开定义，NVIDIA 官方论坛确认「没人知道 hopCount/hop/tilePosition 的含义」 | ✗（不可行，缺少可验证的结构定义） |
| 10 | `ES_AWAYMODE_REQUIRED`（让系统进入「离开模式」） | S0 机型上被忽略，实测仍进连接待机 | ✗ |
| 11 | 亮度归零 / 纯黑画面 | 背光未断（用户已定性为「假熄屏」） | ✗ |
| 12 | **系统空闲熄屏 + `ES_SYSTEM_REQUIRED` + `PowerRequestSystemRequired` 保活** | 面板 **1.46 秒**断电（`CONSOLE_DISPLAY_STATE=0`）；整个熄屏期只有 1 条**被保活请求中止**的 506（原因 `Idle Timeout`），**没有任何一条原因含 `SC_MONITORPOWER`**；1 秒心跳最大间隔 **1.014 s**（零冻结）；任意输入 **一次点亮**；配合会话期间临时 `DelayLockInterval=0xFFFFFFFF`（2027-01-01 修复）不出现锁屏 | ✓ |

## 3. 为什么 12 号可行（机理）

关键在「两个请求的先后与语义」：

- `SC_MONITORPOWER` 是一个**直接命令**，它绕过了电源管理器对「系统是否忙」的判断，
  直接触发显示器电源转换；在本机的实现里这一步同时把系统推进连接待机。
- 空闲熄屏是一个**超时策略**：电源管理器先看有没有保活请求（`ES_SYSTEM_REQUIRED` /
  `PowerRequestSystemRequired`），发现「系统忙」→ 只关显示器、不进入待机。
  实测 20:14:27 那条 506 是在探针启动**之前**（用户态还没持请求时）由空闲路径产生的；
  探针一起来持有请求，系统就一直活着（心跳连续 46 秒无空洞），输入后 1.3 秒点亮且没有 507。

也就是说：**让系统自己去熄屏，熄屏就只是「关显示器」；命令它熄屏，熄屏就变成「整机待机」。**

补充（实测发现）：熄屏瞬间系统仍会记一条 506「进入新型待机（原因 Idle Timeout）」，但保活请求让它
**停在「请求了、没真进去」的状态**——用户态不受影响；唤醒时补一条 507。防误触遮罩每亮灭一次，
会产生一对这样的 506/507，同样不冻结（负载进程最大间隔 1.5 秒）。

## 4. 代价与边界（如实记录）

1. 熄屏有 1–6 秒延迟（超时语义），做不到「点击即刻黑」。
2. 依赖系统自身熄屏：若有程序阻止熄屏（视频、演示、远程桌面），超时不会生效。
   引擎等 14 秒（2 秒超时 + 12 秒余量，100 毫秒轮询）仍未见 `CONSOLE_DISPLAY_STATE=0` 就回滚设置并报失败，
   绝不假装成功。
3. 我们把「关闭屏幕」超时临时改成 2 秒（并用 ES_DISPLAY_REQUIRED 先点后关，强制系统按新超时重新计时），会话结束恢复原值，并被备份文件保护（强杀后可恢复）。
   这是本方案唯一改动的系统设置；用户已明确允许（方案 a）。
4. 唤醒侧我们**从不**调用任何显示器电源 API：只依赖用户的真实输入，因此不存在
   「双重上电请求」踩踏驱动的问题——这正是原项目蓝屏的成因。

## 5. 对「三条红线」的对应关系

| 红线 | 本方案如何满足 | 证据 |
| --- | --- | --- |
| 背光真灭（面板断电） | 走系统显示器断电流程，`GUID_CONSOLE_DISPLAY_STATE` 由 1 变 0（不是亮度 0、不是黑画面） | `EngineTest` 日志 1.46 s 达成；浸泡测试全程 `State=0` |
| 任务零冻结 | 保活请求先于熄屏请求生效，系统不进入连接待机 | 浸泡测试：1 秒心跳最大间隔 1.014 s；窗口内核事件只有 1 条 `Idle Timeout` 型 506（被中止）+ 唤醒时 1 条 507，无 `SC_MONITORPOWER` 型事件 |
| 唤醒一次性成功 | 只等真实输入，不发 `-1`；输入即结束会话并恢复设置 | UIA 注入 → `[信息] 内屏已点亮（用户输入）` + `[唤醒] 会话结束`，单次 |
| 不锁屏 | 程序不调用 `LockWorkStation`；会话期间临时把 `HKCU\Control Panel\Desktop\DelayLockInterval` 设为 `0xFFFFFFFF`，结束后恢复原值 | 2027-01-01 真机实测：会话期间 `DelayLockInterval=-1`、桌面保持 Default、Winlogon 811/812 锁屏事件 0 条 |

## 6. 仍然存在的风险（不隐瞒）

- **驱动级缺陷不可由用户态修复**：本机 `nvlddmkm` 在「显示器 D3 下电 → 上电」路径上会挂起
  甚至 TDR 失败（0x116）。我们的方案完全绕开这条路径（不碰显示器电源接口），因此不触发它；
  但如果用户在会话期间**手动**拔插 HDMI/DP、或合盖、或系统自己因为别的原因走显示器电源转换，
  仍可能撞上同一缺陷。这类外部事件不在本工具控制范围内。
- 若 Windows 更新改变了空闲熄屏与保活请求的优先级，方案可能需要重新验证。复测步骤见
  `docs/verification-steps.md`。
