# Customizable Home + full-window shell — 2026-12-02

Design canvas: https://claude.ai/artifact/RTjMAYG647FoKAMbprgNGf (page "الشاشة المخصصة · 4 أجهزة").

- [x] Core `HomeLayoutService` (`home.*` RPC) shared by browser WASM and native: 4 independent device layouts
      (phone 2 / tablet 4 / desktop 6 / wide 8 columns), mode today|custom, per-widget allowed sizes, move,
      swap, resize with collision push-down, unlimited rows (cap 200), copy between devices, reset keeps mode.
- [x] JSON export/import (`format: prayadfree.home-layout`, `version: 1`); strict validation, nothing changes on
      a bad file, devices missing from the file keep their layout. 12 Core tests incl. browser/native parity.
- [x] Home projection in both bootstraps (no Today flash for custom users).
- [x] Web: 9 widget components (ruler, sun path, next prayer, today's times, Hijri, Imsak/Iftar, tasbih counter,
      qibla, calendar month), `HomeGrid` (pointer drag: drop on widget = swap, drop on free cells = move, corner
      handle snaps to allowed sizes), Settings → Home screen editor with device tabs, library, export/import.
- [x] Shell: full window on tablet+ with side rail (md) / labelled sidebar (xl); bottom tabs phone only; RTL
      bottom tab order fixed (was reversed twice).
- [x] Desktop/wide pages: Today = large ruler (timeline includes "now"), Calendar month + day panel (+ upcoming occasions on wide), Qibla compass + side column (+ map beside on wide), Tasbih counter + per-phrase progress + Space key, Settings two-pane. Verified at 1440, 2560 and 375.
- [ ] Verify on Windows and Android builds.

Verified in browser at 1440, 1024 and 375 widths: custom mode, resize, add, drag swap, drag move, export,
import round-trip, invalid import message.
