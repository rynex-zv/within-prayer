# Windows native widgets

`WithinPrayer.WidgetProvider` is the Windows 11 Widgets Board COM provider, shipped inside the WithinPrayer MSIX
(`dotnet build WithinPrayer/WithinPrayer.csproj -c Release -f net10.0-windows10.0.19041.0 -p:WindowsPackaged=true`).

- Each Board widget shows one widget profile: a built-in Home card or one the user made in Settings → Widgets.
  The Board's **Customize** opens a chooser (`WindowsBoardCardRenderer.RenderChooser`).
- Cards are built in the provider from the app's own files in `%LOCALAPPDATA%\PrayAdFree` (`app_settings.json`,
  `widget_profiles.json`), with the same projection as the app and Android, so the Board is right while the app is
  closed. Active widgets are redrawn every 20 seconds when their card changed (prayer, countdown minute, edits).
- Hidden pieces are left out. Own colors: background and transparency exactly (a one-pixel picture behind the card);
  text light or dark; the accent becomes the nearest named Board color (Adaptive Cards have no custom text colors).
- Every Home card is a Board entry (`Package.appxmanifest` `<Definition>`s, mapped in `StartingProfile`), plus
  "My widget". Each has small, medium and large sizes.
- Drawn parts the Board cannot draw itself (qada activity grid, ruler line, sun arc, moon) are small PNG pictures
  made in Core (`WidgetPicture`); their text stays Board text.
- Tasbih `+1` and the qada taps (`+1` per prayer, full day) run in the provider (`Action.Execute`) and write the
  app's settings file.
- Log: `%LOCALAPPDATA%\PrayAdFree\logs\windows-widgets.log`.
