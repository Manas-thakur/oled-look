OLED Look now runs on Windows, macOS and Linux.

New in 1.1.1: OLED Look is now open source under the MIT license, and every package includes it. The app itself works the same as 1.1.0.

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
| Contrast, shadow depth, warmth | Yes | Yes | Yes | Experimental |
| Saturation | Yes | No, macOS doesn't allow it | Depends on the graphics driver | No |
| Brightness | Laptop screens | Built-in screens | Laptop screens | Laptop screens |
| Keyboard shortcuts | Yes | Yes | Yes | Through your desktop's settings |

Other Wayland desktops, such as KDE Plasma and Sway, don't let apps change screen color. Use an X11 session there.

`oled-look --self-test` on Linux shows what works on your computer.

`SHA256SUMS.txt` lists checksums for every file.
