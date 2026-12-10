# WinMira: a small Miracast receiver for Windows

Cast your Android phone or another Windows PC to your computer.
An alternative to the Windows "Wireless Display" app. Design somewhat inspired by almost 20 year old software :p

This is a somewhat gimmicky app that exists with the sole purpose of using the Miracast
capabilities built into Windows to avoid using the default UWP app, since I couldn't
get it to work on my system.
Yes it's vibecoded; the app purpose was too specific, unfortunately. I understand if you are against it, so
if that's the case I recommend [ImmersiveMiracast](https://github.com/shadow578/ImmersiveMiracast) by shadow578,
although it's archived and it probably won't work with Android.

The app is meant to be as light as possible. Release includes portable and installer.

## Features

- Custom PC name
- Mute option
- Automatically accept connections, PIN to accept, or manual accept, also ability to block devices.
- Lives in the tray with minimal resource impact

## Requirements

64-bit Windows 10 version 2004 or newer (includes .NET Framework 4.8), and Wi-Fi that supports Miracast.

## Build

No SDK or Visual Studio needed, Windows already has the compiler:

```
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe WinMira.csproj
```

`WinMira.exe` is created next to the project.

## Use

Run WinMira, then on your phone / PC pick Cast or Screen mirroring,
and choose your PC. Settings are in the tray icon menu.

## License

GPL-3.0-or-later, see [LICENSE](LICENSE). Copyright (C) 2026 AldoTN.