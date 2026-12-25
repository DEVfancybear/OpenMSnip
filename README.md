<div align="center">

<img src="docs/icon.png" width="112" alt="OpenMSnip icon">

# OpenMSnip

**Screenshot tool and screen recorder for Windows: capture, draw, pin, scroll, record GIF and MP4, read text (OCR) and translate.**

[![Newest release](https://img.shields.io/github/v/release/FablePeak/OpenMSnip?label=release)](https://github.com/FablePeak/OpenMSnip/releases/latest)
[![Build and tests](https://github.com/FablePeak/OpenMSnip/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/FablePeak/OpenMSnip/actions/workflows/ci.yml)

[Download](#download) · [What it does](#what-it-does) · [Shortcuts](#shortcuts) · [Privacy](#privacy) · [Build it yourself](CONTRIBUTING.md)

<img src="docs/toolbar.png" width="849" alt="The OpenMSnip toolbar: capture, whole screen, scrolling screenshot, delay, record, read text, translate, pin, shelf, history and settings">

</div>

OpenMSnip takes screenshots of a region, a window, the whole screen or a long page, and lets you draw on them, hide private parts, pin them above other windows, read the text in them or translate it. It also records the screen with sound. The whole program is one native file of about 30 MB that needs neither an installation nor an account. Your pictures stay on your computer; only what you translate or send to another service leaves it.

It is an **unofficial port** of the macOS app [MSnip](https://github.com/xy-tuoren/MSnip) by xy-tuoren, rewritten in C# on [AwAUI](https://github.com/AwAUI/AwAUI), and is not affiliated with or endorsed by its author. It is free for noncommercial use.

## Download

1. Download **[OpenMSnip.exe](https://github.com/FablePeak/OpenMSnip/releases/latest)** and put it into a folder of your own.
2. Start it. The toolbar appears at the bottom of the screen, with a button for every function.
3. Press **Capture** or `Alt+A`, and draw a frame around what you want to keep.

The button with the line hides the toolbar in the taskbar, where a click brings it back. When you close it, OpenMSnip stays next to the clock and the shortcuts keep working. A click on that icon shows the toolbar again, a right click opens the menu with all functions and "Quit". Under Settings > General a click can also capture at once, open the menu or open the shelf.

The first start also puts OpenMSnip into the Start menu, so that Windows Search finds it by its name, and an icon on the desktop. Turn that off with "Show in the Start menu" and "Show an icon on the desktop" under Settings > General.

The program runs from where you put it. Opened straight from the browser or from the zip file, it would lie in a temporary folder that Windows empties, so it copies itself to `%LOCALAPPDATA%\Programs\OpenMSnip` and goes on from there. To remove OpenMSnip, turn off "Show in the Start menu", "Show an icon on the desktop" and "Start with Windows", quit the program and delete the file.

OpenMSnip needs 64-bit Windows 10 (version 2004) or later, but not .NET. The program is not signed, so Windows may warn before the first start ("More info", then "Run anyway"). The interface is in English and Vietnamese.

## What it does

![A screenshot with arrow, frame, numbered steps, hidden text and the toolbar for drawing](docs/capture.png)

- **Screenshots** of a region, a window (also without what covers it), an element inside a window, the whole screen or the last region again, at once or after a countdown. With a magnifier for color values, and distances between edges.
- **Drawing on screenshots**: rectangle, ellipse, arrows in four styles, straight or curved lines, pen, highlighter, text that can point at something, numbered steps, mosaic, blur, spotlight and eraser. Marks can be chosen, moved, resized and put in front of each other later. Rounded corners, shadow, background and watermark. One button covers e-mail addresses, phone numbers, card numbers and keys; always check the result yourself.
- **Scrolling screenshots** of long pages. OpenMSnip joins them while you scroll or scrolls by itself, down or sideways, and leaves out headers and footers that stay in place.
- **Screen recording** of a region or the whole screen as GIF or MP4 (H.264), with system sound, microphone, clicks and keys. Draw while it records. Cut, split, crop, change speed and size afterwards.
- **Pins**: pictures, text and code stay above all other windows. Zoom, turn, crop, draw, select their text, or drag them out as a file.
- **Text recognition (OCR)** with the engine built into Windows or a service of your choice: paragraphs, tables, QR codes and bar codes. Language models turn formulas into LaTeX.
- **Translation** of a region of the screen, in place or beside its text, of selected and of typed text. It can also replace the selected text. Google, Microsoft, DeepL, OpenAI-compatible services, Anthropic, Gemini and others.
- **Bar next to selected text**: copy, translate, search, open links and paths, pin, read aloud. It can begin as a small icon.
- **Shelf, history and collage**: keep pictures, files and text at the top edge of the screen, find earlier screenshots, and join several pictures into one.

![The text of a picture is recognized as a table](docs/read-text.png)

## Shortcuts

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

## Privacy

Capturing, recording, drawing, pinning, history, codes and text recognition with Windows stay on your computer. Data leaves it only in these cases:

- **Translation, formulas and other recognition services** send the text or the picture to the service that you use. Google is the default for translation. Keys are stored encrypted for your Windows account.
- **New versions**: OpenMSnip asks GitHub for the number of the newest release when you open the toolbar, the settings or the menu next to the clock, at most every ten minutes, when you press "Check now", and every six hours while it installs new versions automatically. Nothing about you or your pictures is sent with it. Turn it off with "Tell me about new versions" under Settings > About.
- **Pictures from a web page** that you drag onto the shelf are loaded from their address when the browser does not hand over the picture itself.
- **Links and searches** open in your browser when you click them.

On your computer:

- A shortcut that is pressed twice makes OpenMSnip watch which keys are pressed. It compares them with the shortcut and keeps nothing. The bar next to selected text watches the mouse and asks the program in front which text is selected. Both can be turned off.
- Where letters are shortcuts, such as in a capture, a pin or the picture editor, letters, digits and signs go to that window before other programs see them, so that programs for typing Vietnamese do not change shortcuts. That happens only while the window is in front, stops while you type a text, and nothing is kept.
- Programs that do not report their selection are asked for a copy, and the clipboard is put back at once. That is never done in terminals, password managers and remote desktops.
- Recordings that were interrupted stay in your temporary folder for up to seven days, copied ones for three days.
- "Copy diagnostics" on the About page only fills the clipboard. Names, folders, addresses and keys are taken out; read it before you send it to anybody.

## Updates

OpenMSnip installs new versions by itself. It downloads the package, compares it with the SHA-256 value that GitHub publishes for the file, replaces the program and starts it again. If a file cannot be replaced, the old version is put back.

It waits until nothing can be lost and nobody is disturbed: mouse and keyboard were not used for a minute, no picture is open or pinned, no capture, recording or window of OpenMSnip is open except the toolbar, and no program fills the screen. It does not download over connections that Windows knows as metered. Afterwards the toolbar is there again if it was open before.

To decide yourself, turn off "Install new versions automatically" under Settings > About. A newer version then only appears there, with its notes, and at the top of the menu next to the clock, until you press "Install".

This works in a folder that you may write to. Copies built from source get a link to the release page instead.

## Command line and links

`OpenMSnip.exe --capture` starts a function, also when OpenMSnip is already running; the running copy then does it. `--enter=capture` means the same. The words are `capture`, `fullscreen`, `delay`, `repeat`, `longshot`, `record`, `ocr`, `silent-ocr`, `translate`, `text-translate`, `translate-replace`, `latex`, `pin`, `pins`, `shelf`, `history`, `collage` and `settings`. Anything else is ignored.

Links such as `openmsnip://capture` do the same for web pages and other programs. They are off until you turn them on under Settings > Shortcuts, and they reach only functions in which you choose the region yourself, and the windows of the shelf, the history, the collage and the settings.

## Limits

- Tested on one Windows 10 computer with two displays at 100 %. Displays with different scaling have only been tested with a simulated arrangement.
- Google translation has been tested with the real service. All other translation, recognition and formula services need an account and have been tested against simulated answers only.
- System sound and microphone are mixed into one track.
- Text recognition with Windows only knows the languages whose OCR pack is installed.
- Pictures can be saved as HEIC and AVIF only when the extensions for them from the Microsoft Store are installed. OpenMSnip has been tested without them only.
- The Chinese interface of the original is not included, and there is no version for macOS; use the original there.

## Contributing

[CONTRIBUTING.md](CONTRIBUTING.md) tells how to build and test the program, [CHANGELOG.md](CHANGELOG.md) what has changed. Report problems under [Issues](https://github.com/FablePeak/OpenMSnip/issues); "Copy diagnostics" under Settings > About collects what helps to find them.

## License

[PolyForm Noncommercial 1.0.0](LICENSE), the license of MSnip. **Commercial use is not allowed.**

Required Notice: Copyright (c) 2026 xy-tuoren (https://github.com/xy-tuoren/MSnip)

AwAUI is used under the MIT license. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
