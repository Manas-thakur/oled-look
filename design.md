# Design: OLED Look

Both windows (WPF on Windows, Avalonia on macOS and Linux) follow this file.

## Idea

Show the effect. The window's color comes from one drawn dusk scene, and every profile's thumbnail is that scene run through the profile's real math. Everything around it stays quiet so it doesn't bias how the screen is judged.

## Color

| Token | Value | Use |
| --- | --- | --- |
| Paper | `#12131A` | Main surface |
| Side | `#0C0D13` | Profile list, title bar |
| Panel | `#1A1C26` | Tone curve, selected row, menus |
| Raised | `#262936` | Buttons, inputs, hover |
| Line | `#2E3141` | Hairlines, only where surfaces can't separate |
| Rail | `#3C4054` | Slider and switch tracks |
| Text | `#EEEEF4` | |
| Muted | `#A5A8BA` | Captions, never below 13 px |
| Accent | `#FFA67E` | On states, slider fill, focus ring |
| AccentInk | `#24120A` | Text on accent |

One accent, taken from the scene's horizon. No glow, no shadows: higher surfaces are lighter. Color sliders have rails that show what they do (grey to vivid, neutral to warm); tone sliders fill from zero.

## Type

System face on Windows (Segoe UI Variable), Inter elsewhere. Page title 26 semibold, section title 16 semibold, body 14, captions 13. Numbers are tabular. No italics, no uppercase labels.

## Layout

- 264 px list on the left; the page on the right. Automation and Settings sit under the list.
- Profile page: title and on/off switch, then the scene beside its tone curve, then Tone and Color in two columns.
- Other pages: one column, at most 640 px.
- 4 px spacing scale. Corners: 10 for pictures and panels, 6 for controls.

## Behavior

- Changes save themselves. Undo replaces confirmation, including for delete.
- Messages appear in the bottom bar, once, in a full sentence. No popups.
- Profiles fade over 280 ms, unless the system asks for less motion.
- Everything is reachable by keyboard, with an instant focus ring.
