# Perch — desktop widgets for Windows

Perch puts small, live widgets ("skins") on your desktop: clock, CPU/RAM, network, drives,
now playing, weather, launcher, notes, or anything you design. Each skin is one `skin.json`
file. Edit it, save, and the widget updates instantly.

## Installing

**[Download the latest version](https://github.com/WammumTy/upgrades/releases/latest)**: get `PerchSetup-<version>.exe` under **Assets** and run it. It asks where to install and whether Perch should **run at startup**, then opens it.
Nothing else is needed, and there is no administrator prompt because it installs for the current user only.
Needs 64-bit Windows 11, or Windows 10 version 2004 or newer.

- **"Windows protected your PC":** the installer isn't code-signed, so SmartScreen warns about it. Choose **More info → Run anyway** if you trust where you got it.
- **Startup:** change your answer any time with tray → **Start with Windows**.
- **Updating:** run the newer setup file. Widgets, looks and notes you've edited are kept; untouched ones are refreshed.
- **Uninstalling:** Windows Settings → Apps → Perch. Your widgets and settings are kept unless you tick the box to delete them.
- **Unattended:** `PerchSetup.exe /silent /startup=yes|no [/desktop=yes|no] [/dir="C:\Folder\Perch"]`, and `Uninstall.exe /silent [/deletedata]`.

Perch goes online only for weather: the Weather widget sends its coordinates to [Open-Meteo](https://open-meteo.com), and the city search sends what you type there.

## Using it

- **Move** a widget by dragging it. It snaps to screen edges and other widgets (hold **Shift** to place it freely).
- **Right-click** a widget for options: lock position, layer (on desktop / normal / always on top), opacity, click-through, refresh, edit, unload.
- **Tray icon** (near the clock): load or unload skins, refresh all, reset positions, create a new skin, edit theme colors, snap on/off, **Start with Windows**, exit.
- **Weather:** click the Weather widget the first time, or use tray → **Set weather location…**, to search for your city.
- **Where your files are:** installed, `Skins`, `settings.json` and `perch.log` are in `%APPDATA%\Perch` (tray → Open skins folder). A copy built with `build.ps1` is portable and keeps them next to `Perch.exe`.
- **Themes:** tray → **Theme** switches every widget at once: **Liquid Glass Dark**, **Liquid Glass Light**, **Midnight** or **Terminal**. **Clear glass** (same menu) makes the glass more see-through.
- **Looks:** inside each theme, every widget has several designs (e.g. the Liquid Glass clock: Glass Numerals, Digital, Analog, Stacked, Capsule). Right-click a widget → **Look**, or tray → Widgets → (widget). Right-click → **Theme** gives one widget its own theme.
- `Perch.exe --snapshot gallery.png [Widget|all] [Theme|all] [clear]` renders looks over your wallpaper into one image, e.g. `--snapshot clock.png Clock LiquidGlassLight`.


## Included widgets and themes

Widgets: **Clock**, **System** (CPU/RAM), **Network**, **NowPlaying** (Spotify / browser / Media Player, with controls),
**Weather** (location saved in `Skins\Weather\_variables.json`), **Drives**, **Launcher**, **Notes** (`Skins\Notes\notes.txt`).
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

### Themes and looks

```
Skins\
  _theme.json              fonts and anything shared by every theme
  _themes\LiquidGlassDark.json   a theme: name, order, variables ("looks" says which folder its looks are in)
  Clock\
    LiquidGlass\Analog.json  a look of the Clock for the Liquid Glass themes
    Midnight\Digital.json    a look for Midnight
    _variables.json          (optional) variables shared by all of this widget's looks
```

- Each theme file sets the same tokens so looks work in any theme: `$text`, `$dim`, `$faint`, `$fill`, `$hover`,
  `$accent`, `$accent2`, `$warn`, `$onAccent`, `$radius`, `$innerRadius`, `$shadow`, `$wallText` (text straight on the wallpaper).
- A theme can reuse another's looks with `"looks": "LiquidGlass"` or `"extends": "OtherTheme"` (inherits its variables too).
- In a look, `"look": "Name"` is the menu label and `"order": 1` puts it first (the first look is the default).
- To add a look, copy one in the theme folder, rename it, edit it. To add a theme, add a `_themes\Name.json` and a
  `Name` folder in each widget. Skins with plain `skin.json` files and no theme folders still work.

### Glass

Use `"material": "glass"` on a background or a text element:

```jsonc
"background": { "material": "glass", "radius": 28 },
{ "type": "text", "text": "{time:h:mm}", "size": 110, "weight": "bold", "material": "glass" }
```

Options (on the background/element, or as theme variables with a `glass` prefix, e.g. `glassBlur`):
`variant` (regular/clear), `mode` (dark/light), `blur`, `saturation`, `lift` (white wash), `dim`, `adaptive` (0 = no auto dim/brighten),
`refraction` (how far the rim bends the wallpaper), `bezel` (rim width), `highlight`, `lightAngle` (-90 = from above),
`dispersion`, `edge`, `tint` + `tintAmount` (colored glass, e.g. the amber Sticky note), `opacity`.

Numbers may be arithmetic: `"$width - 20"`, `"($c1 + 32) * 2"`. `$width` and `$height` are always defined.

### Text placeholders

`{measure}` · `{measure.field}` · `{measure:format}` · `{measure.field:format}`

Formats: any .NET number/date format (`0`, `0.0`, `h:mm tt`, `dddd, MMMM d`, `HH:mm:ss`), or
`bytes` (1.2 GB), `rate` (1.2 MB/s), `duration` (seconds → 2d 3h 4m), `upper`, `lower`.
Every measure also has the fields `value`, `percent`, `max` and `error`.

### Measures (data)

| type | value | fields | options |
|---|---|---|---|
| `cpu` | usage % | `cores` | `core` (0-based, one core only) |
| `memory` | used % | `used`, `free`, `total` (bytes) | |
| `disk` | used % | `used`, `free`, `total`, `label`, `name`, `format`, `present` | `drive` ("C:") |
| `network` | bytes/s (auto-scaling) | `in`, `out`, `total`, `receivedTotal`, `sentTotal` | `direction` (in/out/total), `interface` (name contains) |
| `battery` | charge % | `present`, `charging`, `plugged`, `status`, `remaining` | |
| `uptime` | seconds | `days`, `hours`, `minutes` (shows "2d 3h 4m") | |
| `time` | second (0–59) | `hour`, `hour12`, `minute`, `second`, `secondf`, `minutef`, `hourf` (0–12 with fraction, for analog hands), `hour24f`, `dayProgress`, `dayOfYear` (format the measure itself: `{time:h:mm}`) | `timezone` ("Pacific Standard Time", "Europe/London") |
| `file` | length | `lines` (shows the file's text) | `path` (relative to skin folder ok), `maxChars`, `emptyText` |
| `weather` | temperature | `temp`, `feels`, `high`, `low`, `humidity`, `wind`, `windUnit`, `unit`, `desc`, `icon` (filled), `glyph` (outline, use font "Segoe UI Symbol, Segoe Fluent Icons, Segoe MDL2 Assets"), `updated`, `loaded`, `day1Name`…`day3Name`, `dayNHigh`, `dayNLow`, `dayNIcon`, `dayNGlyph`, `dayNDesc` | `latitude`, `longitude` (decimal, or straight from Google Maps like `40°42'46.0"N`), `units` (fahrenheit/celsius) |
| `media` | track progress % | `title`, `artist`, `album`, `app`, `status`, `playing`, `playIcon`, `position`, `duration` | `emptyText` |

All measures accept `interval` (ms between updates), `min` and `max`.
Weather comes from [Open-Meteo](https://open-meteo.com) (free, no key) and refreshes every 15 minutes.
By default the network measure ignores VPN and virtual adapters, because their traffic is already counted on your real adapter.

### Elements (visuals)

Common options for every element: `onClick`, `tooltip` (placeholders allowed), `hoverColor`, and `showIf` (hidden when the text is empty, `0`, `no` or `false`, e.g. `"showIf": "{media.duration}"`).

| type | key options |
|---|---|
| `text` | `x`, `y`, `text`, `size`, `color`, `font`, `weight` (thin…black or 100–900), `bold`, `italic`, `align` (left/center/right; without `w`, `x` is the anchor point), `w`/`h` (box with ellipsis), `wrap`, `lineHeight`, `shadow` (true or a color), `transform` (upper/lower) |
| `rect` | `x`, `y`, `w`, `h`, `color`, `color2` + `gradientAngle`, `radius`, `stroke`, `strokeWidth` |
| `bar` | `x`, `y`, `w`, `h`, `measure`, `field`, `min`, `max`, `color`, `color2`, `bg`, `radius`, `vertical`, `segments` + `gap` (LED-style blocks), `warnAt` (% full), `warnColor` |
| `ring` | `x`, `y` (center), `radius`, `thickness`, `measure`, `field`, `min`, `max`, `start` (deg, −90 = top), `sweep` (deg), `color`, `color2`, `bg`, `round`, `dash` ("0.2 1.6" = dotted), `warnAt`, `warnColor` |
| `circle` | `x`, `y` (center), `radius`, `color`, `color2`, `stroke`, `strokeWidth` |
| `hand` | clock/gauge needle: `x`, `y` (pivot), `length`, `tail`, `thickness`, `measure`, `field`, `min`, `max`, `start`, `sweep`, `color`, `cap`, `capColor`, `round`, `shadow` |
| `ticks` | dial marks: `x`, `y`, `radius`, `count`, `start`, `sweep`, `length`, `thickness`, `majorEvery`, `majorLength`, `majorThickness`, `color`, `majorColor`, `dots`; with a `measure` they light up in `activeColor` like a gauge |
| `graph` | `x`, `y`, `w`, `h`, `measure` or `measures` [..], `color` or `colors` [..], `fill`, `thickness`, `points`, `autoscale`, `min`, `max`, `grid`, `bg`, `radius` |
| `image` | `x`, `y`, `path` (relative to skin folder), `w`, `h`, `opacity` |
| `line` | `x1`, `y1`, `x2`, `y2`, `color`, `thickness` |

### Click actions (`onClick`)

- A program, file, folder or URL: `"calc.exe"`, `"C:\\Users"`, `"https://example.com"`, `"notes.txt"` (relative to the skin), `"shell:Downloads"`, `"ms-settings:"`. Add arguments with quotes: `"\"C:\\path\\app.exe\" --flag"`.
- `media:playpause`, `media:next`, `media:prev`, `media:play`, `media:pause`, `media:stop`
- `perch:refresh`, `perch:refreshall`, `perch:unload`, `perch:edit`, `perch:toggle:SkinName`, `perch:load:SkinName`, `perch:unload:SkinName`

### Colors and fonts

Change a theme's colors with tray → Theme → **Edit this theme…** (opens `Skins\_themes\<theme>.json`); every widget restyles
when you save. Fonts shared by all themes are in `Skins\_theme.json` (tray → Edit shared colors…). Colors may be
`#RRGGBB`, `#AARRGGBB` (AA = opacity) or `r,g,b[,a]`. Icon glyphs come from the Segoe Fluent Icons font, written as `"\uE713"`.

## Troubleshooting

- **A widget turned red:** its skin.json has a mistake. The red box says what and where. Fix it and save.
- **A widget is off-screen:** tray → Reset positions.
- **A widget ignores the mouse:** you turned on click-through. Use tray → Turn off click-through.
- Errors are also written to `perch.log`.

## Building

- `.\build-installer.ps1` makes `dist\PerchSetup-<version>.exe`, the file to give to other people. Raise `<Version>` in `src\Perch\Perch.csproj` for each release. Publish it with `gh release create v<version> dist\PerchSetup-<version>.exe`. It refuses to build if the default Weather file has a location in it. `-ReuseApp` skips rebuilding Perch when only the installer changed.
- `.\build.ps1` makes a portable copy in `Perch\` for this PC (needs the .NET 10 Desktop Runtime). It adds new skins and looks to `Perch\Skins` but never overwrites a file that already exists there.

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
  Defaults.cs    installed copies: brings shipped skins into %APPDATA%\Perch without touching edits
  LocationDialog.cs  city search for the Weather widget
  Snapshot.cs    renders looks to a PNG gallery over your wallpaper
  Skins/         default skins
src/Setup/
  Program.cs     command line; one program is both setup and uninstaller
  Engine.cs      copying files, shortcuts, startup entry, Windows Apps entry, uninstall
  SetupWindow.xaml  the setup and uninstall windows
```
