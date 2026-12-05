# Regurgit8's Process Watchdog

A small Windows desktop app that watches one or more executables and relaunches them if they exit. Settings are saved next to the program so you can copy a single `.exe` around without installing a runtime.

Built as a Native AOT Win32 app (no WinForms/WPF). Target: **Windows x64**, **.NET 9**.

## Features

- Watch a list of `.exe` files by full path
- **Monitor LAN ports** (`ip:port`, local or on any other box) and run a trigger script once when a port goes closed → open
- Configurable check interval (1–3600 seconds, default 5)
- Optional `.bat` / `.cmd` launch script per executable (useful when a program must be started with extra setup)
- Activity log of start, pause, and relaunch events (each entry includes the date and time)
- A status line for **every** watched executable on **every** check cycle, showing executable name, PID, start time, and run time
- Optional `log.txt` that records every action in the same folder as the executable (on by default, toggle with the **Write log.txt** checkbox)
- "Still running" heartbeat verification written to the activity log and `log.txt` (configurable period in minutes, default 60)
- Optional system tray icon (enable with the **System tray** checkbox): right-click (or left-click) for **Open**, **Start watchdog**, **Stop watchdog**, **Open log.txt**, and **Exit**; double-click the icon to open the window
- Optional "minimize to tray on close" behavior (enable with the **Minimize on close** checkbox)
- Auto-start monitoring on launch if a saved list exists
- Settings persisted in `watchdog.cfg` beside the executable

## Requirements

- Windows 10/11 x64

To **run** a published build, you only need the `ProcessWatchdog.exe` file. No .NET runtime on the target machine.

To **build**:

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- Visual Studio 2022 C++ toolchain (Native AOT linker)

Install those with:

```bat
install-prerequisites.bat
```

Then open a **new** terminal and compile:

```bat
compile.bat
```

The native executable is written to `publish\ProcessWatchdog.exe`.

You can also publish manually:

```bat
dotnet publish -c Release -r win-x64 -o publish
```

## Usage

1. Run `ProcessWatchdog.exe`.
2. Click **Add...** and choose an executable to watch.
3. Optionally select that row and click **Set launch script...** to attach a `.bat` or `.cmd` that should start it.
4. Type `ip:port` into **New port (IP:Port)** and click **Add port** to watch a port (this machine or another LAN box); select it and click **Set port script...** to attach the script its opening should start.
5. Set **Check every** (seconds).
6. Set **Verify running every** (minutes, default 60). This is how often the app logs that it is still running.
7. Leave **Write log.txt** checked to record every activity entry to `log.txt` beside the executable.
8. Click **Start**.

While monitoring, the interval and list cannot be edited. **Stop** pauses watching (status shows **Paused**). Closing the window saves the config.


## System tray

The system tray icon is off by default. Check the **System tray** checkbox in the GUI to create the icon (uncheck it to remove it again).

Right-click (or single-click) the icon for a menu:

- **Open** — show (or restore) the main GUI window
- **Start watchdog** — begin monitoring from the tray
- **Stop watchdog** — pause monitoring from the tray
- **Open log.txt** — open `log.txt` (next to the executable) in Notepad
- **Exit** — quit the application

The item for the action that cannot currently be performed (Start while running / Stop while paused) is greyed out. Double-click the icon to open the window. If Explorer restarts, the icon re-registers itself automatically.

With the **Minimize on close** checkbox enabled (only available while the tray icon is on), closing the main window hides the app to the tray instead of quitting it; use **Open** or a double-click to bring it back. Closing the window while that option is off (or choosing **Exit**) quits the app and removes the icon.

If the watched list is not empty when the app starts, monitoring begins automatically.

Relaunch behavior:

- If a launch script is set and the file exists, that script is started (working directory = script folder).
- Otherwise the watched `.exe` is started (working directory = exe folder).
- A process counts as running only if its **full path** matches the watched file, not just the process name.

Monitoring cycle:

- The process list is re-enumerated from scratch on **every** cycle: fresh `Process` objects, fresh PIDs and start times, and every handle opened during the cycle is closed again at the end of it. Nothing is cached between checks, so a process that exits is noticed on the very next cycle and a recycled PID can never be mistaken for the old process.
- Each watched executable is identified in the log once per cycle by executable name, PID, start time, and run time:

```
2026-10-19 19:10:18  Running  App.exe | PID 35604 | start time 2026-10-19 19:10:16 | run time 00:00:02
2026-10-19 19:10:22  Not running  App.exe | PID n/a | start time n/a | run time n/a
```

