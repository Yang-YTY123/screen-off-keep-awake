[English](README.en.md) | **简体中文**

# Lidless

**Turn the internal panel of a laptop truly off — backlight and all — while the machine keeps running at full speed. Any key brings it back in one shot, and the system never locks itself.**

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Release](https://img.shields.io/github/v/release/Yang-YTY123/screen-off-keep-awake?label=release)](https://github.com/Yang-YTY123/screen-off-keep-awake/releases)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/platform-Windows%2011%20%C2%B7%20macOS%20%C2%B7%20Linux-lightgrey)](#platforms)
[![CI](https://github.com/Yang-YTY123/screen-off-keep-awake/actions/workflows/ci.yml/badge.svg)](https://github.com/Yang-YTY123/screen-off-keep-awake/actions/workflows/ci.yml)

![Lidless main window](docs/screenshots/main-en.png)

---

## What it is

Lidless is a small desktop utility for one very specific job: **run a long job overnight on a laptop with the screen actually dark**, without the machine sleeping, hanging, stalling, or waking up into a locked screen.

It is not a screensaver. It is not "brightness at 0 %". It does not paint the screen black. It makes Windows cut power to the panel — the panel's backlight goes out because the panel itself is switched off — while a system keep-alive request holds the machine in a running state.

## The problem it solves

Anyone who leaves a laptop doing work overnight runs into the same wall:

- Close the lid → the machine sleeps, the job freezes.
- Change the power plan to "never turn off the display" → the panel stays lit all night, wasting power, lighting up the room, and burning the panel.
- Use a "monitor off" tool → on modern laptops (S0 / Modern Standby) these often push the machine into Connected Standby, and everything freezes until you touch the keyboard. Some of them wake up into a blue screen.
- Set brightness to 0 % → the backlight is still on. Dark, but on.

Lidless does the one thing that actually works on the machine it was built and verified for (see [Why this route](#why-this-route-instead-of-the-obvious-one)), and it refuses to pretend: if the panel does not go dark, it says so instead of showing a fake "success".

## Core features

| | |
|---|---|
| **Real panel-off** | Power to the internal panel is cut (D3), not dimmed, not a black overlay. Verified by `GUID_CONSOLE_DISPLAY_STATE` power notifications and by the panel going dark with the backlight off. |
| **Machine stays awake** | A `SetThreadExecutionState(ES_SYSTEM_REQUIRED)` + `PowerRequestSystemRequired` pair holds the system in a running state for the whole session. No sleep, no Modern Standby entry, no freeze. |
| **One-shot wake** | Any key or mouse movement ends the session and lights the panel once. No "lights up for one second, then black again", no loop, no pressing ten times. |
| **No lock screen** | Lidless never calls `LockWorkStation`. While a session is active it temporarily sets Windows' "require sign-in after away" delay (`HKCU\Control Panel\Desktop\DelayLockInterval`) to never so Modern Standby cannot lock the screen when the display turns off, and restores it the moment the session ends. |
| **No admin rights** | Runs as a normal user. No service, no driver; it only temporarily changes the current power plan's "turn off display" timeout and `DelayLockInterval`, restoring both when the session ends. |
| **Honest failure** | If something holds the display open (phone mirroring, video players, presentation mode, remote desktop), the session fails after 14 s with a readable reason and a hint about which process is likely holding it. The settings are restored. |
| **Crash-safe settings** | The original "turn off display" timeout is saved to a backup file before the session and restored after it; if the app is killed mid-session, the next start restores it automatically. |
| **Session log & statistics** | Every session is recorded: start, panel-off achieved, wake reason, timed-shutdown set/cancelled/executed, unexpected interruption, exit. Viewable in the app and written to a log file. |
| **Anti-mistouch mode** | Optional. Only a hotkey (default `Ctrl+F9+F10`) ends the session; a mis-touch lights a black hint screen for 10 s, then goes dark again; every new mis-touch shows the hint again. |
| **Scheduled shutdown** | Optional per-session "shut down after X hours". Any wake cancels it and tells you so. |
| **Bilingual UI** | Chinese and English, following the system display language on first run, switchable at runtime, remembered across restarts. |
| **Single instance** | Starting it again while a session is running brings up a status window ("session running, X h Y m") instead of a second engine. |

**If Lidless is useful to you, a ⭐ helps other people find it.**

## How it compares

| Approach | Panel really off? | Job keeps running? | One-shot wake? | Verdict |
|---|---|---|---|---|
| Manually set "turn off display" to 1 minute | yes | yes | yes | Works, but you must edit the power plan before and after **every** session, and if you forget, the screen goes dark in the middle of your work. |
| `nircmd monitor off` / broadcast `SC_MONITORPOWER` | yes, briefly | **no** | **no** | On this machine it froze the whole system for 79 s–468 s and once ended in `0x00000116` (VIDEO_TDR_FAILURE). See the measurements below. |
| PowerToys Awake / Caffeine / keep-awake tools | no (screen stays on) | yes | n/a | The screen keeps burning all night — exactly what we are trying to avoid. |
| Brightness 0 % / black full-screen window | **no** (backlight on) | yes | yes | Looks dark in a dark room; the panel is still powered. |
| Lock screen + display off | yes | varies | **no** | Waking goes through the lock screen; on this machine it produced the "light up, lock, go black, beep, repeat" loop. |
| **Lidless** | **yes** | **yes** | **yes** | The route that survived measurement on the target machine. |

## Why this route instead of the obvious one

The obvious implementation — call `SC_MONITORPOWER` (the same thing `nircmd monitor off` does) — is what every similar tool does, and it is precisely what failed here. This section is the technical core of the project; the full experimental log is in [`docs/self-test-report.md`](docs/self-test-report.md) and [`docs/engine-decision.md`](docs/engine-decision.md).

### What the obvious route does on this machine

Target: a gaming laptop with an RTX 5070 Ti Laptop GPU, Windows 11 26200, **Connected Standby (S0 Modern Standby) = enabled**, RTX 5070 Ti Laptop driving the internal 2560×1600 panel directly.

| Experiment | Result |
|---|---|
| Broadcast `WM_SYSCOMMAND / SC_MONITORPOWER` (what the old tool and my first test script did) | The call blocks for **79 s / 171 s / 468 s**; the whole desktop is unresponsive meanwhile. Event log fills with paired `Kernel-Power 506/507` entries whose reason text is literally **"SC_MONITORPOWER"** — every top-level window handles the broadcast, and every handling attempt triggers a Modern Standby entry. |
| Targeted `SC_MONITORPOWER` to one private window | The panel goes dark in ~0.44 s … and then the machine freezes for **305 s**, once for **81 minutes** (ended only by a key press). `Kernel-Power 506` is logged with reason `SC_MONITORPOWER`; user-mode timers, threads and network all stop. |
| Sending `SC_MONITORPOWER(-1)` to wake it up again | **BSOD `0x00000116` (VIDEO_TDR_FAILURE)**, dump `120626-14312-01.dmp`, WER `6f639f9b-…`, `param3 = 0xC000009A`, `TdrDelay = 10 s`. The display driver's D3→D0 transition fails under this load. |
| DDC/CI `VCP 0xD6` (DPMS) | `GetVCPFeatureAndVCPFeatureReply` fails with `0xC0262582` (`ERROR_GRAPHICS_I2C_ERROR_TRANSMITTING_DATA`) — the internal eDP panel answers no DDC/CI. |
| Legacy `\\.\LCD` + `IOCTL_VIDEO_SET_OUTPUT_DEVICE_POWER_STATE` | `ERROR_NOT_SUPPORTED` (50). WDDM has no legacy DPMS path. |
| `SetDisplayConfig` with zero paths | `ERROR_INVALID_PARAMETER` (87) — Windows refuses to disable the only display. |
| `DisplaySwitch.exe /external` | No-op when there is no external monitor. |
| `ES_AWAYMODE_REQUIRED` | Ignored on S0 machines; the CS entry still happened. |

So: on this machine, every command-style way to switch the panel off either freezes the system or crashes the display driver.

### What Lidless does instead

**Let the OS do it, and keep the machine from sleeping through it.**

1. Read the current "turn off display" timeout (AC and DC) and back it up.
2. Temporarily set it to **2 seconds**.
3. Hold `ES_SYSTEM_REQUIRED` (`SetThreadExecutionState`) **and** `PowerRequestSystemRequired` (`PowerCreateRequest`/`PowerSetRequest`) for the whole session.
4. Wait for the `GUID_CONSOLE_DISPLAY_STATE` notification that says the display is off — that is the "success" criterion, not a `Thread.Sleep`.
5. On wake: release the requests, restore the timeout, delete the backup.

Why this works, mechanically: when the display idle timer expires, the power manager *requests* Modern Standby with reason `Idle Timeout`. That request is cancellable by a system-required keep-alive — and it is cancelled here. The panel power-down itself happens in the display stack (the embedded panel goes to D3); it does not require the machine to enter Connected Standby. The event log shows exactly this: one `506` with reason `Idle Timeout` at the moment the panel goes dark, a `507` when it comes back, and **no freeze** in between (measured: 250 ms heartbeat loop kept its cadence, 1 s self-check log had no gaps, a separate 1 s workload process kept running).

### Clever bits worth mentioning

- **Re-arming the idle timer.** After writing the new 2 s timeout, the old timer may still be running with its previous cycle, so the panel-off could take many seconds. Calling `SetThreadExecutionState(ES_DISPLAY_REQUIRED)` and immediately `ES_CONTINUOUS` forces the display idle timer to be re-armed with the new value. Measured effect: panel-off time went from 4.2 s–12.4 s (jittery) to **2.5 s–3.4 s** (stable).
- **No fake success.** `TurnOffAsync` only returns success after the power notification says the display is off. If 14 s pass without it, the app restores the power plan, reports failure and names likely culprits. That is why the GUI can truthfully say "the panel is off".
- **Cancel is instant.** The whole start sequence holds a semaphore; the "end now" button used to queue behind it for 15 s. A linked `CancellationTokenSource` is now cancelled first, the panel wait unwinds, the power plan is restored inside the `catch`, and the button returns in **0.21 s**.
- **Wake source is armed only after the panel was seen off.** Input during the 2 s wait cannot kill the session; input after the panel went dark ends it. The source polls `GetLastInputInfo` every 80 ms and additionally installs a `WH_KEYBOARD_LL` hook for the hotkey (injected keyboard events are filtered by the OS, so a hook is the only reliable way to see a real `Ctrl+F9+F10`).
- **Crash-safe restore.** The original timeout is written to `%LOCALAPPDATA%\Lidless\video-idle-backup.txt` before the change; on start the app checks for an orphaned backup (previous run killed) and restores it.
- **Localization without duplicated strings.** 322 keys in 5 embedded JSON files. Switching language re-renders every control instantly. Avalonia's indexer bindings do not refresh on `Item[]` notifications (verified the hard way), so each key is wrapped in a small observable `LocText` object and bound by property — that is the piece that makes the language button actually work without restarting.
- **Single-file, self-contained publish.** `Lidless.exe` is one ~94 MB file with the runtime inside; copy it anywhere and double-click. No installer, no admin; it leaves no persistent system-setting changes.

## Quick start

Requirements: Windows 10/11 x64. The release build is self-contained — **no .NET installation needed**.

1. Download `Lidless-v1.0.2-win-x64.zip` from [Releases](https://github.com/Yang-YTY123/screen-off-keep-awake/releases), unzip it anywhere.
2. Double-click `Lidless.exe`. The first run shows a one-time intro.
3. Click **开始熄屏 / Start panel-off**. A 5-second countdown runs (any key cancels), then the panel goes dark — takes about **2–4 seconds** from the countdown ending.
4. Press any key or move the mouse: the panel lights up **once**, in about 0.2 s, and the session is recorded.

Optional:

- **Anti-mistouch**: turn it on in settings. The first time you enable it, a 5-second non-skippable warning explains that from now on only `Ctrl+F9+F10` ends the session. Mis-touches light a black hint screen for 10 s and then go dark again; every input shows it again.
- **Scheduled shutdown**: choose "after X hours" before starting. If you wake before that, the plan is cancelled and a dialog tells you so.
- **Language**: the button in the header switches between 中文 and English; the choice is remembered.

## Build from source

Requires the .NET 10 SDK.

```pwsh
git clone https://github.com/Yang-YTY123/screen-off-keep-awake.git
cd screen-off-keep-awake

# app
dotnet build src/Lidless/Lidless.csproj -c Release
dotnet run --project src/Lidless/Lidless.csproj -c Release

# unit tests (36 tests)
dotnet test tests/Lidless.Tests/Lidless.Tests.csproj -c Release

# single-file, self-contained publish
dotnet publish src/Lidless/Lidless.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o out
```

## Honest limitations

- **It depends on the OS "turn off display" path.** Any program that holds `ES_DISPLAY_REQUIRED` (phone mirroring such as OPPO/OPhone Assistant, video players, presentation mode, remote-desktop tools) prevents the panel from going dark. Lidless cannot override that, so it fails honestly after 14 s, restores your settings, and tells you which processes look responsible.
- **Panel-off is not instant.** Expect 2–4 seconds. A command-style immediate switch exists (`SC_MONITORPOWER`) and it is exactly the thing that freezes this machine, so it is not used.
- **Verified on one machine.** Windows 11 26200, Modern Standby, RTX 5070 Ti driving the internal panel. Other laptops, discrete-GPU/MUX setups, or machines with legacy S3 sleep need their own verification — the mechanism should be safer on S3 machines (no Modern Standby to enter) but I have not measured it.
- **macOS and Linux builds exist but are untested on real hardware.** The same UI and state machine run there; the platform layer uses `xset`/Wayland DPMS on Linux and `pmset displaysleepnow` on macOS. Treat them as experimental.
- **No security.** Lidless never locks the screen, and waking needs no password. If you walk away, lock the machine yourself — the tool will not do it for you, by design.
- **Timed shutdown is exercised by code review, not by a destructive test.** It calls `shutdown.exe /s /t 0 /f` when the session is still running at the deadline. I did not shut the test machine down on purpose; the code path and the cancellation path are covered by tests and by the verification steps.
- **Statistics for an interrupted session are bounded**, not exact: "unexpected interruption, last alive at HH:MM:SS (error ≤ 20 s)" because the heartbeat is written every 20 s.
- **Internal panel only.** External monitors are not switched off.

## What happens when you lock the workstation (Win+L)

Lidless never locks the screen itself, but you can always press Win+L. Behaviour in each mode:

- **Normal mode**: the lock screen owns the display, so any input lights the lock screen (Windows behaviour, an app cannot prevent it). The session keeps running and the 2-second display timeout darkens the panel again right away.
- **Anti-mistouch mode**: Lidless notices the lock through Windows session (WTS) notifications and **stops showing the anti-mistouch hint while locked** — Windows switches to the secure desktop, and ordinary app windows cannot be drawn above it. Lighting the panel for 10 seconds would only produce a "lock screen lit up with nothing visible" effect. So while locked it ignores input and keeps the panel off, then resumes after unlock.
- **The first key press after unlocking**: the keystroke that dismisses the lock screen is consumed by the lock screen itself and never reaches an app. Lidless clears stale key state and re-arms its keyboard hook as soon as it sees the unlock, so **one hotkey press normally ends the session after unlocking**; if your first press was the one that dismissed the lock screen, press it once more.

In one line: while locked, the panel stays dark instead of lighting up to show a hint nobody can see.
## If you are looking for…

**中文**：如果你在搜"笔记本怎么关屏继续跑程序"、"Windows 关掉屏幕但电脑继续运行"、"笔记本挂机跑 AI 模型屏幕太亮怎么关"、"合盖不休眠 关屏保活"、"screen off keep running Windows laptop"——这个项目就是为这件事写的：内屏真断电、机器不睡、一按就回来、绝不锁屏。它不是让屏幕变黑，也不是把亮度调到 0。

**English**: if you searched for "turn off laptop screen but keep it running", "Windows turn off display without sleeping", "keep laptop awake with screen off overnight", "run a long job with the lid open and the screen dark", this is that tool: the panel is really powered down, the machine keeps working, one key brings it back, and it never locks the screen.

## Maintenance

This is a personal project. I use it every night on my own laptop, so it will keep being maintained, I read every issue, and I am happy to hear about other machines (especially where it fails). I cannot promise a response time — but nothing here is abandoned.

## Testing and quality

### Standard software tests

| Layer | What | Result |
|---|---|---|
| Unit tests | 36 xUnit tests: resource key parity for both languages, system-language detection table, normalization, missing-key fallback, format fallback, shared observable text objects, every key referenced from XAML exists | **36/36 pass** (`dotnet test`) |
| Build | Release build of the app | **0 warnings, 0 errors** |
| CI | GitHub Actions on `windows-latest`: restore, build, test, upload results | see the badge above |
| End-to-end | PowerShell + UI Automation scripts driving the real window: start, countdown, skip, cancel-during-wait, wake by input, anti-mistouch cycle, single instance, timed-shutdown cancel, exit, unexpected interruption | 8 flows, all re-run after every change |
| Static checks | no absolute local paths / usernames / tokens in the repo; every user-facing string goes through the resource files (grep for CJK literals in `src` returns 0 outside comments) | clean |

### Project-specific evidence

The three red lines of the project, measured on the target machine:

| Property | How it was measured | Result |
|---|---|---|
| **Panel really off** | `GUID_CONSOLE_DISPLAY_STATE` power notification + visually confirmed dark panel with backlight off | dark in **2.5–3.4 s** (skip) / **2.9–3.7 s** (countdown) |
| **No freeze** | 1 s self-check log + 20 s heartbeat file + separate 1 s workload process (CPU spin 30 ms, ping, timestamp) | 10 min 12 s soak: 551 workload lines, max gap **1251 ms**; 16 min 7 s soak: 1134 lines, max gap 5016 ms (a `Test-Connection` hiccup, no minute-long hole); kernel log shows one `506 Idle Timeout` and one `507 Input`, **no CS entry, no `SC_MONITORPOWER` reason** |
| **One-shot wake** | real key press / real hotkey / injected mouse | panel on in **0.2 s**, session ends once, no re-darkening (verified in 30+ sessions) |
| No lock screen | no `LockWorkStation` call anywhere; during sessions `DelayLockInterval=0xFFFFFFFF` temporarily and restored afterwards; zero `Winlogon 811/812` lock notifications | passed (verified 2027-01-01) |
| Failure path | a helper program holds `ES_DISPLAY_REQUIRED` while a session starts | fails after **14 s**, settings restored, message names the likely culprit |

Historical experiments that ruled out the obvious routes (broadcast `SC_MONITORPOWER`, targeted `SC_MONITORPOWER`, DDC/CI, legacy IOCTL, CCD, `ES_AWAYMODE_REQUIRED`) are documented with numbers, event-log excerpts and the BSOD parameters in [`docs/self-test-report.md`](docs/self-test-report.md).

## Repository layout

```
src/Lidless/            Avalonia app (UI, state machine, platform layer)
  Core/                 session state machine, settings, logging, localization
  Platform/             Windows / macOS / Linux / simulated implementations
  Ui/                   windows, view models, styles
tests/Lidless.Tests/    xUnit tests
docs/                   self-test report, engine decision log, requirements, verification steps, screenshots
.github/workflows/      CI
```

More screenshots:

![Countdown](docs/screenshots/countdown-zh.png)
![Chinese UI](docs/screenshots/main-zh.png)
![Anti-mistouch hint](docs/screenshots/overlay-zh.png)

## License

MIT — see [LICENSE](LICENSE).
