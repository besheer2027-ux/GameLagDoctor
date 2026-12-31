# GameLagDoctor — native C++ build

A second implementation of GameLagDoctor in C++17 on the Windows SDK, with a Win32 window and a
Direct2D / DirectWrite renderer. No .NET runtime, no Electron, no web view: one self-contained
`GameLagDoctor.exe` plus `PresentMon.exe` beside it.

The C# build keeps shipping from its own branch. This branch is the native version, built on
`main`, and it does not touch the C# sources.

## What works in this milestone

| Area | State |
| --- | --- |
| Window, custom-drawn flat card UI, dark / light / comfort palettes | Done |
| Sidebar navigation across all nine pages | Done |
| English and Egyptian Arabic, with right-to-left layout through DirectWrite | Done |
| Preferences in `HKCU\Software\GameLagDoctor` (`Language`, `Theme`, window geometry, last page) | Done |
| Live monitor: frame rate, 1% low, 0.1% low, average and worst frame time, frametime chart | Done, through the bundled PresentMon |
| Overview: processor, memory, process count, PresentMon presence, display refresh | Done |
| Device details, diagnostics, game performance, profiles, network, AI assistant, security | Not ported yet — each page says so instead of pretending |
| Overlay, background watcher, journal restore, auto-apply, installer | Not ported yet |

## The design rule this build follows

Every call that can block runs on a worker thread, never on the thread that draws the window:

- one worker thread owns process, window, display and registry work;
- the capture runs on its own thread reading PresentMon's output;
- results are published under a lock and the window is invalidated, never waited on;
- a click does nothing but change state and repaint.

Running applications are collected with **one** `EnumWindows` pass and one
`QueryFullProcessImageNameW` per window that survives the filter. The C# build asked Windows for
`MainWindowHandle` once per process, which walks the system window list once per process; that is
the call that stalled the whole machine for a second or two when a list was being filled. It does
not exist here.

## Build

```powershell
cmake -S native -B build/native -A x64 -DCMAKE_BUILD_TYPE=Release
cmake --build build/native --config Release
```

The build copies `tools/presentmon/PresentMon.exe` beside the executable. The app requests
administrator rights through its manifest, because the diagnostics it will grow need them.

CI: `.github/workflows/native-cpp.yml` builds on `windows-latest` for every push to this branch
and uploads `GameLagDoctor-native-win64.zip`.

## Running the live page without a game

```powershell
GameLagDoctor.exe --demo
```

`--demo` feeds generated frame times into the same statistics path the real capture uses, so the
page can be checked on a machine with no game running. The page says it is in self-test mode when
it is.

## Layout

```
native/
  CMakeLists.txt
  resources/       manifest (administrator, per-monitor DPI) and version resource
  src/main.cpp     entry point, single instance
  src/app.cpp      window, layout, message handling
  src/pages.cpp    what each page draws and which parts are clickable
  src/ui.cpp       Direct2D / DirectWrite surface, cards, buttons, icons, hit testing
  src/frames.cpp   PresentMon capture and the frame statistics
  src/sysinfo.cpp  system sample, display refresh, single-pass running-app list
  src/jobs.cpp     the worker thread
  src/settings.cpp per-user preferences
  src/strings.cpp  English and Egyptian Arabic text
```
