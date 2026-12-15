# Server Info Overhaul

A Space Engineers client plugin for [Pulsar](https://github.com/SpaceGT/Pulsar): a task manager style monitor for how your game and the server are running.

Press **[ and ] at the same time** to open it, and Esc (or the X) to close it. On the left is every stat with its current value and a small chart of the last 2 minutes. Click one to see it large on the right, with its average, 1% low (for FPS and sim speeds) or 99th percentile, min and max over the time shown. Hold the mouse over the chart to read the value at any moment.

History is recorded in the background from the moment the game starts, so it's there when you open the monitor. The game keeps running underneath.

## Stats

| Group | Stat | Column | Notes |
|---|---|---|---|
| Performance | FPS | `fps` | |
| | Frame time | `frame_ms` | Average time per frame |
| | Slowest frame | `worst_frame_ms` | Slowest frame of the last second: the stutters |
| | Client sim speed | `client_sim` | 1.00 is full speed |
| | CPU load, Thread load | `cpu_load`, `thread_load` | The game's own figures, in % |
| | Render CPU load, GPU load | `render_cpu`, `gpu_load` | The game's own figures, in % |
| Server | Server sim speed | `server_sim` | Joined to a server only |
| | Ping | `ping` | Joined to a server only |
| | Players online | `players` | Including you |
| | PCU in world | `pcu` | |
| Network | Download, Upload | `net_in`, `net_out` | KB/s, multiplayer only |
| Game process | Managed memory, Process memory | `managed_mb`, `process_mb` | MB |
| | Full GCs per minute | `full_gcs` | Each one can be a short freeze |
| World | Grids, Blocks, Characters, Floating objects | `grids`, `blocks`, `characters`, `floating` | Counted every 5 seconds |

Every value is read from your own game's memory. The plugin sends nothing to the server and asks it for nothing: the server sim speed and ping are values your game already receives.

FPS and the sim speeds are read directly. The others are looked up by name, because they are less certain to stay the same across game updates. If one isn't found, that stat shows as "not available in this game version" (and the game log says so), and everything else still works. The world counts can be turned off in the settings, for very big worlds.

## Pin, Log and Export

Each stat in the list has two boxes:

- **Pin** shows the stat in a small box in a corner of the screen (value and the last minute as a small chart), for keeping an eye on it while you play. The box hides while the monitor is open and, by default, while the HUD is hidden.
- **Log** picks the stat for the log file and for **Export ticked**.

At the top of the monitor:

- **1 min … 60 min / All**: how much history the charts, the numbers and the exports cover.
- **Log file: on/off**: the same as the "Save a log" setting.
- **Export ticked** / **Export all**: writes the time shown to a CSV file, for the ticked stats or for every stat. A message says where the file went.

## Settings

Plugins menu → Server Info Overhaul:

- [ and ] together (on), or another key of your choice, to open or close the monitor. Both are ignored while you type in the chat or a text box.
- History, 1 to 120 minutes (60).
- Size, 0.5 to 2 (1): text size. The config file accepts more than 2 if you edit it by hand, but the text can then get too big to fit; the file has a note saying so.
- Count world objects (on).
- Show pinned stats (on), which corner (top right), hide them with the HUD (on).
- Save a log (off), keep logs for 1 to 30 days (7), and "Where are the logs?".

The stats you pin and tick, the selected stat and the time range are saved in the same config file, `%AppData%\SpaceEngineers\Storage\ServerInfoOverhaul.cfg`.

## Files

Logs and exports go in `%AppData%\SpaceEngineers\Storage\ServerInfoOverhaul\` (under Proton, the same folder inside the game's prefix).

- **Log file** (when "Save a log" is on): `ServerInfoOverhaul_<date>_<time>.csv`, one line per second with the average of each ticked stat over that second, plus a line when a world is loaded or left. Times are local, in the same format as the game's log (`2026-12-15 20:41:07`), so the two can be matched up. Ticking or unticking a stat starts a new file, since the columns change.
- **Exports**: `Exports\Export_<date>_<time>.csv`, the same format, for the time shown in the monitor.
- **Cleanup:** when the game starts, log files older than the "Keep logs for" setting are deleted. Only this plugin's own log files (`ServerInfoOverhaul_*.csv` in that folder) are ever deleted. Exports are never deleted.

Example:

```
time,fps,frame_ms,client_sim,server_sim,ping,note
2026-12-15 20:41:06,,,,,,"World loaded: Alpha (joined a server)"
2026-12-15 20:41:07,58,17.2,0.98,0.71,42,
2026-12-15 20:41:08,61,16.4,1.00,0.69,41,
```

An empty cell means there was no value that second (not in a world, not on a server).

## Status

New, not tested in game yet. Built for Pulsar's Interim (.NET 10) and Legacy (.NET Framework 4.8) runtimes.

## How it works

- No game code is patched. The plugin has no Harmony patches at all.
- `Stats/History.cs` samples every stat four times a second on the main thread, from `Plugin.Update`, and stamps each sample with `DateTime.Now`. A new world clears the per-world stats and leaves a marker on the charts. If the computer's clock is set back, the history moves back with it.
- `Stats/StatCatalog.cs` lists the stats; `Stats/Reflect.cs` does the by-name lookups (read-only, fixed names).
- `Ui/MonitorScreen.cs` is an ordinary game screen: it takes the mouse, and Esc closes it the game's own way. It draws plain rectangles and text with `MyGuiManager` and matches clicks against what it drew.
- `Ui/PinOverlay.cs` is a top-most debug screen that never takes focus or input, like the one the FPS Counter plugin uses.
- `Logging/PerfLog.cs` writes the log file; `Logging/Exporter.cs` writes exports.

## Building

Set the `Bin64` path to your game's Bin64 folder in `Directory.Build.props` (or a `Directory.Build.props.user` next to it), then build `ServerInfoOverhaul.sln`. If you also set `Pulsar`, the build copies the plugin into Pulsar's `Local` folder.

## License

MIT, see [LICENSE](LICENSE).
