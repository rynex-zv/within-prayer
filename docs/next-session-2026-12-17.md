# Next session (2026-12-17)

You said "tomorrow we fix these 2 things" but didn't name them. Point at the two below, or name them.

## Open, newest first

1. **Lock screen picture doubles Samsung's clock.** A screenshot of the lock screen used as the wallpaper picture
   freezes Samsung's clock/date, the widgets and the owner line (with the street address) into the picture. The
   live ones then show on top, a line lower when a notification card is up. The picture itself is placed 1:1
   (surface 1080×2316 = screen). Options: warn when the picture is the screen's exact size, or offer a crop.
2. **Remaining-day colours not yet seen during the day.** "تلوين صلوات اليوم المتبقية" was only checked at 01:19,
   when every prayer was still to come. Check after Fajr that passed prayers turn white and the ring shortens.
3. **Prayer data can hang while the app is open.** `AndroidWidgetEnvironment.LoadPrayerDataAsync` →
   `WidgetRpcService.BuildProjection` never returns when the wallpaper loads inside the app's process.
   Worked around (the editor's cached projection + a 4 s timeout); the cause is not found.
4. **Widget editor colour picker** uses the new `ColorPicker` but hasn't been checked on the phone.
5. **Later:** Wear OS watch face, then the Apple Watch complication (needs a Mac).

## Done tonight

- Wallpaper: clock / text / highlight colours; remaining-day colouring; 24-hour-only clock; Settings-tab row.
- Shared `ColorPicker` (LTR tracks in every language, rainbow "other colour", sliders ignore vertical swipes).
- Wallpaper editor no longer saves the defaults over the saved options when touched before they load.
- `node tools/build-play-release.mjs`: one command for the Play upload (version bump, web build, signed .aab
  with `.signing/`, mapping + symbols).
