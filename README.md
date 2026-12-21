# Perch — desktop widgets for Windows

Perch puts small, live widgets ("skins") on your desktop: clock, CPU/RAM, network, drives,
now playing, weather, launcher, notes, or anything you design. Each skin is one `skin.json`
file. Edit it, save, and the widget updates instantly.

## Running it

```powershell
C:\Projects\upgrades\Perch\Perch.exe
```

- **Move** a widget by dragging it. It snaps to screen edges and other widgets (hold **Shift** to place it freely).
- **Right-click** a widget for options: lock position, layer (on desktop / normal / always on top), opacity, click-through, refresh, edit, unload.
- **Tray icon** (near the clock): load or unload skins, refresh all, reset positions, create a new skin, edit theme colors, snap on/off, **Start with Windows**, exit.
- Perch is portable. Skins, `settings.json` and `perch.log` all live next to `Perch.exe`.
- **Themes:** tray → **Theme** switches every widget at once: **Liquid Glass Dark**, **Liquid Glass Light**, **Midnight** or **Terminal**. **Clear glass** (same menu) makes the glass more see-through.
- **Looks:** inside each theme, every widget has several designs (e.g. the Liquid Glass clock: Glass Numerals, Digital, Analog, Stacked, Capsule). Right-click a widget → **Look**, or tray → Widgets → (widget). Right-click → **Theme** gives one widget its own theme.
- `Perch.exe --snapshot gallery.png [Widget|all] [Theme|all] [clear]` renders looks over your wallpaper into one image, e.g. `--snapshot clock.png Clock LiquidGlassLight`.

Rebuild after changing the source with `.\build.ps1`. It adds new skins and looks to `Perch\Skins` but never overwrites a file that already exists there.

## Included widgets and themes

Widgets: **Clock**, **System** (CPU/RAM), **Network**, **NowPlaying** (Spotify / browser / Media Player, with controls),
**Weather** (location in `Skins\Weather\_variables.json`), **Drives**, **Launcher**, **Notes** (`Skins\Notes\notes.txt`).
Clock, System, Network, NowPlaying and Weather load on first run; the rest are in tray → Widgets.

| Theme | Style | Looks per widget |
|---|---|---|
| Liquid Glass Dark | real glass that bends the wallpaper at its edges, dimmed, white text | Clock 5 · System 4 · Network 3 · NowPlaying 3 · Weather 4 · Drives 2 · Launcher 3 · Notes 2 |
| Liquid Glass Light | the same looks as brighter frosted glass with dark text | same as Dark |
| Midnight | solid dark panels, cyan/violet accents | Clock 5 · System 5 · Network 4 · NowPlaying 3 · Weather 4 · Drives 2 · Launcher 4 · Notes 3 |
| Terminal | green on black, monospaced | Window and Prompt for every widget |

**About the glass.** Liquid Glass follows Apple's description of its Liquid Glass material (WWDC 2025): instead of
just blurring, the glass *lenses* the wallpaper behind it. Inside a curved rim, each pixel samples the wallpaper bent toward
the center by Snell's-law refraction, with a rim highlight on the side facing the light and a faint one opposite.
The glass dims (Dark) or brightens (Light) more or less depending on how bright the wallpaper behind it is, so text
stays readable. Corners are concentric, and things sitting on the glass use light fills rather than more glass.
Perch reads your actual wallpaper (per monitor, including Fill/Fit/Span/Tile and slideshows), so the glass matches
what's behind it. Widgets set to "Always on top" over other windows still show the wallpaper, not the window.
## Writing a skin

Make a folder in `Skins\` containing `skin.json` (or use tray → **Create new skin…**).
`//` comments and trailing commas are allowed.

```jsonc
{
  "title": "My Skin",
  "width": 260, "height": 120,
  "x": -300, "y": 40,           // default position; negative = measured from the right/bottom edge
  "updateMs": 1000,             // how often the widget redraws
  "autoLoad": false,            // load on first run?
  "background": { "color": "$panel", "radius": 14, "border": "$border" },
  "variables": { "pad": "18" }, // use as $pad anywhere
  "measures": {
    "cpu":  { "type": "cpu" },
    "time": { "type": "time" }
  },
  "elements": [
    { "type": "text", "x": "$pad", "y": 14, "text": "CPU {cpu:0}%  ·  {time:h:mm tt}" },
    { "type": "bar",  "x": "$pad", "y": 88, "w": "$width - $pad * 2", "h": 8, "measure": "cpu", "warnAt": 90 }
  ]
}
```

### Colors and fonts

Change a theme's colors with tray → Theme → **Edit this theme…** (opens `Skins\_themes\<theme>.json`); every widget restyles
when you save. Fonts shared by all themes are in `Skins\_theme.json` (tray → Edit shared colors…). Colors may be
`#RRGGBB`, `#AARRGGBB` (AA = opacity) or `r,g,b[,a]`. Icon glyphs come from the Segoe Fluent Icons font, written as `"\uE713"`.
## Troubleshooting

- **A widget turned red:** its skin.json has a mistake. The red box says what and where. Fix it and save.
- **A widget is off-screen:** tray → Reset positions.
- **A widget ignores the mouse:** you turned on click-through. Use tray → Turn off click-through.
- Errors are also written to `perch.log`.

## Source layout

```
src/Perch/
  Program.cs     entry point, single-instance, --snapshot
  PerchHost.cs   skin loading, themes, tray menu, settings, hot reload, snapping, click actions
  SkinWindow.cs  transparent per-skin window, desktop layer, dragging
  Skin.cs        skin.json parsing and drawing
  Measures.cs    data sources (cpu, memory, disk, network, battery, uptime, time, file, weather, media)
  Elements.cs    visuals (text, rect, bar, ring, circle, hand, ticks, graph, image, line) and {placeholder} formatting
  Infra.cs       variables, arithmetic, colors, formatting, Win32 interop
  Themes.cs      themes (_themes\*.json) and picking each widget's look
  Glass.cs       liquid-glass material: wallpaper backdrop, refraction, rim light
  Snapshot.cs    renders looks to a PNG gallery over your wallpaper
  Skins/         default skins (copied into Perch\Skins by build.ps1)
```
