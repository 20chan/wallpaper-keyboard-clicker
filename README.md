# Desktop Keyboard Clicker

A live wallpaper for Windows. The desktop background becomes a grid of keycaps,
and moving the mouse over a key presses it and plays a mechanical keyboard sound.
The look is based on the keyboard clicker maps in Roblox.

![Screenshot](docs/screenshot.png)

Video of it running on the desktop (click to open on YouTube):

[![Desktop wallpaper keyboard clicker video](https://img.youtube.com/vi/PbbGH4FEAXs/maxresdefault.jpg)](https://youtu.be/PbbGH4FEAXs)

It is drawn behind the desktop icons, the same way Wallpaper Engine and Lively
Wallpaper do it, so icons stay usable. Keys only react when the mouse is over
the visible desktop, not over other windows.

## Download

1. Open the [latest release](../../releases/latest) and download
   `DesktopKeyboardClicker-vX.Y.Z.zip`.
2. Extract the whole zip to a folder you keep, for example
   `C:\Tools\DesktopKeyboardClicker`. Don't run the exe from inside the zip:
   it needs the `sounds` folder next to it.
3. Run `KeyboardClicker.exe`.
4. The exe is not signed, so Windows SmartScreen may show "Windows protected
   your PC". Click **More info**, then **Run anyway**. If you'd rather not, build
   it yourself from source (see below).

To uninstall, choose **Exit** from the tray icon and delete the folder.
Settings are stored in `%APPDATA%\DesktopKeyboardClicker`; delete that folder too
if you want them gone.

## Requirements

- Windows 10 or 11
- .NET Framework 4.x (already part of Windows)

## Build

Run `build.bat`. It uses the C# compiler that ships with .NET Framework
(`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) and writes
`KeyboardClicker.exe` next to the source.

## Run

```
KeyboardClicker.exe            draw on the desktop
KeyboardClicker.exe --window   draw in a normal window (for testing)
```

Keep the `sounds` folder next to the exe. Only one copy runs at a time.

The app has a tray icon. Double-click it, or right-click and choose
**Settings...**, to open the settings window. **Exit** closes the app and
restores the normal wallpaper.

To start it with Windows, put a shortcut to the exe in `shell:startup`.

## Settings

Changes apply right away and are saved to
`%APPDATA%\DesktopKeyboardClicker\settings.txt`.

| Setting | Options |
|---|---|
| Sound | Off, Synth, or any folder in `sounds\` |
| Volume | 0-100 |
| Theme | Rainbow, Classic, Midnight, Candy, Ocean |
| Key size | Tiny, Small, Medium, Large, Huge |
| Key shape | Square, Rounded, Soft, Circle |
| Press effect | Rainbow glow, White flash, Sink only, Bounce |
| Hold | Keep the key down while the mouse stays on it |
| Font | Installed fonts from a short list (Segoe UI Black, Impact, Consolas, ...) |
| Text | White outline, Black, Key color, Hidden |

![Theme examples](docs/styles.png)

Midnight + Soft, Candy + Circle + White flash, Classic + Square, Ocean + Large.

## Sound packs

Each folder in `sounds\` is a pack. A random `.wav` from the pack plays on
every key press. Files must be 16-bit PCM WAV; any sample rate and channel
count works.

To add a pack, create a folder in `sounds\`, put the files in it, and reopen
the settings window.

The bundled packs (Cherry MX Blue, Cherry MX Brown, Topre, EG Oreo,
EG Crystal Purple) are cut from the [Mechvibes](https://mechvibes.com) sound
packs by Hai Nguyen, licensed CC BY 4.0. See `sounds/CREDITS.txt`.

## Making a release

1. Run `build.bat`.
2. Put `KeyboardClicker.exe`, the `sounds` folder, `README.md` and `LICENSE` into a folder
   named `DesktopKeyboardClicker`, and zip it as
   `DesktopKeyboardClicker-vX.Y.Z.zip`.
3. On GitHub, create a release with tag `vX.Y.Z` and attach the zip.

## How it works

- `KeyboardClicker.cs` is the whole program: WinForms + GDI+ drawing, no
  external packages.
- The window is parented to the desktop's `WorkerW` window, which sits between
  the wallpaper and the icons. On Windows 11 24H2 it is parented to `Progman`
  instead, below the icon view.
- The cursor position is polled every 15 ms. Fast movements are traced as a
  line, so every key the cursor crosses gets pressed.
- Sounds play through `winmm` `waveOut` with 8 voices, so quick clicks overlap
  instead of cutting each other off.
- Only the keys that change are redrawn. When nothing moves, it does almost
  no work.

## Known issues

- Wallpaper Engine draws over this app. Close it, or remove its wallpaper on
  the primary monitor, before running.
- Only the primary monitor is covered.
- If Explorer restarts, the app exits and has to be started again.
- Windows 11 24H2 support follows the method Lively Wallpaper uses but has not
  been tested.

## License

Code: MIT, see `LICENSE`. Bundled sounds: CC BY 4.0, see `sounds/CREDITS.txt`.
