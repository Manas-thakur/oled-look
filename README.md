# OLED Look

A small Windows tray app that gives an LCD laptop screen deeper shadows, stronger contrast and richer color, with profiles you can switch from anywhere.

It can't turn an LCD into an OLED: the backlight stays on, so black is still dark grey in a dark room.

![OLED Look window](docs/screenshot.png)

## Install

Needs 64-bit Windows 10 or 11. It builds with the C# compiler that ships with Windows, so there is nothing else to install.

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

This builds the app if needed, copies it to `%LOCALAPPDATA%\Programs\OLED Look` and adds a Start menu shortcut. Add `-Uninstall` to remove it.

To update, quit the app from its tray icon, run `build.ps1`, then `install.ps1`.

## Use

- **Profiles** hold contrast, shadow depth, saturation, warmth and, optionally, brightness. Changes save automatically.
- **Ctrl + Alt + Shift + 0 to 9** switches profile from any app. 0 is your untouched display.
- **Closing the window** keeps the app in the tray. *Quit and restore display* in the tray menu puts everything back.

Profiles and the original display curve are stored in `%USERPROFILE%\oled-look`.

## How it works

| Control | Method |
| --- | --- |
| Contrast, shadow depth, warmth | Display gamma ramp (`SetDeviceGammaRamp`) |
| Saturation | Full-screen color matrix (Magnification API) |
| Brightness | WMI (`WmiMonitorBrightnessMethods`) |

## Limits

- The gamma ramp applies to the main display only. Saturation applies to every display.
- Some full-screen games may ignore the color changes.
- Brightness control works on built-in laptop panels, not most external monitors.

## Test

`tests\EngineTest.cs` runs against the real display and puts back what it found.

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /platform:x64 /out:EngineTest.exe /r:System.Management.dll /r:System.Web.Extensions.dll src\Engine.cs tests\EngineTest.cs
.\EngineTest.exe
```
