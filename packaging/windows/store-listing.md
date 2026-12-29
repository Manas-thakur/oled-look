# Microsoft Store listing

Copy each block into the field named above it. The steps are in [`STORE.md`](STORE.md).

## Store listing page (English)

### Description

```
OLED Look gives your LCD screen deeper shadows, stronger contrast and richer color. Pick a profile and your whole screen changes: movies, games, photos and the desktop.

It can't turn an LCD into a real OLED. The backlight stays on, so black is still dark grey in a dark room. What it can do is make a flat, washed-out picture look a lot better.

START WITH A PROFILE
Five are ready to use: OLED look for every day, OLED deep for stronger contrast, Movie night, Reading with warm and soft color, and Dark games, which lifts shadows so you can see what is hiding in them. Change any of them, or make your own.

SEE WHAT YOU ARE CHANGING
Each profile shows a preview, a check for near-black detail and its tone curve. Hold a button to compare with your original colors.

LET IT SWITCH FOR YOU
Start a profile at a set time, such as Reading at 21:00. Or use one only while a certain app or game is in front.

STAYS OUT OF THE WAY
OLED Look sits next to the clock. Switch profiles from there, or with a keyboard shortcut from any app. Quitting puts your original colors back.

FREE AND PRIVATE
There are no ads, accounts, purchases or tracking. The app is open source under the MIT license.

GOOD TO KNOW
- Brightness control works on built-in laptop screens.
- Saturation and extra dimming can't be used at the same time as Windows Magnifier or color filters.
- Windows doesn't include these color changes in screenshots.
- If you use HDR or Night light, try OLED Look with them off first, because they change the same colors.
```

### Short description

```
Make your LCD screen look richer: deeper shadows, stronger contrast and more color, with profiles for movies, games and reading. Free, with no ads or tracking.
```

### What's new in this version

Leave this empty the first time.

### Product features

One per line:

```
Five ready-made profiles, and as many of your own as you like
Contrast, shadows, saturation, warmth and extra dim
Live preview and before/after comparison
Profiles that start at a set time
Profiles for a certain app or game
Keyboard shortcuts that work from any app
Works on every connected screen
Export and import profiles
Puts your original colors back when you quit
Free and open source, with no ads or tracking
```

### Screenshots

Upload these from [`docs/store`](../../docs/store), in this order:

| File | Caption |
| --- | --- |
| `1-before-after.png` | `Before and after, with the OLED deep profile (simulated, because screenshots can't capture the effect)` |
| `2-profile.png` | `Adjust contrast, shadows, color and warmth, and see the result as you go` |
| `3-automation.png` | `Switch profiles at set times, or while an app or game is in front` |
| `4-everyday.png` | `OLED look, the profile for every day` |

### Store logos

*1:1 App tile icon (300 x 300)*: `icon-300.png` from the same folder.

### Copyright and trademark info

```
Copyright (c) 2026 Manas-thakur. MIT License.
```

## Properties page

| Field | Answer |
| --- | --- |
| Category | Utilities + tools |
| Does this product access, collect or transmit personal information? | No |
| Privacy policy | `https://github.com/Manas-thakur/oled-look/blob/main/PRIVACY.md` |
| Website | `https://github.com/Manas-thakur/oled-look` |
| Support contact info | `https://github.com/Manas-thakur/oled-look/issues` |

## Pricing and availability page

Price: **Free**. Leave everything else as it is.

## Age ratings page

Choose the type for a utility or tool, not a game. The app has no violence, sexual content, gambling, drugs, bad language, purchases, ads, web browser, chat, shared content or location, so each of those answers is **No**.

## Submission options page

### Why do you need the runFullTrust capability?

```
OLED Look is a classic Windows desktop app (WPF, .NET Framework 4.8). Its one job is to adjust how the screen shows color. It uses these Win32 functions, which are only available to a full-trust desktop app:
- SetDeviceGammaRamp and GetDeviceGammaRamp, to change the screen's tone curve and to put the original back.
- The Magnification API (MagSetFullscreenColorEffect), for saturation and extra dimming.
- RegisterHotKey, for keyboard shortcuts.
- The name of the app in front, only when the user turns on profiles for apps. It is not stored or sent.
The app doesn't need administrator rights, installs no driver or service, and makes no network connections of its own in the Store version.
```

### Notes for certification

```
No account or setup is needed.
1. Start OLED Look. The window opens and the "OLED look" profile is applied to the screen at once.
2. Choose "OLED deep" on the left for a stronger, easy to see change. Hold "Hold to compare" to see the original colors.
3. The switch at the top right turns the effect off and on.
4. Closing the window keeps the app running next to the clock, on purpose. To end it, open Settings and choose "Quit and restore display". The original colors come back.
Please judge the effect on a real screen: screenshots and remote desktop sessions don't show it.
Source code: https://github.com/Manas-thakur/oled-look
```
