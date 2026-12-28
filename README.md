# OLED Look

A small tray app for Windows, macOS and Linux that gives an LCD screen deeper shadows, stronger contrast and richer color, with profiles you can switch from anywhere.

It can't turn an LCD into an OLED: the backlight stays on, so black is still dark grey in a dark room.

![OLED Look window](docs/screenshot.png)

## Install

Download the file for your system from the [latest release](https://github.com/Manas-thakur/oled-look/releases/latest). The release notes say which file to pick and how to get past the first-launch warning.

| System | Package |
| --- | --- |
| Windows 10 and 11 | Installer or portable `.zip` |
| macOS 14 or later | `.dmg` for Apple silicon and for Intel |
| Linux, x64 and ARM64 | `.deb`, `.rpm`, `.tar.gz` |

## Use

- **Profiles** hold contrast, shadow depth, saturation, warmth and, optionally, brightness. Changes save automatically.
- **Ctrl + Alt + Shift + 0 to 9** (Control + Option + Shift on a Mac) switches profile from any app. 0 is your untouched display.
- **Closing the window** keeps your profile on. *Quit and restore display* puts everything back.
- On macOS and Linux, `oled-look --profile "Movie night"` switches from a script or a custom shortcut. `oled-look --help` lists the rest. On a Mac the command is `/Applications/OLED\ Look.app/Contents/MacOS/OledLook`.

## What works where

| | Windows | macOS | Linux (X11) | Linux (GNOME on Wayland) |
| --- | --- | --- | --- | --- |
| Contrast, shadow depth, warmth | Yes | Yes | Yes | Experimental |
| Saturation | Yes | No | Depends on the graphics driver | No |
| Brightness | Laptop screens | Built-in screens | Laptop screens | Laptop screens |
| Shortcuts | Yes | Yes | Yes | Through your desktop's settings |

- Other Wayland desktops, such as KDE Plasma and Sway, don't let apps change screen color. Use an X11 session there.
- On Windows the curve applies to the main display only, and saturation to every display. On macOS and Linux every display changes.
- Some full-screen games may ignore the color changes.
- Only one app at a time can control saturation on Windows, so it won't work while Magnifier is on.

## How it works

| | Windows | macOS | Linux |
| --- | --- | --- | --- |
| Curve | `SetDeviceGammaRamp` | CoreGraphics transfer tables | RandR gamma, or Mutter's `SetCrtcGamma` |
| Saturation | Magnification API | | RandR `CTM` property |
| Brightness | WMI | DisplayServices | logind |

Profiles are stored in `%USERPROFILE%\oled-look`, `~/Library/Application Support/OLED Look` or `~/.config/oled-look`.

## Build

| Path | What it is |
| --- | --- |
| `src/core` | Profiles and curve math shared by every version |
| `src/windows` | Windows app. `build.ps1` builds it with the compiler that ships with Windows, and `install.ps1` installs it |
| `src/desktop` | macOS and Linux app (.NET 10, Avalonia) |
| `packaging` | Installer scripts for each system |
| `tests` | `EngineTest.cs` for a real Windows display, `linux.sh` and `macos.sh` for installed packages |

GitHub Actions builds, installs and tests every package on each push. To release, update `VERSION` and `docs/release-notes.md` and push to `main`. If every check passes, the release is tagged and published automatically.

## License

[MIT](LICENSE)
