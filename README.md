# OpenMSnip

A screenshot tool for Windows: capture, draw, pin, scroll, record, read text and translate.

![The home window with a button for every function](docs/home.png)

OpenMSnip is an **unofficial port** of the macOS app [MSnip](https://github.com/xy-tuoren/MSnip) by xy-tuoren, rewritten in C# on
[AwAUI](https://github.com/AwAUI/AwAUI). It is not affiliated with or endorsed by the MSnip author.

## Install

Download **`OpenMSnip.exe`** from the [newest release](https://github.com/DEVfancybear/OpenMSnip/releases/latest), put it into a folder of your own and start it. That one file is the whole program. It needs Windows 10 (19041) or later, 64-bit, and neither .NET nor an installation.

The program is not signed, so Windows may warn before the first start ("More info", then "Run anyway").

The home window has a button for every function. When you close it, OpenMSnip stays next to the clock and the shortcuts keep working; a right click on that icon opens the menu, where you can also quit.

## What it does

![The capture screen with marks and the tool bar](docs/capture.png)

- **Capture**: a region, a window (also alone, without what covers it), the whole screen, the last region again, or after a countdown that can be moved, ended early or cancelled. Magnifier with color values, distances, and links and codes below the pointer.
- **Draw**: rectangle, ellipse, arrow, line, pen, highlighter, text, numbered steps, mosaic, blur, spotlight and eraser, with undo. Marks can be chosen, moved and resized later. Rounded corners, shadow, gradient background, watermark. One button covers e-mail addresses, phone numbers, card numbers and keys; always check the result yourself.
- **Pin**: pictures, text and codes stay above other windows. Zoom, turn, crop, draw, select the text on them, drag them out as a file.
- **Scrolling screenshot**: joins a page while you scroll or scrolls by itself, down or sideways, and leaves out headers and footers that stay in place.
- **Recording**: a region or the whole screen as GIF or MP4 (H.264), with system sound, microphone, clicks and keys. Draw while it records. Cut, split, crop, change speed and size, or copy a single picture afterwards. A recording that was interrupted is offered again at the next start.
- **Text recognition**: with the engine built into Windows or a service of your choice. Paragraphs, tables, QR codes and bar codes; formulas become LaTeX through a language model.
- **Translation**: a region of the screen in place or next to its text, selected text, typed text, or replacing the selected text. Google, Microsoft, DeepL, OpenAI-compatible services, Anthropic, Gemini and others; language models can also improve and explain a text.
- **Bar above selected text**: copy, translate, search, open links and paths, pin, read aloud.
- **Shelf, history and collage**: keep pictures, files and text at the top edge of the screen, find recent screenshots, join several pictures into one.
- **Picture viewer and editor** for everything that was captured.
- **English and Vietnamese.** The settings can be exported to a file, without keys, accounts and folders.

| Default shortcut | Action |
| --- | --- |
| `Alt+A` | Capture |
| `Alt+S` | Full screen |
| `Alt+W` | Delayed capture |
| `Alt+F` | Scrolling screenshot |
| `Alt+R` | Record; again to finish |
| `Alt+T` | Pin the clipboard |
| `Alt+Q` | Shelf |
| `Alt+E` | Recognize text |
| `Alt+D` | Translate a region |
| `Alt+X` | Translate the selected text |
| `Alt+Shift+X` | Replace the selected text with its translation |

All of them can be changed under Settings > Shortcuts, which also finds shortcuts that another program uses and suggests free ones. A shortcut can be pressed twice (`Alt+A` twice), and `Ctrl`, `Alt` or `Shift` alone twice will do as well.

Inside a capture: `Enter` or `C` copies, `S` saves, `P` pins, `T` reads the text, `Y` translates, `L` scrolls, `V` records, `R A D W M` are drawing tools, `Ctrl+Z` undoes, `Esc` goes one step back.

## Command line and links

`OpenMSnip.exe --capture` starts a function, also when OpenMSnip is already running; the running copy then does it. `--enter=capture` means the same. The words are `capture`, `fullscreen`, `delay`, `repeat`, `longshot`, `record`, `ocr`, `silent-ocr`, `translate`, `text-translate`, `translate-replace`, `latex`, `pin`, `pins`, `shelf`, `history`, `collage` and `settings`. Anything else is ignored.

Links such as `openmsnip://capture` do the same for web pages and other programs. They are off until you turn them on under Settings > Shortcuts, and they reach only functions in which you choose the region yourself, and the windows of the shelf, the history, the collage and the settings.

## Limits

- Tested on one Windows 10 computer with one display. Several displays, and displays with different scaling, have only been tested with a simulated arrangement.
- Google translation has been tested with the real service. All other translation, recognition and formula services need an account and have been tested against simulated answers only.
- System sound and microphone are mixed into one track.
- Text recognition with Windows only knows the languages whose OCR pack is installed.
- Pictures can be saved as HEIC and AVIF only when the extensions for them from the Microsoft Store are installed. OpenMSnip has been tested without them only.
- The Chinese interface of the original is not included, and there is no version for macOS; use the original there.

## Privacy

Capturing, recording, drawing, pinning, history, codes and text recognition with Windows stay on your computer. Data leaves it only in these cases:

- **Translation, formulas and other recognition services** send the text or the picture to the service that you use. Google is the default for translation. Keys are stored encrypted for your Windows account.
- **New versions**: OpenMSnip asks GitHub for the number of the newest release when you open its window or its menu next to the clock, at most every ten minutes, and when you press "Check now". Nothing about you or your pictures is sent with it. Turn it off with "Tell me about new versions" under Settings > About.
- **Pictures from a web page** that you drag onto the shelf are loaded from their address when the browser does not hand over the picture itself.
- **Links and searches** open in your browser when you click them.

On your computer:

- A shortcut that is pressed twice makes OpenMSnip watch which keys are pressed. It compares them with the shortcut and keeps nothing. The bar above selected text watches the mouse and asks the program in front which text is selected. Both can be turned off.
- Programs that do not report their selection are asked for a copy, and the clipboard is put back at once. That is never done in terminals, password managers and remote desktops.
- Recordings that were interrupted stay in your temporary folder for up to seven days, copied ones for three days.
- "Copy diagnostics" on the About page only fills the clipboard. Names, folders, addresses and keys are taken out; read it before you send it to anybody.

## Updates

A newer version appears at the top of the menu next to the clock and, with its notes, under Settings > About. "Install" downloads the package, compares it with the SHA-256 value that GitHub publishes for the file, replaces the program and starts it again. If a file cannot be replaced, the old version is put back. OpenMSnip never installs an update on its own.

This works in a folder that you may write to. Copies built from source get a link to the release page instead.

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

[AGENTS.md](AGENTS.md) holds the rules for the code.

### Tests

```powershell
dotnet run --project tests/OpenMSnip.Tests
dotnet run --project tests/OpenMSnip.Tests -- "ui settings" --out screens
dotnet run --project tests/OpenMSnip.Tests -- --live
```

The first line runs everything that works without a screen; `scripts/test.ps1` runs the same in several parts at once. A name filter works with all of them, and `--out` keeps pictures of the windows.

`--live` uses the real desktop for some minutes: it opens a window of its own, captures, records, scrolls, pins and translates in it, and drags files to and from a small helper window. It waits until nobody uses mouse and keyboard, moves the mouse, sends a few English sentences to Google, listens to the microphone for two seconds without keeping the sound, and puts the clipboard back at the end.

Every push is built and tested on GitHub, once as usual and once as native code.

### Publish a release

1. Raise `Version` in `Directory.Build.props` and add a section with the same number to `CHANGELOG.md`.
2. Push a tag with that number, for example `v0.2.0`.

GitHub then builds the native program, runs the tests with it and publishes both files with the section as release notes.

## License

[PolyForm Noncommercial 1.0.0](LICENSE), the license of MSnip. **Commercial use is not allowed.**

Required Notice: Copyright (c) 2026 xy-tuoren (https://github.com/xy-tuoren/MSnip)

AwAUI is used under the MIT license. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
