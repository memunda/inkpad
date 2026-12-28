# InkPad

A notes and whiteboard app for Windows, with an overlay you can draw on over a game.

## Install

**From a release:** download `InkPadSetup.exe` from the [latest release](https://github.com/memunda/inkpad/releases/latest) and run it. This version updates itself.

**From this folder:** install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then double-click `Install.bat`. It builds the app once and installs it with Start menu and desktop shortcuts. This version doesn't update itself.

Neither needs admin rights. Notes are kept when you update or uninstall.

## Automatic updates

Every push to `main` builds a new version and publishes its installer. The app checks every 6 hours and shows **Update ready** at the top. Nothing installs until you press it.

The repository has to stay public so the app can download updates without a password. Your notes are never in it.

## Where the overlay shows

It looks for your game and covers that monitor. If it can't find one, it uses the window you're in. To pin it to one monitor, use Settings > Overlay > Show it on, or press **Next monitor** on the overlay's toolbar. Screenshots come from the same monitor.

## Getting notes into DaVinci Resolve

- **Copy for Resolve** is the one to style. Paste into Fusion's node area and connect `InkNotes` to `MediaOut1`. Color, thickness, softness and speed stay adjustable. If an Open File window appears, press Cancel. Keep the matching `map.png` in the exports folder, since the nodes read it. For smooth playback, turn on Playback > Render Cache > Smart.
- **Save video** makes a see-through ProRes 4444 clip with the look locked in. Drag it onto a track above your gameplay. It plays the lightest.

## Hotkeys

These work while a game has focus. Change them in Settings.

| Keys | What it does |
|---|---|
| Alt + Shift + N | Show or hide the overlay. Clicks pass through to the game. |
| Alt + Shift + D | Draw on the overlay. Press it again, or Esc, to go back to the game. |
| Alt + Shift + S | Screenshot to a new page |
| Alt + Shift + O | Show or hide your notes in OBS |

In the app: V select, P pen, H highlighter, E eraser, T type, L line, A arrow, R box, C circle, 1 to 6 ink, [ and ] size, F clean view, Ctrl + N new page, Ctrl + F search. Hold Shift for straight lines, squares and true circles. Alt + click selects a full-page screenshot.

## Where notes live

`Documents\InkPad`, or `Documents\Ink Notebook` if you used the app before it was renamed. Each notebook is a folder, each page is a file in it, screenshots are PNGs in `Pictures`, and videos go to `Exports`. Back up that folder to back up everything. If something goes wrong, `log.txt` in there says what.

## The code

| File | What it holds |
|---|---|
| `Core/Model.cs` | Pages, strokes and pictures |
| `Core/Curves.cs` | Turns raw mouse points into smooth curves, and works out animation timing |
| `Core/Make.cs` | Typed text and shapes as pen strokes |
| `Core/Render.cs` | Turns strokes into pixels, video frames and the Fusion map |
| `Core/ProRes.cs` | Writes see-through ProRes 4444 video |
| `Core/Export.cs` | SVG and DaVinci Resolve Fusion nodes |
| `Core/Library.cs` | Reading and saving the notes folder |
| `App/Editor.cs` | The open notebook, tools, selection and undo |
| `App/InkCanvas.cs` | The drawing surface |
| `App/Target.cs` | Finds the game and picks the monitor |
| `App/Overlay.cs` | The window over the game |
| `App/Native.cs` | Direct calls to Windows: hotkeys, click-through, screenshots |
| `App/Updater.cs` | Finds, checks and starts updates |
| `App/ObsFeed.cs` | The live view for OBS |
| `App/MainWindow.cs`, `App/Ui.cs` | The main window and shared controls |

Lettering: EMS Elfin by Sheldon B. Michaels, SVG conversion by Windell H. Oskay, SIL Open Font License.
