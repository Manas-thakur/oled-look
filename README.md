# OLED Look

A small tray app for Windows, macOS and Linux that gives an LCD screen deeper shadows, stronger contrast and richer color, with profiles you can switch from anywhere.

It can't turn an LCD into an OLED: the backlight stays on, so black is still dark grey in a dark room.

![The OLED Look window before and after turning on the OLED deep profile](docs/before-after.gif)

*Before and after, with the* OLED deep *profile. Screenshots can't capture the effect, so the "after" side is drawn with the app's own color math.*

## Install

Download the file for your system from the [latest release](https://github.com/Manas-thakur/oled-look/releases/latest). The release notes say which file to pick and how to get past the first-launch warning.

| System | Package |
| --- | --- |
| Windows 10 and 11 | Installer or portable `.zip` |
| macOS 14 or later | `.dmg` for Apple silicon and for Intel |
| Linux, x64 and ARM64 | `.deb`, `.rpm`, `.tar.gz` |

## Use

- **Profiles** hold contrast, shadows, extra dim, saturation, warmth and, optionally, brightness. Changes save automatically, and *Undo changes* takes them back.
- **The preview** is one picture with near-black detail, a bright sun and strong color, next to the profile's tone curve. *Hold to compare* shows your original colors.
- **Automation** switches profiles at set times, or while a chosen app or game is in front.
- **Ctrl + Alt + Shift + 1 to 9** (Control + Option + Shift on a Mac) switches profile from any app. 0 turns OLED Look off and on.
- **Updates** install themselves. OLED Look asks GitHub for the latest version once a day, checks the download, and switches over when you lock your PC (Windows) or next start the app. You can turn this off, or check yourself, in Settings. The `.deb` and `.rpm` only tell you about a new version, because your package manager owns them.
- **Settings** has start at sign-in, fading, shortcuts, and export and import. Exported profiles work on every system.
- **Closing the window** keeps your profile on. *Quit and restore display* puts everything back.
- On macOS and Linux, `oled-look --profile "Movie night"` switches from a script or a custom shortcut. `--on`, `--off` and `--toggle` work too, and `oled-look --help` lists the rest. On a Mac the command is `/Applications/OLED\ Look.app/Contents/MacOS/OledLook`.

## What works where

| | Windows | macOS | Linux (X11) | Linux (GNOME on Wayland) |
| --- | --- | --- | --- | --- |
| Contrast, shadows, warmth | Yes | Yes | Yes | Experimental |
| Extra dim | Yes | Yes | Yes | Experimental |
| Saturation | Yes | No | Depends on the graphics driver | No |
| Brightness | Laptop screens | Built-in screens | Laptop screens | Laptop screens |
| Shortcuts | Yes | Yes | Yes | Through your desktop's settings |
| Schedule | Yes | Yes | Yes | Yes |
| Profiles for apps | Yes | Yes | Yes | No |
| Fading | Yes | Yes | Yes | No |

- Other Wayland desktops, such as KDE Plasma and Sway, don't let apps change screen color. Use an X11 session there.
- Every display changes. Brightness is for built-in screens.
- Some full-screen games may ignore the color changes.
- Only one app at a time can control saturation and extra dim on Windows, so they won't work while Magnifier is on.

## How it works

| | Windows | macOS | Linux |
| --- | --- | --- | --- |
| Curve | `SetDeviceGammaRamp` | CoreGraphics transfer tables | RandR gamma, or Mutter's `SetCrtcGamma` |
| Saturation | Magnification API | | RandR `CTM` property |
| Extra dim | Magnification API | Part of the curve | Part of the curve |
| Brightness | WMI | DisplayServices | logind |

## Privacy

OLED Look collects nothing. Its only connection is to GitHub, to look for a new version, and you can turn that off. See [PRIVACY.md](PRIVACY.md).

## Where things are

Profiles are stored in `%USERPROFILE%\oled-look`, `~/Library/Application Support/OLED Look` or `~/.config/oled-look`.

## Build

| Path | What it is |
| --- | --- |
| `src/core` | Profiles, automation, curve math and the preview picture, shared by every version |
| `src/windows` | Windows app. `build.ps1` builds it with the compiler that ships with Windows, and `install.ps1` installs it |
| `src/desktop` | macOS and Linux app (.NET 10, Avalonia) |
| `packaging` | Installer scripts for each system. [`windows/STORE.md`](packaging/windows/STORE.md) explains how to publish in the Microsoft Store |
| `tests` | `CoreTest.cs` for the shared rules, `windows.ps1` for the Windows window, `update.ps1` for updating it, `crash.ps1` for failures and random use, `store.ps1` for the Store package, `hammer.sh` for many requests at once, `EngineTest.cs` for a real Windows display, `linux.sh` and `macos.sh` for installed packages |
| `design.md` | Colors, type and layout rules for both windows |

GitHub Actions builds, installs and tests every package on each push. To release, update `VERSION` and `docs/release-notes.md` and push to `main`. If every check passes, the release is tagged and published automatically.

## License

[MIT](LICENSE)
