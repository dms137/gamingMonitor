# Architecture

```
src/
  Program.cs               entry point, single-instance mutex, toast routing, updater mode
  AppState.cs              AppState enum, StateSnapshot record
  Monitors/                activity sources + state machine
  Ui/                      tray icon, flyout, icon factory, Win32 interop
  Infrastructure/          settings, logging, toasts, power
  Updating/                version check, self-update applier
```

## State machine (`Monitors/ActivityEngine`)

A worker thread runs the check loop:

1. All monitors are polled **concurrently** (`Task.Run` + `WaitAll`) —
   each one blocks on hardware/counter sampling (~1s), so sequential
   polling would add up.
2. Every source has a hysteresis counter (`Monitors/MonitoredSource`):
   any positive sample resets it to 0, otherwise it climbs (clamped).
   A source counts as active until its counter passes its threshold.
3. The first truly-active source in priority order decides the state:
   gamepad and GPU map to `Gaming`, downloads map to `Downloading`,
   otherwise `Idle`.
4. `SetThreadExecutionState` is called **only on transitions**, never
   every cycle. The first cycle always reports, so startup shows the
   same state toast as any other transition. The API is per thread,
   so the worker also releases the requests itself when it stops.
5. `StateChanged` is raised on the worker thread; the tray marshals
   UI updates to the UI thread via `SynchronizationContext`.

Default timing: 10s base interval (≈12s effective with sampling),
gamepad exits after 30 quiet cycles (~6 min), GPU after 10 (~2 min),
downloads after 5 (~1 min). All tunable, see [Configuration](configuration.md).

Timers (AFK, shutdown grace and countdown) run on the monotonic
`Environment.TickCount64`, so clock changes and DST cannot shift them.
A monitor check that hangs past the 30s cycle timeout is never started
a second time in parallel; that source is skipped until it returns.

Every ~15 min the engine logs a `[Perf]` line (managed heap + working
set, `Debug` level) so memory growth can be eyeballed over long
sessions. Run with `--debug-logs` for per-cycle details.

`settings.json` is checked every cycle, but only re-read when its
write time or size differs from the last successful parse (inequality,
not "newer": a restored backup can carry an older timestamp). The stamp
is taken before reading and kept only after a clean parse, so a racing
or half-written save is retried next cycle.

The trigger reason (game name from metadata or a window title) is made
single-line and capped at 60 characters with an ellipsis; the tray
tooltip is also capped at its 127-character hard limit
(`NotifyIcon.Text` throws above it).

Unhandled exceptions are logged with a `[Crash]` tag (`Program.cs`).
On the UI thread the app logs and keeps running instead of showing the
WinForms crash dialog; power requests live on the engine thread anyway.
On other threads the process still terminates, but the reason is
flushed to the log first. Toast activation runs on a background thread
and has its own catch (`[Toast ERROR]`).

State toasts carry a fixed tag, so each new one replaces the previous
instead of piling up in the notification center.

Long absence (`AfkTimeoutMinutes`, default 2h) force-releases `Gaming`
back to `Idle`, even if the GPU still renders something. Input means
gamepad activity plus system-wide keyboard/mouse via `GetLastInputInfo`
(fail-open: a broken API never forces sleep). Downloads stay exempt —
an overnight Steam download is never killed by the AFK timer.

Optional shutdown after downloads (`ShutdownGraceMinutes`, default
Never): the `Downloading → Idle` transition arms a silent grace period.
A state change aborts it, and so does keyboard/mouse input seen in
two separate cycles: one stray event (mouse jitter, software that
injects input) no longer counts as the user coming back. Each input
hit is logged as `[Shutdown] Input during grace period (n/2)`.
Another app keeping the display on (`ES_DISPLAY_REQUIRED` in
`CallNtPowerInformation(SystemExecutionState)`, readable without admin)
in two cycles in a row aborts too: browsers, Discord and video players
hold it while a video plays and drop it on pause, so watching a video or
stream without touching anything counts as being there. Our own display
request is released outside `Gaming`, so in `Idle` the flag always
belongs to someone else. Logged as `[Shutdown] Another app keeps the
display on (n/2)`; if the state cannot be read this check is skipped
(fail-open). It also aborts the final countdown.
Surviving silence triggers a one-minute force toast with a countdown
that updates in place (no re-popup each cycle) and a Cancel button,
plus an always-on-top countdown window (`ShutdownCountdownForm`, shown
without taking focus, with a sound): toasts are held back silently by
Do Not Disturb, a window is not. Then `shutdown /s /t 5`. Cancel (toast
or window) also runs `shutdown /a` for safety. The app
itself never schedules anything with the OS before the final moment,
so killing it mid-countdown cancels everything implicitly.

