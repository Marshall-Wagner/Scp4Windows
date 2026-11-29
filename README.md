# Scp4Windows 2.0

Use PlayStation controllers on Windows 10/11 as if they were Xbox 360 controllers. Games that support Xbox
controllers (XInput) then work with your DualShock 4, DualSense or DualShock 3, with no per-game setup.

Scp4Windows reads the controller directly and feeds a virtual Xbox 360 controller through the ViGEmBus driver.
Rumble goes back to the controller, and with HidHide installed the PlayStation controller is hidden from games
while Scp4Windows runs, so they don't see every controller twice.

![The Controllers page: a connected DualShock 4, a live drawing of the controller showing what you press, and timing tiles underneath](docs/controllers.png)

## Why Scp4Windows exists

On Windows 11 25H2 and 26H2, DS4Windows and the old PS3 tool ScpToolkit often didn't start when Windows started,
so the controller didn't work in games until the tool was opened by hand. Voicemeeter Banana had the same
problem. Scp4Windows was written to fix that. It starts reliably when you sign in, without a UAC prompt, waits
for the controller drivers and Bluetooth to be ready instead of giving up, and keeps running in the tray. See
[Start with Windows](#start-with-windows) for how it does that.

It also covers PS3, PS4 and PS5 controllers in one tool. ScpToolkit, the usual choice for PS3 controllers, has
been abandoned since 2016.

The name comes from nefarius' ScpToolkit, the classic tool for PS3 controllers on Windows. This is a separate
project, though. It doesn't contain or install the old SCP drivers and isn't affiliated with nefarius or Sony;
it builds on nefarius' current drivers (ViGEmBus, HidHide, DsHidMini) instead.

## Not needed on Linux

Scp4Windows is only for Windows. On Linux these controllers work without extra tools, because the kernel has
drivers for them built in:

- DualShock 3: `hid-sony`.
- DualShock 4: `hid-playstation` on kernel 6.2 and later, `hid-sony` on older kernels.
- DualSense: `hid-playstation`, on kernel 5.12 and later.

Plug the controller in or pair it over Bluetooth, and games that use SDL or Steam Input can use it directly. A
DualShock 3 needs to be plugged in by USB once before it can pair over Bluetooth.

## Supported controllers

| Controller | USB | Bluetooth | Notes |
|---|---|---|---|
| DualShock 4 v1 (CUH-ZCT1) / v2 (CUH-ZCT2) | Yes | Yes | The Sony USB wireless adapter works too |
| DualSense (PS5) | Yes | Yes | Player lights follow the Xbox player number |
| DualSense Edge | Yes | Yes | Back buttons not mapped yet |
| DualShock 3 / SIXAXIS | Yes | Yes | Needs DsHidMini in SXS mode (and BthPS3 for Bluetooth) |

Windows' built-in driver can't start a DualShock 3, so it always needs DsHidMini.

## What you need

1. Windows 10 or 11, 64-bit.
2. The .NET 10 Desktop Runtime (you already have it if the .NET 10 SDK is installed).
3. ViGEmBus 1.22, the virtual Xbox 360 controller driver. Required.
   <https://github.com/nefarius/ViGEmBus/releases>
4. HidHide, recommended so games only see the Xbox controller.
   <https://github.com/nefarius/HidHide/releases>
5. For a DualShock 3 only: DsHidMini (set "HID Device Mode" to SXS in its config tool) and, for Bluetooth,
   BthPS3. <https://github.com/nefarius/DsHidMini/releases> and <https://github.com/nefarius/BthPS3/releases>

### Before the first run: remove the old tools

Only one program should translate a controller at a time, or games see two Xbox controllers that both move.
Scp4Windows shows a red warning when it spots one of these running.

- DS4Windows: close it and turn off its "Run at Windows startup" option, or uninstall it.
- ScpToolkit (`ScpTrayApp`, `ScpService`): uninstall it. It has been abandoned since 2016, replaces drivers, and
  conflicts with DsHidMini.
- Steam: for games you start from Steam, either let Steam Input handle the PlayStation controller or use
  Scp4Windows, not both. With HidHide on, Steam can't see the PlayStation controller while Scp4Windows runs.

## Build and run

```
dotnet build Scp4Windows.sln -c Release
src\Scp4Windows\bin\Release\net10.0-windows\Scp4Windows.exe
```

Run the tests:

```
dotnet test Scp4Windows.sln
```

A single-file build that's easy to copy somewhere permanent (for example `C:\Tools\Scp4Windows`):

```
dotnet publish src\Scp4Windows\Scp4Windows.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

If you move the exe after turning on "Start with Windows", turn that option off and on again so the startup
task points at the new location. Scp4Windows tells you when it doesn't match.

## Using it

- Connect the controller by USB, or pair it over Bluetooth: hold PS + Share (DS4) or PS + Create (DualSense)
  until the light flashes, then add it in Settings > Bluetooth & devices.
- Scp4Windows picks it up within a second or two and shows it in the list. The lightbar turns the color of its
  player number.
- The bottom of the controller panel shows live input and the report rate, so you can check everything works
  without starting a game. "Test rumble" buzzes the selected controller.
- Underneath are three timing tiles. "Time between updates" is how often the controller reports, about every
  4 ms over USB. "Delay added by Scp4Windows" is the time between receiving an update and passing it to the
  virtual Xbox controller. It's well under a millisecond and appears once you move something. "Gaps over 20 ms"
  counts the pauses in the last minute that would feel like stutter. They're also written to the log.
- Closing the window keeps Scp4Windows running in the system tray. Use "Exit Scp4Windows" or the tray menu to quit.

Button layout: Cross = A, Circle = B, Square = X, Triangle = Y, L1/R1 = bumpers, L2/R2 = triggers,
L3/R3 = stick clicks, Share/Create = Back, Options = Start, PS = Guide. The touchpad click can be set to Back,
Guide, or nothing.

Settings are saved to `%AppData%\Scp4Windows\settings.json`. They cover stick and trigger deadzones, rumble
strength, lightbar brightness, player colors, touchpad click, HidHide on/off, the Bluetooth power-off shortcut
that turns a controller off when you hold PS + Options for 3 seconds, start with Windows, start minimized, color
mode, background and window style.

![The Settings page: presets at the top, then deadzone, rumble and lightbar sliders](docs/settings.png)

### Presets

Settings > Presets saves the current look and controller settings under a name: color mode and background, plus
deadzones, rumble, lightbar brightness, player colors and touchpad click. "Apply" switches back to it later, and the
preset matching your current settings is marked "In use". Saving with an existing name updates that preset, and
deleting one takes two clicks. Windows options such as start with Windows and HidHide, and the window style,
aren't part of a preset, so applying one never changes system settings or restarts Scp4Windows. The classic
window has the same presets in its bottom bar.

### Backgrounds

The modern window can show a moving background, chosen under Settings > Appearance > Background:

- PS3 waves: four see-through sheets that fold over and catch the light where you see them edge-on, with tiny
  sparkles riding on them.
- PSP waves: one soft wave with a bright top edge, rising and falling as it drifts across.
- Line waves: ribbons of fine lines with sparkles.
- Silk: one wide glossy wave.
- Aurora: glowing curtains, with stars in dark mode.
- Particles: drifting lights.

The PS3 and line waves warm up each time the window opens, like a PS3 starting: for a few seconds the waves are
disjointed, scattered and running every which way, then they come together into one calm flow.

The color can change every month, as on the consoles' menus. It can also follow player 1's lightbar or the
Windows accent color, or be any color you pick. Dark mode uses deep shades and light mode pastel ones.

Background motion has three choices. "Always moving" keeps it moving while you use other apps too, "Only while
Scp4Windows is active" pauses it when you switch away, and "Off" shows a still picture. Until you choose, it
follows the Animation effects switch in Windows, under Settings > Accessibility > Visual effects: moving if that's
on, still if it's off. Even when always moving, it holds still whenever nobody can see it: Scp4Windows in the
tray, the window you're using completely covering it, or a full-screen game, video or presentation running.

The waves are plotted straight into a bitmap rather than drawn as WPF shapes, and the soft PS3 and PSP sheets are
drawn at half resolution. That keeps a moving background at a few percent of one CPU core.

### Window style

- Modern, the default: a Windows 11 look that follows your light/dark setting, or pick one under Settings >
  Appearance > Color mode. A sidebar switches between Controllers, Settings and Log, and the Controllers page
  shows a card per controller and a live drawing of what you press.
- Classic: the original compact window with everything on one screen.

To switch, go to Settings > Appearance > Window style in the modern window, or Window style in the classic one,
then click "Restart now". Your controllers pause for about a second while Scp4Windows restarts.

### Command line

| Argument | Effect |
|---|---|
| `--minimized` | Start in the tray (used by the startup task) |
| `--exit` | Tell a running Scp4Windows to shut down cleanly |

## Start with Windows

This is the problem Scp4Windows was made for. Controller tools (DS4Windows, ScpToolkit) and apps like
Voicemeeter often fail to start automatically on recent Windows 11 builds (25H2 and 26H2). The usual causes:

1. The app asks for admin rights. Windows silently skips such apps in the Run key and the Startup folder,
   because it won't show a UAC prompt during sign-in.
2. It starts before its driver or Bluetooth is ready, fails once, and gives up.
3. Task Scheduler's defaults: below-normal priority (input lag), stopping when the laptop goes on battery,
   and a 72-hour run limit.
4. The entry gets switched off on the Startup apps settings page.

What Scp4Windows does instead:

- It never requires admin rights (`asInvoker` manifest).
- "Start with Windows" creates a Task Scheduler logon task with an 8-second delay, normal priority, no battery
  conditions and no time limit. It only runs with admin rights if your HidHide version requires that, and even
  then there's no UAC prompt at sign-in.
- If ViGEmBus or a controller isn't ready yet, it keeps retrying in the background instead of failing.
- It opts out of the Windows 11 "efficiency mode", so sitting in the tray doesn't add input lag.

To remove the task by hand: `schtasks /Delete /TN Scp4Windows /F`

## HidHide behavior

While Scp4Windows runs, it adds connected controllers to HidHide's blocked list and itself to the allowed list,
so games only see the virtual Xbox controller. Everything it added is removed again when it exits. If Scp4Windows
crashes, the next start cleans up what the previous run left (tracked in `%AppData%\Scp4Windows\hidhide-state.json`).
Entries you added yourself in the HidHide Configuration Client are never touched.

## Troubleshooting

The log is in `%AppData%\Scp4Windows\scp4windows.log` ("Open log folder" in the app).

| Problem | What to check |
|---|---|
| Controller not listed | Look for the log line `cannot open controller`. Another app may have the controller to itself; close DS4Windows or ScpToolkit. |
| Game sees two controllers / double input | Check the red warning line and close the other tool. Turn on HidHide hiding. |
| Bluetooth controller lags | Check the timing tiles: "gaps over 20 ms" above 0 means dropouts. Move closer to the adapter, away from USB 3 ports and Wi-Fi routers. |
| DualShock 3 not working | Install DsHidMini and set the mode to SXS; the log says when it's in another mode. |
| "ViGEmBus driver not found" | Install ViGEmBus 1.22 and restart Windows. |

## Project layout

```
src/Scp4Windows/
  Hid/           Windows HID access (overlapped I/O), device enumeration, HidHide control, Bluetooth disconnect
  Controllers/   DualShock 3/4 and DualSense report formats, CRC-32 for Bluetooth
  Emulation/     PlayStation to Xbox 360 mapping, ViGEm virtual controller
  Core/          AppHost (everything except drawing), controller sessions, manager, settings, presets,
                 timing, autostart, logging
  UI/            Classic window (WinForms), tray icon, app icon, shared window messages
  UI/Modern/     Modern window (WPF, Windows 11 theme), live input drawing, animated backgrounds, settings cards
tests/Scp4Windows.Tests/   Report decoding, mapping, CRC, autostart task, HidHide list format, timing, presets, icon
docs/                      Screenshots for this README
```

## Not done yet

Touchpad as mouse, gyro aiming, per-game profiles, button remapping, DualSense adaptive triggers and haptics,
DualSense Edge back buttons, and merging a controller connected by USB and Bluetooth at the same time.

## License

MIT. See [LICENSE](LICENSE).
