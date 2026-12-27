# Perch — desktop widgets for Windows

Perch puts small, live widgets on your desktop: clock, CPU and memory, network, drives, now playing, weather,
launcher, notes, a Discord server, or anything you design. They share one color and one layout, so they look like a set.

![Every Liquid Glass Dark look](gallery/LiquidGlassDark.jpg)

More pictures: [Light](gallery/LiquidGlassLight.jpg) · [Midnight](gallery/Midnight.jpg) · [Terminal](gallery/Terminal.jpg) · [Clear glass in coral](gallery/LiquidGlassDark-Clear-Coral.jpg)

## Installing

**[Download the latest version](https://github.com/WammumTy/upgrades/releases/latest)**: get `PerchSetup-<version>.exe` under **Assets** and run it. It asks where to install and whether Perch should **run at startup**, then opens it.
Nothing else is needed, and there is no administrator prompt because it installs for the current user only.
Needs 64-bit Windows 11, or Windows 10 version 2004 or newer.

- **"Windows protected your PC":** the installer isn't code-signed, so SmartScreen warns about it. Choose **More info → Run anyway** if you trust where you got it.
- **Startup:** change your answer any time in Perch → **Settings**.
- **Updating:** run the newer setup file. Widgets, looks and notes you've edited are kept; untouched ones are refreshed.
- **Uninstalling:** Windows Settings → Apps → Perch. Your widgets and settings are kept unless you tick the box to delete them.
- **Unattended:** `PerchSetup.exe /silent /startup=yes|no [/desktop=yes|no] [/dir="C:\Folder\Perch"]`, and `Uninstall.exe /silent [/deletedata]`.

Perch goes online only for weather and Discord: the Weather widget sends its coordinates to [Open-Meteo](https://open-meteo.com), and the city search sends what you type there. The Discord widget asks discord.com about the one server you picked. Neither needs an account or a key.

## Using it

Click the **Perch icon** near the clock (it may be behind the ^ arrow) and the Perch popup slides up from the taskbar. Click anywhere else, press Esc or click the icon again to put it away. Right-click the icon to hide all widgets or exit.

- **Widgets:** turn each one on or off, pick its look from live previews, lock it, and set its layer and opacity. **Arrange neatly** lines them up in columns.
- **Appearance:** the theme, the color, the size and clear glass, for every widget at once.
  - *Color:* one color is used everywhere. Pick a preset, any custom color, or **Match wallpaper**. Pairs such as download and upload use a strong and a soft shade of it. Red only ever means "nearly full". Terminal has its own color, green to begin with.
- **Settings:** start with Windows, snapping, lock all, your weather city and Discord server, reset positions, and the files behind it all.

On the desktop:

- **Drag** a widget to move it. It snaps to screen edges and other widgets (hold **Shift** to place it freely).
- **Right-click** a widget for its look, layer, opacity and lock.
- **Weather:** click it the first time to search for your city.
- **Discord** shows who is online and who is in voice on one server. Click it the first time and paste an invite link, a channel link or the server's ID; after that a click opens the server in Discord. The server must have **Server Widget** turned on (Server Settings → Engagement), which lets anyone with its ID see the same. Discord updates this every five minutes and names at most 100 people. Only voice channels open to everyone are included.
- **Now Playing** follows whatever you played last. With Spotify you get the cover, shuffle, repeat, a clickable timeline, and a click on the cover opens Spotify. With YouTube, a movie or another player it shows what's playing and the buttons that player supports. There's no login: it uses Windows' own media controls, so it can't see music playing on your phone. Browsers don't tell Windows which site is playing, so Perch reads the site's name from the browser window's title when the video's tab is in front.

Everything is saved as you change it: which widgets are on, where they are, their looks and options, the theme and color, whether they are hidden, and the page the popup was on. It all comes back after a restart, and a widget on a monitor that is unplugged returns when the monitor does.

Installed, your widgets, `settings.json` and `perch.log` are in `%APPDATA%\Perch`. A copy built with `build.ps1` is portable and keeps them next to `Perch.exe`.

### Coming from Perch 1.x

Positions, notes, city and looks carry over. Looks were renamed to match each other (for example Digital → Card, Capsule → Slim, Graph → Large), and Spotify is now part of Now Playing. Files you edited yourself are kept as they are. Your old settings are saved as `settings-1.x.json`.

## Included widgets and themes

Every widget comes as **Slim**, **Card** and **Large** in every theme. The extras:

| Widget | Extra looks (not in Terminal) |
|---|---|
| Clock | Analog, Rings, Glass Numerals (Minimal in Midnight) |
| System (CPU and memory) | Gauges, LED |
| Network | Gauges |
| Weather | Glass Numerals (Minimal in Midnight) |
| Notes | Sticky |
| Now Playing, Drives, Launcher, Discord | |

| Theme | Style |
|---|---|
| Liquid Glass Dark | real glass that bends the wallpaper at its edges, dimmed, white text |
| Liquid Glass Light | the same looks as brighter frosted glass with dark text |
| Midnight | solid dark panels |
| Terminal | one color on black, monospaced |

**About the glass.** Liquid Glass follows Apple's description of its Liquid Glass material (WWDC 2025): instead of
just blurring, the glass *lenses* the wallpaper behind it. Inside a curved rim, each pixel samples the wallpaper bent toward
the center by Snell's-law refraction, with a rim highlight on the side facing the light and a faint one opposite.
The glass dims (Dark) or brightens (Light) more or less depending on how bright the wallpaper behind it is, so text
stays readable. Corners are concentric, and things sitting on the glass use light fills rather than more glass.
Perch reads your actual wallpaper (per monitor, including Fill/Fit/Span/Tile and slideshows), so the glass matches
what's behind it. Widgets set to "Always on top" over other windows still show the wallpaper, not the window.

## Writing a widget

Make a folder in `Skins\` containing `skin.json` (or use Perch → Settings → **Make your own widget**). Save it and the widget updates instantly.
`//` comments and trailing commas are allowed.

```jsonc
{
  "title": "My Widget",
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
    Midnight\Card.json       a look for Midnight
    _variables.json          (optional) variables shared by all of this widget's looks
```

- Each theme file sets the same tokens so looks work in any theme: `$text`, `$dim`, `$faint`, `$fill`, `$hover`,
  `$warn`, `$radius`, `$innerRadius`, `$shadow`, `$wallText` (text straight on the wallpaper).
- `$accent`, its soft shade `$accent2`, and `$onAccent` (text on top of it) are made from the color picked in Perch → Appearance, so use them instead of fixed colors.
- A theme can reuse another's looks with `"looks": "LiquidGlass"` or `"extends": "OtherTheme"` (inherits its variables too).
- In a look, `"look": "Name"` is the menu label and `"order": 1` puts it first (the first look is the default).
- The included looks are drawn by [tools/make-looks.py](tools/make-looks.py): heights are 76n − 12 (64, 140, 216, 292…) so columns line up with a 12 px gap.
- To add a look, copy one in the theme folder, rename it, edit it. To add a theme, add a `_themes\Name.json` and a
  `Name` folder in each widget. Widgets with plain `skin.json` files and no theme folders still work.

### Glass

Use `"material": "glass"` on a background or a text element:

```jsonc
"background": { "material": "glass", "radius": 28 },
{ "type": "text", "text": "{time:h:mm}", "size": 110, "weight": "bold", "material": "glass" }
```

Options (on the background/element, or as theme variables with a `glass` prefix, e.g. `glassBlur`):
`variant` (regular/clear), `mode` (dark/light), `blur`, `saturation`, `lift` (white wash), `dim`, `adaptive` (0 = no auto dim/brighten),
`refraction` (how far the rim bends the wallpaper), `bezel` (rim width), `highlight`, `lightAngle` (-90 = from above),
`dispersion`, `edge`, `tint` + `tintAmount` (colored glass, e.g. the Sticky note), `opacity`.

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
| `discord` | people online | `name`, `count` (short, like 12K), `voice`, `voiceText`, `voiceWho`, `quiet` (nobody in voice), `desc` (what is wrong, or empty), `setup` (no usable server yet), `loaded`, and up to nine lines `row1`…`row9`: `rowNhead`, `rowNvoice`, `rowNtext`, `rowNsub`, `rowNon`, `rowNaway` | `server` (ID) |
| `media` | track progress % | `title`, `artist`, `album`, `app`, `spotify`, `hasSpotify` (is it installed), `icon` (music or video glyph), `status`, `playing`, `playIcon`, `position`, `duration`, `idle` (no player open), `cover` (yes if there is cover art), `shuffle`, `repeat`, `repeatIcon`, `canShuffle`, `canRepeat`, `canSeek`, `canNext`, `canPrev` | `emptyText`, `app` (follow only the app whose id contains this, e.g. `"spotify"`) |

All measures accept `interval` (ms between updates), `min` and `max`.
Weather comes from [Open-Meteo](https://open-meteo.com) (free, no key) and refreshes every 15 minutes.
By default the network measure ignores VPN and virtual adapters, because their traffic is already counted on your real adapter.

### Elements (visuals)

Common options for every element: `onClick`, `tooltip` (placeholders allowed), `hoverColor`, and `showIf` (hidden when the text is empty, `0`, `no` or `false`, e.g. `"showIf": "{media.duration}"`). `hideIf` is the opposite.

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
| `image` | `x`, `y`, `path` (relative to skin folder) or `measure` (a `media` measure, to show its cover art), `w`, `h`, `opacity`, `radius` |
| `line` | `x1`, `y1`, `x2`, `y2`, `color`, `thickness` |

### Click actions (`onClick`)

- A program, file, folder or URL: `"calc.exe"`, `"C:\\Users"`, `"https://example.com"`, `"notes.txt"` (relative to the skin), `"shell:Downloads"`, `"ms-settings:"`. Add arguments with quotes: `"\"C:\\path\\app.exe\" --flag"`.
- `discord:open` opens the server the widget shows, `discord:pick` lets you choose another.
- `media:playpause`, `media:next`, `media:prev`, `media:play`, `media:pause`, `media:stop`, `media:shuffle`, `media:repeat` (all, one, off), `media:open` (brings up the player), and `media:seek` on a `bar` (jumps to where you click). They control the player the widget is showing.
- `perch:refresh`, `perch:refreshall`, `perch:unload`, `perch:edit`, `perch:toggle:SkinName`, `perch:load:SkinName`, `perch:unload:SkinName`

### Colors and fonts

The main color is picked in Perch → Appearance. For the rest (text colors, glass strength, corners), use Settings → **Edit the current theme**
(opens `Skins\_themes\<theme>.json`); every widget restyles when you save. Fonts shared by all themes are in `Skins\_theme.json`. Colors may be
`#RRGGBB`, `#AARRGGBB` (AA = opacity) or `r,g,b[,a]`. Icon glyphs come from the Segoe Fluent Icons font, written as `"\uE713"`.

## Troubleshooting

- **A widget turned red:** its file has a mistake. The red box says what and where. Fix it and save.
- **A widget is off-screen:** Perch → Settings → Reset positions.
- **A widget ignores the mouse:** turn off **Ignore the mouse** for it in Perch → Widgets.
- Errors are also written to `perch.log`.
- `Perch.exe --snapshot gallery.png [Widget|all] [Theme|all] [clear] [plain] [#color]` renders looks into one picture, over your wallpaper or (`plain`) a neutral background.

## Building

- `.\build-installer.ps1` makes `dist\PerchSetup-<version>.exe`, the file to give to other people. Raise `<Version>` in `src\Perch\Perch.csproj` for each release. Publish it with `gh release create v<version> dist\PerchSetup-<version>.exe`. It refuses to build if the default Weather file has a location in it. `-ReuseApp` skips rebuilding Perch when only the installer changed.
- `.\build.ps1` makes a portable copy in `Perch\` for this PC (needs the .NET 10 Desktop Runtime). It adds new skins and looks to `Perch\Skins` but never overwrites a file that already exists there.

## Source layout

```
src/Perch/
  Program.cs     entry point, single-instance, --snapshot
  PerchHost.cs   widget loading, themes, tray icon, settings, hot reload, snapping, click actions
  PerchWindow.cs the popup at the tray icon: Widgets, Appearance and Settings pages
  Ui.cs, Ui.xaml the style shared by the window, dialogs, menus and tray icon; live previews
  Accent.cs      the one color and the shades made from it
  Layout.cs      keeping widgets in columns
  MediaApps.cs   naming and opening the app that's playing
  Upgrade.cs     carries 1.x settings over
  SkinWindow.cs  transparent per-skin window, desktop layer, dragging
  Skin.cs        skin.json parsing and drawing
  Measures.cs    data sources (cpu, memory, disk, network, battery, uptime, time, file, weather, discord, media)
  Elements.cs    visuals (text, rect, bar, ring, circle, hand, ticks, graph, image, line) and {placeholder} formatting
  Infra.cs       variables, arithmetic, colors, formatting, Win32 interop
  Themes.cs      themes (_themes\*.json) and picking each widget's look
  Glass.cs       liquid-glass material: wallpaper backdrop, refraction, rim light
  Defaults.cs    installed copies: brings shipped skins into %APPDATA%\Perch without touching edits
  Discord.cs     the Discord server widget and its server picker
  LocationDialog.cs  city search for the Weather widget
  Snapshot.cs    renders looks to a PNG gallery over your wallpaper
  Skins/         default widgets
tools/make-looks.py  draws every included look from one layout system
src/Setup/
  Program.cs     command line; one program is both setup and uninstaller
  Engine.cs      copying files, shortcuts, startup entry, Windows Apps entry, uninstall
  SetupWindow.xaml  the setup and uninstall windows
```
