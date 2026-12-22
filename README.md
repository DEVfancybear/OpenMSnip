# OpenMSnip

A screenshot tool for Windows: capture, annotate, pin, scroll, read text and translate.

OpenMSnip is an **unofficial port** of the macOS app [MSnip](https://github.com/xy-tuoren/MSnip) by xy-tuoren, rewritten in C# on
[AwAUI](https://github.com/AwAUI/AwAUI). It is not affiliated with or endorsed by the MSnip author.

> **Work in progress.** The list below says what exists today. Most of it is covered by automated tests on a simulated
> desktop. On a real desktop, only starting the app, capturing and recording have been tried, on one Windows 10 computer.

## What works

- **Capture**: drag a region or click a window, magnifier with color values, full screen, delayed and repeated capture.
- **Annotate**: text, shapes, arrows, pen, highlighter, numbered steps, mosaic, blur, eraser and spotlight, with undo; watermark, gradient background and rounded corners. One button covers e-mail addresses, phone numbers, card numbers and keys; always check the result yourself.
- **Pin**: keep pictures above other windows; zoom, rotate, flip and annotate them.
- **Scrolling screenshot**: stitches vertically or horizontally while you scroll, with fixed headers and footers removed.
- **Recording**: a region as GIF or MP4 (H.264), with system sound, microphone, clicks and shortcuts on screen; trim, speed and size before saving.
- **Text recognition**: uses the OCR built into Windows; reads QR codes; can send a formula to a service of your choice and return LaTeX.
- **Translation**: selected text, typed text, or a picture in place. Supports Google, Microsoft, DeepL, OpenAI-compatible APIs, Anthropic, Gemini and others.
- **Shelf, history and collage**: keep pictures, files and text at the top edge of the screen, find recent screenshots, join several pictures into one.
- **Settings** for all of this, in **English and Vietnamese**.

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

All of them can be changed in the settings.

## Limits

- Several displays, and displays with different scaling, have not been tested.
- The translation and formula services have been tested against simulated answers only, not with real accounts.
- Recording the microphone, and dragging pictures from the shelf into other programs, have not been tested on a real desktop.
- The preview in the recording window plays without sound; the saved video has it.
- The Chinese interface of the original is not included.
- Text recognition only knows the languages whose OCR pack is installed in Windows.

## Privacy

"Check now" on the About page asks GitHub for the newest release. Translation and formula recognition send the text or picture to the service you use. Google is the default for translation.
Capturing, recording, annotating, pinning, history and text recognition stay on your computer.

## Build

Needs Windows 10 (19041) or later and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```powershell
dotnet run --project src/OpenMSnip
```

Tests:

```powershell
dotnet run --project tests/OpenMSnip.Tests
dotnet run --project tests/OpenMSnip.Tests -- "ui settings" --out screens
```

`src/OpenMSnip.Core` holds the logic without windows, `src/OpenMSnip` the app, `tests/OpenMSnip.Tests` a console test runner.

## License

[PolyForm Noncommercial 1.0.0](LICENSE), the license of MSnip. **Commercial use is not allowed.**

Required Notice: Copyright (c) 2026 xy-tuoren (https://github.com/xy-tuoren/MSnip)

AwAUI is used under the MIT license. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
