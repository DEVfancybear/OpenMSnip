# OpenMSnip

A screenshot tool for Windows: capture, annotate, pin, scroll, read text and translate.

OpenMSnip is an **unofficial port** of the macOS app [MSnip](https://github.com/xy-tuoren/MSnip) by xy-tuoren, rewritten in C# on
[AwAUI](https://github.com/AwAUI/AwAUI). It is not affiliated with or endorsed by the MSnip author.

> **Work in progress.** The list below says what exists today. Most of it is covered by automated tests on a simulated
> desktop; everyday use on real desktops has barely been tested yet.

## What works

- **Capture**: drag a region or click a window, magnifier with color values, full screen, delayed and repeated capture.
- **Annotate**: text, shapes, arrows, pen, highlighter, numbered steps, mosaic, blur, eraser and spotlight, with undo; watermark and export options.
- **Pin**: keep pictures above other windows; zoom, rotate, flip and annotate them.
- **Scrolling screenshot**: stitches vertically or horizontally while you scroll, with fixed headers and footers removed.
- **Text recognition**: uses the OCR built into Windows; reads QR codes; can send a formula to a service of your choice and return LaTeX.
- **Translation**: selected text, typed text, or a picture in place. Supports Google, Microsoft, DeepL, OpenAI-compatible APIs, Anthropic, Gemini and others.

| Default shortcut | Action |
| --- | --- |
| `Alt+A` | Capture |
| `Alt+S` | Full screen |
| `Alt+W` | Delayed capture |
| `Alt+T` | Pin the clipboard |
| `Alt+F` | Scrolling screenshot |
| `Alt+E` | Recognize text |
| `Alt+X` | Translate the selected text |
| `Alt+Shift+X` | Replace the selected text with its translation |
| `Alt+D` | Translate |

## Not there yet

- Screen recording (GIF and MP4), the shelf, history and the collage studio. Their menu items and shortcuts do nothing for now.
- The settings window. Until it exists, settings are changed in the configuration file, and services that need a key cannot be set up.
- The Chinese interface of the original. The app is in English.
- Several displays with different scaling have not been tested.

Text recognition only knows the languages whose OCR pack is installed in Windows.

## Privacy

Translation and formula recognition send the text or picture to the service you use. Google is the default for translation.
Capturing, annotating, pinning and text recognition stay on your computer.

## Build

Needs Windows 10 (19041) or later and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```powershell
dotnet run --project src/OpenMSnip
```

Tests:

```powershell
dotnet run --project tests/OpenMSnip.Tests
```

`src/OpenMSnip.Core` holds the logic without windows, `src/OpenMSnip` the app, `tests/OpenMSnip.Tests` a console test runner.

## License

[PolyForm Noncommercial 1.0.0](LICENSE), the license of MSnip. **Commercial use is not allowed.**

Required Notice: Copyright (c) 2026 xy-tuoren (https://github.com/xy-tuoren/MSnip)

AwAUI is used under the MIT license. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
