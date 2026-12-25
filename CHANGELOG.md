# Changelog

All notable changes to OpenMSnip. The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), the versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.4.1] - 2026-12-25

### Fixed

- **Letter shortcuts work while a program for typing Vietnamese is running**, such as VKey. It joined two letters that were pressed one after the other: A and then W did not choose the text tool, and the chosen mark could be deleted. Captures, pins, the picture editor and viewer, drawing on a recording, the recording editor and joined pictures now get letters, digits and signs before such programs. Texts are typed with them as before.

## [0.4.0] - 2026-12-25

This version catches up with the original MSnip for macOS.

### Added

- **Arrows in four styles**: classic, tapered, open and with two heads. Lines and arrows can be dashed.
- **Curved arrows and lines.** Choose a line and pull out one of the fainter dots between its ends. A line can have up to eight such points. A double click on a point removes it, and a button makes the line straight again.
- **Frames and ellipses can be dashed or lightly filled.**
- **A text can point at something.** Drag with the text tool, from the thing to the place of the text. A button adds such a line to a text or takes it away, and both ends can be moved.
- **Marks can be brought forward or sent back**, with two buttons or Ctrl+] and Ctrl+[. With Shift they go to the very front or back.
- **The bar for selected text can stand below the text**, and it can begin as a small icon that opens when you point at it or press Ctrl twice. Both are in the settings and in the menu of the bar.
- **A message tells when a new version is ready**, with a button that installs it at once. Before, a downloaded version waited without a word until nobody used the computer for a minute. It still installs itself then. The message comes once for each version, and not during a capture, a recording or a film.

### Changed

- A text looks the same while it is typed as when it is done. The tip below it now names Shift+Enter for a new line.
- Marks have a softer shadow, and texts without a background have a thin outline, so that they can be read on any picture.
- Reading aloud uses the voice that is chosen in the settings of Windows when it speaks the language of the text.
- A pin cannot be pushed off the screen any more. A part of it always stays where the mouse can take it.
- The bar for selected text works with up to 16,000 characters instead of 4,000.
- The windows are drawn with AwAUI 0.3.22.

### Fixed

- **A capture could end by itself right after the area was chosen**, when a dictionary or translation program sent Ctrl+C after every drag of the mouse.
- **The bar for selected text did not appear in some terminals**: when a program inside the terminal copies the selection by itself, when the terminal needs a moment for the copy, and after a long drag. Spaces that a terminal adds at the ends of lines are removed.
- The path of a picture that is pasted into a terminal has quotation marks when it holds characters that the terminal would otherwise understand as commands.
- **A new version is downloaded in spite of a bad connection.** A download that breaks off goes on where it stopped, up to three attempts.
- The spotlight could be moved out of the picture.
- A pen stroke that is nearly level became many times too long when its corner was dragged with Shift held.
- **An older copy came back after a restart.** When a new version was downloaded into another folder, "Start with Windows" and links went on opening the old copy. The newer one takes them over now at its first start.

## [0.3.6] - 2026-12-24

### Fixed

- **The toolbar can be seen when you control this computer from afar** with a program such as Chrome Remote Desktop, and when you share the screen. So can menus, messages, the bars of pins, the card after a capture, a shelf that stays open and the options before a recording. Windows had left them out of everything that reads the screen. They are now left out only while OpenMSnip itself takes a picture or records, so they are still not in your screenshots. The buttons during a recording can be seen from afar when they are beside the region. The frame of a recording and the bar of a scrolling screenshot still cannot be seen.

### Changed

- Screenshots by other programs can now show the toolbar.

## [0.3.5] - 2026-12-24

### Changed

- The windows are drawn with AwAUI 0.3.16. It gives the memory of the graphics card back by itself, removes the icon next to the clock also after the scaling of the display was changed, and tells the program about a click on it with the right button. The program did all of that on its own before and no longer needs to. It uses as little memory as 0.3.4.
- Symbols in buttons and menus are a little sharper on displays at 125 % or 150 %.

### Fixed

- Opening OpenMSnip while it was already running sometimes showed nothing, when the computer was busy at that moment.

## [0.3.4] - 2026-12-24

### Changed

- **The program gives memory back.** After pictures were shown, it could keep them in memory for hours, although their windows were closed. It now returns that memory about two seconds after the work has ended, but never during a capture or a recording. With 15 pictures of 1920 × 1080 on a computer with Intel graphics it needs 21 MB instead of 31 MB while it waits next to the clock, 22 MB instead of 86 MB after a capture of the full screen, 23 MB instead of 98 MB after the history was closed, and 26 MB instead of 303 MB after the shelf was closed.
- **The shelf and the history need much less memory while they are open**: the shelf at most 42 MB instead of 366 MB, the history 42 MB instead of 116 MB. Their small pictures are made while a PNG file is read, without the whole picture in memory.
- **The project is now at [FablePeak/OpenMSnip](https://github.com/FablePeak/OpenMSnip).** Versions up to 0.3.3 look for updates at the former address and cannot install this one by themselves: download it once. From 0.3.4 on, updates install by themselves again.
- PNG files are written about twice as fast and read a quarter faster. The pixels are exactly the same, and the files are as large as before.

### Fixed

- The picture viewer, the history, the settings and the quick tips kept everything that they had shown after they were closed.

## [0.3.3] - 2026-12-23

### Added

- **"Double size" for MP4**, under Settings > Recording > "MP4 size" and in the editor for recordings. A video has one color for four pixels, so thin colored text looks washed out at the original size. At double size it keeps its color. The files are about twice as large, and for regions that would then be wider or higher than 2560 pixels the limit is 60 fps. Regions larger than 2048 × 1152 stay at their original size.

### Changed

- **Pictures that are shown smaller than they are stay sharp.** The viewer, the picture editor, pins, the card after a capture, the shelf, the history, joined pictures and the preview of a recording left out thin strokes of small text. Saved and copied screenshots at 100 % were exact before and are the same as they were.
- **The program is smaller**: 25 MB instead of 30 MB. It is as fast as before and needs no more memory.
- The windows are drawn with AwAUI 0.3.13.

### Fixed

- Esc in an open list of the editor for recordings closed the list and also asked whether to discard the recording.

## [0.3.2] - 2026-12-23

### Changed

- **The menu of the icon next to the clock has the look of the toolbar too.** It follows the light or dark setting of the tools and has symbols, and it does not appear in screenshots and recordings.
- The entries of a menu move closer together when it would otherwise be higher than the display, for example with Full HD at 150 %.

### Fixed

- With "Open the menu" as the click on the icon next to the clock, a click with Alt opened the menu instead of the shelf.
- A command of the capture screen that was given the backtick key in the settings did not run; the magnifier took the key.
- In the picture editor the key K, which the button "Text background" names, did nothing. Ctrl+B works there now too, as in a capture.
- Esc did not close the screenshot history, although it closes every other window that a shortcut opens. It closes the quick tips now too.
- Vietnamese translations from Google consisted of letters with separate accents. They looked right, but searching and typing on in them went wrong. They are ordinary letters now.

## [0.3.1] - 2026-12-23

### Changed

- **Menus have the look of the toolbar.** "More" and "Delay" in the toolbar, and the menus of pins, the shelf, the history, the picture viewer and the editor, were menus of Windows in its old style. They now follow the light or dark setting of the tools, and those of the toolbar have symbols and open at their button. Arrow keys, Enter and Esc work as before, and Home and End go to the first and the last entry.
- "Last region again" and "Formula to LaTeX" show their shortcuts in "More" when they have one.

### Fixed

- "Save at 100 % scale" made text soft. Captures from displays with 125 % to 175 % are sharper now, most of all with 150 %.

## [0.3.0] - 2026-12-23

### Changed

- **Recordings reach the frame rate that is set, up to that of the display.** The picture now comes from the graphics card. Before, a whole Full HD screen could be read only about 32 times a second, whatever was chosen. A display with 60 Hz shows 60 pictures a second, so 120 fps gives more different ones only on a faster display; the setting now says so. HDR and rotated displays, and regions across two displays, are still read the old way.
- Recordings that are made smaller stay sharper. This matters most for text in a GIF, whose longest side is at most 960 pixels unless "GIF size" is changed.
- Before a recording starts, the label at the region says what the file will be, for example "GIF 960 x 540, 25 fps". The settings for MP4 do not apply to a GIF.
- Pictures saved as JPEG keep the full resolution of their colors, so colored text has clean edges. The files are larger.

### Fixed

- Frames were lost and others shown twice when a recording was written, because the times of recording and file did not match. At 60 fps about a quarter of the pictures was missing, and a GIF with 25 fps stuttered.
- Flat areas of a GIF changed their color slightly from frame to frame, which left faint rectangles.
- MP4 files did not say which colors they use, so some players showed them slightly wrong.
- "Undo" after adding a picture or a text to the shelf that was there already removed the earlier one too. It is now back at its place.

## [0.2.2] - 2026-12-23

### Added

- **An icon on the desktop.** The program puts it there at its first start, and version 0.2.1 gets it with the update. The search of File Explorer finds OpenMSnip there; it does not look into the folder for programs. The switch is "Show an icon on the desktop" under Settings > General. An icon that you delete does not come back.
- **The toolbar can be hidden.** The new button beside "Close" puts it away into the taskbar, and a click there brings it back. It stays hidden after a recording and after an update.

### Changed

- **A click on the icon next to the clock shows the toolbar** instead of starting a capture. This also changes for those who have used an earlier version. To capture with a click, choose it once more under Settings > General > "Click on the icon next to the clock".
- "Dark toolbars" is now under Settings > General, below "Appearance". It was on the Capture page before.
- The windows are drawn with AwAUI 0.3.10.

### Fixed

- After a recording, a scrolling screenshot or a countdown, the toolbar was a black area in every screenshot on Windows 10, also in those of other programs. The bar of a pin was one too after it had been away.
- A large pin covered the toolbar. The toolbar now stays above all pins.
- Messages lay on the buttons of the toolbar or behind it. They now stand above it.
- "Pin the clipboard" said that there was nothing to pin when a program had copied a picture only as a PNG file or with few colors. When there really is nothing, it now says what can be pinned.
- After the scaling of the main display was changed, the icon next to the clock stayed behind when the program ended, and did not turn into the red dot of a recording.
- In windows the blue buttons, such as "Copy", turned gray below the pointer, and those that remove something did not turn red.

## [0.2.1] - 2026-12-23

### Added

- **New versions install themselves.** OpenMSnip looks every six hours, downloads a new version in the background and installs it when mouse and keyboard were not used for a minute, nothing is open or pinned and no program fills the screen. This is on for everybody; turn it off with "Install new versions automatically" under Settings > About. Version 0.2.0 still asks: press "Install" there one last time.
- **Windows Search finds OpenMSnip.** The program puts itself into the Start menu at its first start and corrects the entry when it was moved. The switch is "Show in the Start menu" under Settings > General. An entry that you delete does not come back.
- **Opening the download straight from the browser is enough.** The program then lies in a temporary folder that is emptied sooner or later. It now copies itself to `%LOCALAPPDATA%\Programs\OpenMSnip` and goes on from there; the start with Windows follows it. A program that you have put somewhere yourself stays there.
- `OpenMSnip.exe --toolbar` shows the toolbar without taking the keyboard from the program in use.

## [0.2.0] - 2026-12-23

OpenMSnip is now a single file: download `OpenMSnip.exe` and start it. It is a native program that needs neither .NET nor an installation. Version 0.1.0 can update itself to it under Settings > About.

### Added

- **A toolbar on the screen** opens with the program, with a named button for every function. It can be moved, remembers its place, and is not in your pictures. Closed, it comes back from the icon next to the clock.
- **A bar for captures** like the one of MSnip: tools with their variants, sizes and colors in a second row, a grip to move it, and buttons for scrolling, recording, text, formulas, translation, pinning and saving. Buttons above an empty capture choose what the next region is for.
- **Capture**: marks can be chosen, moved and resized later; single windows without what covers them; elements inside windows; distances between edges; links and codes below the pointer; a watermark; the whole screen can be copied, saved or both; a countdown that can be moved, ended early or cancelled.
- **Pins**: a bar with buttons, selecting text, cropping, resizing at the edges, dragging out as a file, snapping, a menu, notes from text and code, a glow, and reopening what was closed.
- **Recording**: the region can be changed before it starts; a countdown; drawing while it records; up to 120 frames per second for MP4; interrupted recordings are offered again. The editor can split, remove, crop, undo and copy a single picture, and plays the sound.
- **Scrolling screenshots** scroll by themselves, also sideways, show a preview, take back steps, and can be pinned, drawn on, read or translated at the end.
- **Text recognition**: selecting text directly in the picture, tables, bar codes (EAN, UPC, Code 128, Code 39, Data Matrix, Aztec, PDF417), other services besides Windows, and formulas with a preview.
- **Translation**: a region is translated in place inside the capture, paragraph by paragraph, or next to the picture. The window can compare services, improve, correct and explain a text, and has a history and 130 languages. A backup service helps out when the first one fails.
- **Bar above selected text** with copying as one line or added to the clipboard, links, paths, colors, reading aloud, and language models. "Replace with translation" checks that nothing has changed before it writes.
- **Copied pictures fit the program they are pasted into**: a picture in chats, a file in Explorer, a path in terminals.
- **Pictures**: a viewer and an editor with crop, turn, flip and all drawing tools; the collage has text, backgrounds, shadows, drawing and sizes; the history has buttons and a menu on every picture.
- **Shelf**: buttons and a menu on every card, joining pictures, pictures from web pages, finished recordings.
- **Settings**: conflicts between shortcuts are found and solved, shortcuts can be pressed twice, settings can be exported and imported, quick tips, release notes, and diagnostics without private data.
- **Menu next to the clock** with the last screenshots, pins, the recording and new versions.
- **Command line** (`OpenMSnip.exe --capture`) and, when turned on, links such as `openmsnip://capture`.
- HEIC and AVIF for saving, when Windows has the extensions for them.

### Changed

- A new icon, drawn anew for the small sizes next to the clock and in lists.
- OpenMSnip looks for a new version when its toolbar, settings or menu open, at most every ten minutes. It installs nothing without you, and it can be turned off under Settings > About.
- "Translate a region" shows the translation in place. The window beside the picture is a choice under Settings > Translation.
- The small card after a screenshot appears for saved files and whole screens only. Choose "Every screenshot" under Settings > Shelf and history to have it always.
- GIF recordings have 12 frames per second and at most 960 pixels, MP4 at most 1920 pixels. Both can be changed.
- Pictures in a collage stand a little further apart and have a shadow.

### Fixed

- Long JPEG pictures are saved completely, and a saved TIFF can be opened again.
- The name chosen in the save dialog keeps its file type, and Shift on the save button opens the dialog.
- The save dialog of Windows opens reliably in the native program.
- Global shortcuts pressed during a capture use the region instead of losing it.
- With several displays, a capture takes the keyboard on the display with the pointer. Before, the display that opened last had it, so that `Enter` and the tool keys did nothing.
- Keys and double clicks reach the clip editor and the pins; a quick press after moving a pin no longer closes it.
- Replacing a selected text with its translation works in browsers, no longer cuts long texts, and puts back everything that was on the clipboard, formats included.
- `Ctrl+C` is no longer sent to terminals, where it would stop the running program.
- Typing in the translation window no longer sends the text to every service after each pause.
- Log files no longer contain what a service answered.
- The program starts with settings that hold a name twice.
- Scrolling screenshots no longer stop after several steps back or with very small regions.
- Vietnamese names for the drawing tools.

## [0.1.0] - 2026-12-22

First release: capture, drawing, pins and scrolling screenshots; recording as GIF or MP4 with sound; text and QR code recognition, translation of selected text and pictures; shelf, history and collage; interface in English and Vietnamese; updates from the About page.