- A `Not running` line is followed by a relaunch attempt when the watched file exists.
- Because a line is written every cycle, a short **Check every** interval makes `log.txt` grow quickly — uncheck **Write log.txt** to keep only the on-screen activity log.

## Port monitoring

Besides executables, the watchdog can watch **TCP ports** on this machine or on any other LAN box (any address reachable over the local network, e.g. `10.20.30.40:8080`). A port is "open" when something is listening on it, i.e. a TCP connect to it succeeds.

- Type the port as `ip:port` into the **New port (IP:Port)** box and click **Add port** to start watching it.
- Select a row in the **Monitored ports** list and click **Set port script...** to attach the `.bat` / `.cmd` / `.exe` that the port should start.
- **Remove port** drops the selected row.
- The row caption shows the live state, `10.20.30.40:8080  (open)  [script: ...\start.cmd]`, and refreshes whenever a transition is noticed.

Behavior:

- When a port transitions **closed → open**, its trigger script is started **once**, on **this** machine — a port opening on another LAN box only decides *when* the local script runs. Nothing about the launch is attempted on the remote box.
- The trigger is rearmed as soon as the port goes **open → closed**, so a port that goes down and back up fires again. While the port stays open the script is not started a second time.
- Ports with no trigger script only report the transition in the activity log.
- Every cycle advances one non-blocking probe step per port; the check never blocks the UI. A connect that has not won within 2 seconds means nobody is listening, so a closed port is reported about one cycle after it was probed.
- Each transition is logged once:

```
2026-12-04 14:51:56  Port 127.0.0.1:5999 is open.
2026-12-04 14:51:56  Port 127.0.0.1:5999 opened: started trigger.cmd
2026-12-04 14:52:08  Port 127.0.0.1:5999 is closed.
2026-12-04 14:52:20  Port 127.0.0.1:5999 is open.
2026-12-04 14:52:20  Port 127.0.0.1:5999 opened: started trigger.cmd
```

Ports are watched on the same schedule as executables: **Start**/**Stop** the watchdog drives both, and both are restored from `watchdog.cfg` on launch (monitoring then auto-starts).

## Configuration file

`watchdog.cfg` is created in the same folder as the executable. Format:

```
interval=5
logfile=true
heartbeat=60
tray=false
trayminimize=false
C:\Path\To\App.exe
C:\Path\To\Other.exe|C:\Path\To\start.bat
port=127.0.0.1|5000
port=10.20.30.40|8080|C:\Path\To\start.cmd
```

- `interval=` check period in seconds
- `logfile=` whether actions are written to `log.txt` (`true`/`false`, default `true`)
- `heartbeat=` how often (in minutes) the app logs that it is still running (default `60`)
- `tray=` whether the system tray icon is enabled (`true`/`false`, default `false`)
- `trayminimize=` whether closing the window minimizes to the tray (`true`/`false`, default `false`)
- One watched executable per line
- Optional `|` then a launch script path
- `port=` lines, `ip|port` and an optional second `|` then the trigger script started when the port opens
- Blank lines and `#` comments are ignored on load

`log.txt` is written to the same folder and uses the same lines as the activity log, for example:

```
2026-09-12 10:00:00  Regurgit8's Process Watchdog started.
2026-09-12 10:00:00  Heartbeat: Regurgit8's Process Watchdog is still running.
2026-09-12 10:00:02  Monitoring started.
2026-09-12 10:00:02  Running  App.exe | PID 4711 | start time 2026-09-12 09:58:31 | run time 00:01:31
2026-09-12 10:00:07  Running  App.exe | PID 4711 | start time 2026-09-12 09:58:31 | run time 00:01:36
2026-09-12 11:00:00  Heartbeat: Regurgit8's Process Watchdog is still running.
```

## Project layout

| File | Purpose |
|------|---------|
| `Program.cs` | UI, monitoring, port probes, config |
| `ProcessWatchdog.csproj` | Native AOT / win-x64 publish settings |
| `compile.bat` | Restore + publish to `publish\` |
| `install-prerequisites.bat` | Install SDK and VS Build Tools via winget |

## About

Regurgit8 is a retired geezer vibe-coding random applications in his limited spare time.

Enjoying this utility? If you find it useful, consider making a small donation to the Bitcoin Lightning Address below. Every contribution is appreciated and helps support continued development of something, if not this software. Thank you for your support!

exquisitemelody4087@getalby.com

