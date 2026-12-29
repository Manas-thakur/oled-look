Fixes for crashes and lost settings, and support for more than one screen on Windows.

## New in 1.4.0

- **Recovers by itself.** If something goes wrong, OLED Look carries on. If it can't, it puts your screen back, starts again and writes the details to `errors.log` next to your profiles. That file never leaves your computer.
- **Your profiles are safer.** A power cut or a damaged file no longer loses them: OLED Look keeps the last good copy and goes back to it.
- **Every screen on Windows.** Contrast, shadows and warmth now apply to all your screens, not only the main one.
- **Games on Windows** that reset the screen's colors no longer switch your profile off. It comes back within a few seconds.
- **Fixed crashes on Windows:** after duplicating a profile with a long name several times, when another program was using the settings file, and on screens without an adjustable curve, such as remote desktops.
- **Fixed:** turning OLED Look off and on during a game no longer leaves you stuck on the game's profile. Signing out puts your own brightness back. An update check that fails because you're offline is tried again after an hour.
- **Fixed on macOS and Linux:** the screen could stay changed if the system stopped OLED Look just as it was starting.
- **The Windows installer** closes and reopens a running OLED Look by itself.

## New in 1.3.0

- **Automatic updates.** OLED Look looks for a new version on GitHub once a day, checks the download against its checksum and installs it quietly. On Windows it switches over when you lock your PC or restart the app. On macOS and Linux it switches the next time the app starts.
- **In Settings** you can turn this off, or choose *Check for updates*.
- **The `.deb` and `.rpm`** only tell you when there is a new version, because your package manager installs those. The `.tar.gz` updates itself.
- On macOS and Linux there is a new `--update` command.
- **Fixed on macOS:** after *Quit*, OLED Look could stay stuck in the background, and then not open again.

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

The packages aren't signed yet, so Windows and macOS warn you once. The warning is about the missing signature. It doesn't mean a virus was found: every release is scanned with Microsoft Defender before it is published.

- **Windows:** choose *More info*, then *Run anyway*. If *Smart App Control* is on, Windows 11 blocks unsigned apps completely and offers no such button.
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