Download episodes are logged for tuning the detector (no behavior
attached): `[DL Episode] Started` / `Ended` lines cover each stretch the
download source stays active, including ones masked by `Gaming`. The end
line gives the duration (exit hysteresis included), the approximate
bytes (I/O rate × time, disk and network together), the peak rate with
its process, how it relates to Gaming (started while Gaming / N min
after Gaming ended) and whether it ever showed as `Downloading`.

Adding a monitor = a class with `ActiveState` + `CheckActive()` +
`DescribeActive()` (`Monitors/IActivityMonitor`) plus one line
in the engine's source list. The loop itself never changes.

A monitor can also override `IsDefinitivelyInactive()` to skip the
grace period on a hard stop signal. GPU uses it: when the top consumer
process is gone and nothing replaced its load, the source drops out
on the next cycle instead of idling through hysteresis. PID reuse
safely falls back to normal hysteresis.

## Monitors

- **DualSenseMonitor** — raw HID input reports over Bluetooth/USB
  (HidSharp): sticks with dead zone, button bitmasks. Triggers, motion
  sensors and touchpad are ignored to avoid false positives.
- **XInputMonitor** — polls XInput slots for Xbox-compatible gamepads
  (buttons, triggers, sticks with dead zones). Degrades silently
  without `xinput1_4.dll`.
- **GpuMonitor** — one `PerformanceCounterCategory.ReadCategory()` per
  sample (a `PerformanceCounter` per instance re-read the whole category
  on every `NextValue()`: hundreds of instances, ~0.5 s CPU per cycle;
  now a few ms). Engines seen last cycle are measured against last
  cycle's raw sample, new ones get a 1 s window. Sums `GPU Engine/*/Utilization Percentage` across
  all engines. Works with any WDDM GPU (NVIDIA / AMD / Intel).
- **NetworkMonitor / ProcessMonitor** — per-process `IO Data Bytes/sec`
  for `steam` and `gamingservicesnet`. Counters are cached and cleaned
  up to avoid handle leaks.
- **GamepadMonitor** — generic `Windows.Gaming.Input` polling for any
  HID game controller not covered above (DualShock 4, Switch Pro,
  F710 in DirectInput mode, sticks). F710 in XInput mode is handled
  by `XInputMonitor` instead.

## UI (`Ui/`)

- **TrayApplicationContext** — notify icon (generated per-state icon
  with a Teams-like presence dot via `TrayIconFactory`), context menu,
  update orchestration, shutdown. No monitoring logic.
- **ShutdownCountdownForm** — always-on-top window for the final
  shutdown minute (countdown + Cancel), opened and closed by engine
  events; visible under Do Not Disturb, unlike toasts.
- **SettingsForm** — borderless dark flyout near the tray: live GPU
  load, state with trigger reason and duration, threshold slider,
  autostart toggle, version. Auto-closes on outside click
  (low-level mouse hook, `Deactivate` was unreliable).
- **NativeMethods** — all Win32 interop in one place (input idle time, XInput, rounded
  corners, mouse hook, icon handles).
- The app is `PerMonitorV2` DPI-aware (`ApplicationHighDpiMode`);
  layout scales via WinForms autoscaling, corner rounding re-applies
  on resize.

## Updating (`Updating/`)

- `UpdateChecker` queries `releases/latest` on startup (10s timeout,
  silent on failure) and compares tags to the stamped assembly version.
- The update toast's **Download and install** button downloads the
  release zip (streamed to `%TEMP%`), copies the running exe aside as
  an updater, and exits.
- `Updater` (`--apply-update` mode) waits for the main process,
  overwrites the exe and `assets/` **except `settings.json`**,
  restarts with `--updated <tag>` (shows an “Update installed” toast),
  and schedules temp cleanup. Every step is traced to
  `%TEMP%\GamingMonitor\update.log`.
- Downloaded zips carry no Mark-of-the-Web (`HttpClient` doesn't set
  it), so self-updated copies skip SmartScreen friction.
- A named mutex (`Local\GamingMonitor_SingleInstance`) prevents
  double launches.
