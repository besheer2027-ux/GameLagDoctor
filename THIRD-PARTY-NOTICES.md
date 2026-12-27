# Third-party notices

GameLagDoctor is MIT licensed (see `LICENSE`). It ships no third-party code of
its own apart from the components below. Every one of them is used as published,
unmodified, under its own licence.

## PresentMon 2.6.1

- What it is: Intel's console frame-capture tool. It is the only source of the
  frame rate and frametime numbers in the Live Monitor and the overlay.
- How it ships: as a separate program, `PresentMon.exe`, beside the app. It is
  never linked into GameLagDoctor, and it is started as its own process.
- Licence: MIT. The full text ships beside it as `LICENSE-PresentMon.txt`.
- Source: https://github.com/GameTechDev/PresentMon
- Integrity: the app checks the file's Authenticode signature before starting it.

## .NET 10 and Windows Forms

- What it is: the runtime and the UI framework the app is built with.
- How it ships: inside the self-contained build as published by the .NET SDK.
  Nothing is downloaded at install time or at run time.
- Licence: MIT, Copyright (c) .NET Foundation and Contributors.
- Source: https://github.com/dotnet/runtime and https://github.com/dotnet/winforms

## Windows APIs

The app calls documented Windows APIs directly (performance counters, ETW,
power schemes, process and registry APIs, user32 drawing and hotkeys). No driver
is installed, nothing is injected into another process, and no kernel component
ships with the app.

## Fonts and images

The interface uses Segoe UI, which ships with Windows. The application icon and
the WhatsApp glyph are part of this repository and covered by its licence.
