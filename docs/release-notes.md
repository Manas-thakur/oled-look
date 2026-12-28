OLED Look now keeps itself up to date.

## New in 1.3.0

- **Automatic updates.** OLED Look looks for a new version on GitHub once a day, checks the download against its checksum and installs it quietly. On Windows it switches over when you lock your PC or restart the app. On macOS and Linux it switches the next time the app starts.
- **In Settings** you can turn this off, or choose *Check for updates*.
- **The `.deb` and `.rpm`** only tell you when there is a new version, because your package manager installs those. The `.tar.gz` updates itself.
- On macOS and Linux there is a new `--update` command.
- **Fixed on macOS:** after *Quit*, OLED Look could stay stuck in the background, and then not open again.

You need to install this version yourself. After that, updates are automatic.

## New in 1.2.0

- **Redesigned window.** Each profile shows a small picture of its real effect, and the profile page has a larger preview, a shadow check and a live tone curve.
- **Schedule.** Start a profile at a set time, such as Reading at 21:00.
- **Profiles for apps and games.** A profile turns on while an app is in front and goes away when you leave it.
- **Off switch.** See your original colors without quitting. Shortcut 0 now turns OLED Look off and on. It replaces the *Original* profile.
- **Extra dim.** Go darker than your screen's lowest brightness.
- **Export and import** profiles as a file that works on Windows, macOS and Linux.
- **Smaller things:** profiles fade into each other, each slider has a reset, profiles can be duplicated and reordered, and deleting one can be undone. On macOS and Linux there are new `--on`, `--off` and `--toggle` commands.

Your existing profiles are kept.

## Which file to download

| System | File |
| --- | --- |
| Windows 10 or 11 | `OLED-Look-…-windows-setup.exe`, or the portable `.zip` |
| Mac with Apple silicon (M1 or later) | `OLED-Look-…-macos-apple-silicon.dmg` |
| Mac with Intel | `OLED-Look-…-macos-intel.dmg` |
| Ubuntu, Debian, Mint | `oled-look_…_amd64.deb` (`arm64` for ARM computers) |
| Fedora, openSUSE | `oled-look-….x86_64.rpm` (`aarch64` for ARM computers) |
| Other Linux | `oled-look-…-linux-x64.tar.gz`, then run `./install.sh` |

macOS 14 or later is needed.

## First launch

The packages aren't signed with a paid developer certificate, so Windows and macOS warn you once.

- **Windows:** choose *More info*, then *Run anyway*.
- **macOS:** open the app once, then go to *System Settings > Privacy & Security* and choose *Open Anyway*.

## What works where

| | Windows | macOS | Linux (X11) | Linux (GNOME on Wayland) |
| --- | --- | --- | --- | --- |
| Contrast, shadows, warmth, extra dim | Yes | Yes | Yes | Experimental |
| Saturation | Yes | No, macOS doesn't allow it | Depends on the graphics driver | No |
| Brightness | Laptop screens | Built-in screens | Laptop screens | Laptop screens |
| Keyboard shortcuts | Yes | Yes | Yes | Through your desktop's settings |
| Schedule | Yes | Yes | Yes | Yes |
| Profiles for apps, fading | Yes | Yes | Yes | No |

Other Wayland desktops, such as KDE Plasma and Sway, don't let apps change screen color. Use an X11 session there.

`oled-look --self-test` on Linux shows what works on your computer.

`SHA256SUMS.txt` lists checksums for every file.
