# OpenMSnip

A screenshot tool for Windows: capture, annotate, pin, scroll, read text and translate.

OpenMSnip is an **unofficial port** of the macOS app [MSnip](https://github.com/xy-tuoren/MSnip) by xy-tuoren, rewritten in C# on
[AwAUI](https://github.com/AwAUI/AwAUI). It is not affiliated with or endorsed by the MSnip author.

## Install

Download `OpenMSnip-<version>-win-x64.zip` from the [releases](https://github.com/DEVfancybear/OpenMSnip/releases), unpack it into a folder of your own and start `OpenMSnip.exe`. It needs Windows 10 (19041) or later, 64-bit; .NET is included. The program is not signed, so Windows may warn before the first start. OpenMSnip then waits in the notification area next to the clock.

## What works

- **Capture**: drag a region or click a window, magnifier with color values, full screen, delayed and repeated capture.
- **Annotate**: text, shapes, arrows, pen, highlighter, numbered steps, mosaic, blur, eraser and spotlight, with undo; watermark, gradient background and rounded corners. One button covers e-mail addresses, phone numbers, card numbers and keys; always check the result yourself.
- **Pin**: keep pictures above other windows; zoom, rotate, flip and annotate them.
- **Scrolling screenshot**: stitches vertically or horizontally while you scroll, with fixed headers and footers removed.
- **Recording**: a region as GIF or MP4 (H.264), with system sound, microphone, clicks and shortcuts on screen; trim, speed and size before saving.
- **Text recognition**: uses the OCR built into Windows; reads QR codes; can send a formula to a service of your choice and return LaTeX.
- **Translation**: selected text, typed text, or a picture in place. Supports Google, Microsoft, DeepL, OpenAI-compatible APIs, Anthropic, Gemini and others.
- **Shelf, history and collage**: keep pictures, files and text at the top edge of the screen, find recent screenshots, join several pictures into one.
- **Menu next to the clock**: recent screenshots, a countdown of 3, 5 or 10 seconds that can be moved, ended early or cancelled, pins, the recording and new versions.
- **Settings** for all of this, in **English and Vietnamese**. They can be exported to a file without keys, accounts and folders, and imported again.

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

All of them can be changed in the settings, which also finds shortcuts that another program uses and suggests free ones. A shortcut can be pressed twice (`Alt+A` twice), and `Ctrl`, `Alt` or `Shift` alone twice will do as well.

## Command line

`OpenMSnip.exe --capture` starts a function, also when OpenMSnip is already running; the running copy then does it. `--enter=capture` means the same. The words are `capture`, `fullscreen`, `delay`, `repeat`, `longshot`, `record`, `ocr`, `silent-ocr`, `translate`, `text-translate`, `translate-replace`, `latex`, `pin`, `pins`, `shelf`, `history`, `collage` and `settings`. Anything else is ignored.

Links such as `openmsnip://capture` do the same for web pages and other programs. They are off until you turn them on under Settings > Shortcuts, and they reach only functions in which you choose the region yourself, and the windows of the shelf, the history, the collage and the settings.

## Limits

- Tested on one Windows 10 computer with one display. Several displays, and displays with different scaling, have only been tested with a simulated arrangement.
- Google translation has been tested with the real service. All other translation and formula services need an account and have been tested against simulated answers only.
- The bar next to selected text appears only in programs that tell Windows which text is selected. Older programs do not; use the shortcuts there.
- The preview in the recording window plays without sound; the saved video has it.
- The Chinese interface of the original is not included.
- Text recognition only knows the languages whose OCR pack is installed in Windows.
- Pictures can be saved as HEIC and AVIF only when the extensions for them from the Microsoft Store are installed. OpenMSnip has been tested without them only.

## Privacy

OpenMSnip asks GitHub for the number of the newest release when you open its window or its menu next to the clock, at most every ten minutes, and when you press "Check now" on the About page. Nothing about you or your pictures is sent with it. Turn it off with "Tell me about new versions" under Settings > About. Translation and formula recognition send the text or picture to the service you use. Google is the default for translation.
Capturing, recording, annotating, pinning, history and text recognition stay on your computer.
A shortcut that is pressed twice makes OpenMSnip watch which keys are pressed while it runs. It compares them with the shortcut and keeps nothing. Without such a shortcut it does not watch the keyboard for this.
"Copy diagnostics" on the About page only fills the clipboard. Names, folders, addresses and keys are taken out; read it before you send it to anybody.

## Build

Needs Windows 10 (19041) or later and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```powershell
dotnet run --project src/OpenMSnip.Desktop
```

Tests:

```powershell
dotnet run --project tests/OpenMSnip.Tests
dotnet run --project tests/OpenMSnip.Tests -- "ui settings" --out screens
dotnet run --project tests/OpenMSnip.Tests -- --live
```

The first line runs everything that works without a screen. `--live` uses the real desktop for about a minute and a half: it opens a window of its own, captures, records, scrolls, pins and translates in it, and drags files to and from a small helper window. It waits until nobody uses mouse and keyboard, moves the mouse in some tests, sends a few English sentences to Google, listens to the microphone for two seconds without keeping the sound, and puts the clipboard back at the end. A name filter works with both.

`src/OpenMSnip.Core` holds the logic without windows, `src/OpenMSnip` the app, `tests/OpenMSnip.Tests` a console test runner.

## Updates

When the window or the menu next to the clock is opened and the last answer is older than ten minutes, OpenMSnip asks GitHub for the newest release. A newer one appears at the top of that menu and, with its notes, under Settings > About. This can be turned off there; "Check now" always works. "Install" then downloads the package, compares it with the SHA-256 value that GitHub publishes for the file, replaces the program files and starts OpenMSnip again. If a file cannot be replaced, the old version is put back. OpenMSnip never installs an update on its own.

This works for copies that were unpacked from a release package into a folder you may write to. Copies built from source get a link to the release page instead. The packages are not signed, so Windows may warn before the first start.

To publish a release: raise `Version` in `Directory.Build.props`, then build the package and upload it under a tag with the same number. The updater looks for exactly this file name.

```powershell
pwsh scripts/package.ps1
gh release create v0.1.0 artifacts/OpenMSnip-0.1.0-win-x64.zip --title "OpenMSnip 0.1.0"
```

The package contains the .NET runtime of the installed SDK, so users do not need to install .NET.

## License

[PolyForm Noncommercial 1.0.0](LICENSE), the license of MSnip. **Commercial use is not allowed.**

Required Notice: Copyright (c) 2026 xy-tuoren (https://github.com/xy-tuoren/MSnip)

AwAUI is used under the MIT license. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
