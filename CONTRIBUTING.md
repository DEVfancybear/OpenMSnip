# Contributing

Rules for the code are in [AGENTS.md](AGENTS.md). What people see when they use the program is in the [README](README.md).

## Build

Needs Windows 10 (19041) or later and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```powershell
dotnet run --project src/OpenMSnip.Desktop
```

The program that people download is compiled ahead of time ([Native AOT](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)). That also needs the C++ build tools of Visual Studio with a Windows SDK:

```powershell
pwsh scripts/package.ps1
```

This writes `artifacts/OpenMSnip.exe` and `artifacts/OpenMSnip-<version>-win-x64.zip`, the package for updates.

| Folder | Contents |
| --- | --- |
| `src/OpenMSnip.Core` | Algorithms, settings and texts. No windows. |
| `src/OpenMSnip` | The application: windows, features, Windows API calls. |
| `src/OpenMSnip.Desktop` | The executable. |
| `tests/OpenMSnip.Tests` | A small test program. |

## Tests

```powershell
dotnet run --project tests/OpenMSnip.Tests
dotnet run --project tests/OpenMSnip.Tests -- "ui settings" --out screens
dotnet run --project tests/OpenMSnip.Tests -- --live
```

The first line runs everything that works without a screen; `scripts/test.ps1` runs the same in several parts at once. A name filter works with all of them, and `--out` keeps pictures of the windows.

`--live` uses the real desktop for some minutes: it opens a window of its own, captures, records, scrolls, pins and translates in it, and drags files to and from a small helper window. It waits until nobody uses mouse and keyboard, moves the mouse, sends a few English sentences to Google, listens to the microphone for two seconds without keeping the sound, and puts the clipboard back at the end. Start it from an ordinary terminal: inside an app from the Store, Windows does not see what the tests put into the Start menu, and that test is skipped.

Every push is built and tested on GitHub, once as usual and once as native code.

## Pictures

The icon is drawn by `src/OpenMSnip/App/AppIcon.cs`. After a change there, write the files again:

```powershell
dotnet run --project tests/OpenMSnip.Tests -- --icon src/OpenMSnip.Desktop/app.ico
dotnet run --project tests/OpenMSnip.Tests -- "ui toolbar" --out screens
dotnet run --project tests/OpenMSnip.Tests -- --preview screens/toolbar-large.png docs
```

The last line writes `docs/icon.png` and `docs/social-preview.png`, the picture for links to the project (Settings > General > Social preview on GitHub).

## Publish a release

1. Raise `Version` in `Directory.Build.props` and add a section with the same number to `CHANGELOG.md`.
2. Push a tag with that number, for example `v0.3.4`.

GitHub then builds the native program, runs the tests with it and publishes both files with the section as release notes.
