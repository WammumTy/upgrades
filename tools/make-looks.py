"""Draws every built-in look from one layout system, so they all match. Each theme turns the same layouts into its own style (restyle). Run from anywhere:  python tools/make-looks.py

It rewrites src/Perch/Skins/<Widget>/<Theme>/*.json. Change the design here, not in those files.
  heights   76n - 12  (64, 140, 216, 292...), so stacked widgets with a 12 px gap line up across columns
  margins   20        text sizes  11 caption, 13 body, 16 title, 28 number, 64 hero
  color     $accent, and its soft shade $accent2 for the second of a pair; $warn only for "nearly full"
"""
import json, os, re

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'Perch', 'Skins')
CAP, BODY, TITLE, NUM, HERO = 11, 13, 16, 28, 64
GLYPHS = 'Segoe UI Symbol, Segoe Fluent Icons, Segoe MDL2 Assets'
H = lambda n: 76 * n - 12
POS = {'Clock': (-312, 12), 'System': (-312, 164), 'Network': (-312, 316), 'NowPlaying': (-624, 12), 'Weather': (-624, 240),
       'Drives': (-624, 392), 'Notes': (-624, 544), 'Launcher': (-936, 12), 'Discord': (-936, 240),
       'Visualizer': (-936, 392), 'Calendar': (-936, 544), 'Countdown': (-936, 772), 'FocusTimer': (-1248, 12), 'WorldClock': (-1248, 164),
       'Photos': (-1248, 316), 'Graphics': (-1248, 544), 'Volume': (-1248, 696), 'ToDo': (-1560, 12)}
AUTO = {'Clock', 'System', 'Network', 'NowPlaying', 'Weather'}
TITLES = {'NowPlaying': 'Now Playing', 'FocusTimer': 'Focus Timer', 'WorldClock': 'World Clock', 'ToDo': 'To Do'}
ICON = {'Clock': '\uE823', 'System': '\uE950', 'Network': '\uE968', 'NowPlaying': '\uE8D6', 'Weather': '\uE707', 'Drives': '\uEDA2',
        'Notes': '\uE70B', 'Launcher': '\uE8FC', 'Discord': '\uE8F2',
        'Visualizer': '\uE9D9', 'Calendar': '\uE787', 'Countdown': '\uE81C', 'FocusTimer': '\uE916', 'WorldClock': '\uE774', 'Photos': '\uE91B', 'Graphics': '\uE7F4', 'Volume': '\uE767', 'ToDo': '\uE9D5'}
WEATHER = {'weather': {'type': 'weather', 'latitude': '$latitude', 'longitude': '$longitude', 'units': '$units'}}

STYLE = 'LiquidGlass'   # the theme being drawn: most looks are the same layout, turned into each theme's style by restyle()

# ------------------------------------------------------------------ building blocks

def T(x, y, text, size=BODY, color='$text', **k): return dict(type='text', x=x, y=y, text=text, size=size, color=color, **k)
def I(x, cy, glyph, size=14, color='$accent', **k): return T(x, cy - size / 2, glyph, size, color, align='center', font='$icons', **k)
def SB(x, y, text, size=BODY, **k): return T(x, y, text, size, weight='semibold', **k)
def C(x, y, r, **k): return dict(type='circle', x=x, y=y, radius=r, **k)
def R(x, y, w, h, r=0, **k): return dict(type='rect', x=x, y=y, w=w, h=h, radius=r, **k)
def BAR(x, y, w, m, color='$accent', **k): return dict(type='bar', x=x, y=y, w=w, h=6, measure=m, color=color, bg='$faint', **k)
def RING(x, y, r, th, m, color='$accent', **k): return dict(type='ring', x=x, y=y, radius=r, thickness=th, measure=m, color=color, bg='$faint', **k)
def GRAPH(y, h, *ms): return dict(type='graph', x=20, y=y, w=260, h=h, measures=list(ms), colors=['$accent', '$accent2'], fill=True, thickness=1.6, points=60, bg='$fill', radius=12)

def head(widget, title, right=None, **k):
    if STYLE == 'Terminal': return [dict(e, w=226) for e in th(COMMANDS[widget])]
    return [I(27, 26, ICON[widget]), SB(42, 17, title, w=130 if right else 200, **k)] + ([T(280, 19, right, CAP, '$dim', align='right')] if right else [])

def row(y, label, value, m, color='$accent', **k):
    return [T(20, y, label, **k), SB(280, y, value, align='right', **k), BAR(20, y + 23, 260, m, color, **k)]

def dial(x, m, value, label, sub, color='$accent', size=NUM, click=None, **k):
    e = [R(x - 62, 42, 124, 150, 14, hoverColor='$fill', onClick=click[0], tooltip=click[1], **k)] if click else []
    if STYLE == 'Retro':  # a needle instead of a ring
        return e + [RING(x, 100, 48, 6, m, color, start=150, sweep=240, **k), dict(type='ticks', x=x, y=100, radius=41, count=9, start=150, sweep=240, length=5, thickness=1.6, color='$dim', **k),
                    dict(type='hand', x=x, y=100, start=150, sweep=240, measure=m, length=34, tail=7, thickness=2.6, color='$text', cap=5, capColor='$text', **k),
                    SB(x, 122, value, min(size, TITLE), align='center', **k), SB(x, 152, label, align='center', **k), T(x, 171, sub, CAP, '$dim', align='center', **k)]
    return e + [RING(x, 100, 44, 8, m, color, **k), SB(x, 100 - size * .68, value, size, align='center', **k),
                SB(x, 152, label, align='center', **k), T(x, 171, sub, CAP, '$dim', align='center', **k)]

def mini(x, m, inside, value, label, color='$accent', **k):
    return [RING(x, 32, 17, 4, m, color, **k), inside, SB(x + 27, 11, value, TITLE, **k), T(x + 27, 34, label, CAP, '$dim', **k)]

def button(x, cy, r, glyph, size, act, tip, **k):
    return [C(x, cy, r, hoverColor='$hover', onClick=act, tooltip=tip, **k), I(x, cy, glyph, size, '$text', **k)]

# ------------------------------------------------------------------ Now Playing (Spotify, YouTube, movies, anything)

NP = {'np': {'type': 'media', 'interval': 500, 'emptyText': 'Nothing playing'}}
ON, IDLE = dict(showIf='{np.app}'), dict(hideIf='{np.app}')

def np_art(x, y, s, r, gs):
    k = dict(onClick='media:open', tooltip='Open {np.app}')
    return [R(x, y, s, s, r, color='$fill', **k), I(x + s / 2, y + s / 2, '{np.icon}', gs, hideIf='{np.cover}'),
            dict(type='image', x=x, y=y, w=s, h=s, measure='np', radius=r, **k)]

def np_head(): return [I(27, 26, '{np.icon}'), SB(42, 17, '{np.app}', w=200), SB(42, 17, 'Now Playing', **IDLE)]

def np_text(x, y, w, size=TITLE):
    return [SB(x, y, '{np.title}', size, w=w, tooltip='{np.title}  {np.artist}'), T(x, y + size * 1.45, '{np.artist}', BODY, '$dim', w=w),
            T(x, y + size * 1.45, 'Play something in any app', BODY, '$dim', w=w, **IDLE)]

def np_line(y):
    return [BAR(20, y, 260, 'np', onClick='media:seek', tooltip='Click to jump', showIf='{np.canSeek}'),
            BAR(20, y, 260, 'np', showIf='{np.duration}', hideIf='{np.canSeek}'),
            T(20, y + 11, '{np.position}', CAP, '$dim'), T(280, y + 11, '{np.duration}', CAP, '$dim', align='right')]

def np_toggle(x, cy, glyph, name, can, tip):
    return [C(x, cy, 16, hoverColor='$hover', onClick='media:' + name, tooltip=tip, showIf='{np.%s}' % can),
            I(x, cy, glyph, 14, '$dim', showIf='{np.%s}' % can, hideIf='{np.%s}' % name), I(x, cy, glyph, 14, showIf='{np.%s}' % name),
            C(x, cy + 12, 1.5, color='$accent', showIf='{np.%s}' % name)]

def np_open(x, cy, w, text='Open Spotify'):
    k = dict(showIf='{np.hasSpotify}', hideIf='{np.app}')
    return [R(x, cy - 16, w, 32, 16, color='$accent', hoverColor='$text', onClick='media:open', tooltip='Open Spotify', **k),
            SB(x + w / 2, cy - 9, text, color='$onAccent', align='center', **k)]

def np_controls(cy):
    return (np_toggle(38, cy, '\uE8B1', 'shuffle', 'canShuffle', 'Shuffle')
            + button(94, cy, 18, '\uE892', 16, 'media:prev', 'Previous', showIf='{np.canPrev}')
            + [C(150, cy, 20, color='$accent', hoverColor='$text', onClick='media:playpause', tooltip='Play / pause', **ON), I(150.5, cy, '{np.playIcon}', 16, '$onAccent', **ON)]
            + button(206, cy, 18, '\uE893', 16, 'media:next', 'Next', showIf='{np.canNext}')
            + np_toggle(262, cy, '{np.repeatIcon}', 'repeat', 'canRepeat', 'Repeat: all, one, off') + np_open(82, cy, 136))

def now_playing():
    yield 'Slim', H(1), NP, np_art(12, 12, 40, 6, 16) + [
        SB(64, 12, '{np.title}', w=138, tooltip='{np.title}  {np.artist}'), T(64, 33, '{np.artist}', CAP, '$dim', w=138), T(64, 33, 'Now Playing', CAP, '$dim', **IDLE),
        dict(RING(232, 32, 17, 3, 'np'), **ON), C(232, 32, 13, hoverColor='$hover', onClick='media:playpause', tooltip='Play / pause', **ON), I(232.5, 32, '{np.playIcon}', 12, '$text', **ON),
        ] + button(270, 32, 15, '\uE893', 14, 'media:next', 'Next', showIf='{np.canNext}') + np_open(218, 32, 66, 'Open'), 'a mini player with a progress ring', {}
    yield 'Card', H(3), NP, np_head() + np_art(20, 46, 56, 6, 20) + np_text(88, 50, 192) + np_line(118) + np_controls(174), 'cover, song, timeline and controls', {}
    yield 'Large', H(6), NP, np_head() + np_art(20, 46, 260, 8, 64) + np_text(20, 314, 260) + np_line(364) + np_controls(410), 'the whole cover, big', {}

# ------------------------------------------------------------------ the other widgets

CPU = {'cpu': {'type': 'cpu'}, 'mem': {'type': 'memory'}, 'up': {'type': 'uptime'}}
NET = {'down': {'type': 'network', 'direction': 'in'}, 'up': {'type': 'network', 'direction': 'out'}, 'net': {'type': 'network'}}
DISK = {'c': {'type': 'disk', 'drive': 'C:'}, 'd': {'type': 'disk', 'drive': 'D:'}}
HASD = dict(showIf='{d.present}')
TIME = {'time': {'type': 'time'}}
NOTES = {'notes': {'type': 'file', 'path': 'notes.txt', 'emptyText': 'Click to write a note.'}}
APPS = [('Documents', '\uE8A5', 'shell:Personal'), ('Downloads', '\uE896', 'shell:Downloads'), ('Pictures', '\uE91B', 'shell:My Pictures'), ('This PC', '\uE7F8', 'shell:MyComputerFolder'),
        ('Calculator', '\uE8EF', 'calc.exe'), ('Terminal', '\uE756', 'wt.exe'), ('Settings', '\uE713', 'ms-settings:'), ('Recycle Bin', '\uE74D', 'shell:RecycleBinFolder')]

def system():
    yield 'Slim', H(1), CPU, mini(32, 'cpu', I(32, 32, '\uE950', 12, '$text'), '{cpu:0}%', 'CPU') + mini(174, 'mem', I(174, 32, '\uE964', 12, '$text'), '{mem:0}%', 'Memory', '$accent2'), 'two small rings', {}
    yield 'Card', H(2), CPU, head('System', 'System', 'up {up}') + row(47, 'CPU', '{cpu:0}%', 'cpu', warnAt=90) + row(91, 'Memory', '{mem.used:bytes}  \u00B7  {mem:0}%', 'mem', '$accent2', warnAt=90), 'CPU and memory bars', {}
    yield 'Large', H(4), CPU, head('System', 'System', 'up {up}') + dial(82, 'cpu', '{cpu:0}%', 'CPU', '{cpu.cores} threads') + dial(218, 'mem', '{mem:0}%', 'Memory', '{mem.used:bytes} of {mem.total:bytes}', '$accent2') + [dict(GRAPH(196, 76, 'cpu', 'mem'), min=0, max=100)], 'rings and history', {}

def network():
    yield 'Slim', H(1), NET, mini(32, 'down', I(32, 32, '\uE896', 12, '$text'), '{down}', 'Download') + mini(174, 'up', I(174, 32, '\uE898', 12, '$text'), '{up}', 'Upload', '$accent2'), 'two small rings', {}
    yield 'Card', H(2), NET, head('Network', 'Network', '{net.receivedTotal:bytes} since start') + row(47, 'Download', '{down}', 'down') + row(91, 'Upload', '{up}', 'up', '$accent2'), 'download and upload bars', {}
    yield 'Large', H(4), NET, head('Network', 'Network', 'since start') + dial(82, 'down', '{down}', 'Download', '{net.receivedTotal:bytes}', size=BODY) + dial(218, 'up', '{up}', 'Upload', '{net.sentTotal:bytes}', '$accent2', size=BODY) + [GRAPH(196, 76, 'down', 'up')], 'rings and history', {}

def drives():
    s = lambda x, m, letter, col, **k: [R(x - 24, 8, 134, 48, 24, hoverColor='$fill', onClick=letter + ':\\', tooltip='Open %s:' % letter, **k)] + mini(x, m, SB(x, 23, letter, align='center', **k), '{%s:0}%%' % m, '{%s.free:bytes} free' % m, col, **k)
    yield 'Slim', H(1), DISK, s(32, 'c', 'C', '$accent') + s(174, 'd', 'D', '$accent2', **HASD), 'two small rings', {}
    r = lambda y, m, letter, col, **k: [R(12, y - 5, 276, 40, 12, hoverColor='$fill', onClick=letter + ':\\', tooltip='Open %s:' % letter, **k)] + row(y, '%s:  {%s.label}' % (letter, m), '{%s.free:bytes} free' % m, m, col, warnAt=90, **k)
    yield 'Card', H(2), DISK, head('Drives', 'Drives') + r(47, 'c', 'C', '$accent') + r(91, 'd', 'D', '$accent2', **HASD), 'a bar per drive', {}
    yield 'Large', H(3), DISK, head('Drives', 'Drives') + drive_dial(82, 'c', 'C', '$accent') + drive_dial(218, 'd', 'D', '$accent2', **HASD), 'a ring per drive', {}

def drive_dial(x, m, letter, col, **k):
    e = dial(x, m, '{%s:0}%%' % m, '%s:  {%s.label}' % (letter, m), '{%s.free:bytes} free' % m, col, click=(letter + ':\\', 'Open %s:' % letter), **k)
    next(i for i in e if i['type'] == 'ring')['warnAt'] = 90
    return e

def clock():
    hands = lambda x, y: [dict(type='hand', x=x, y=y, measure='time', field=f, max=m, length=l, tail=0, thickness=2, color=c, round=True) for f, m, l, c in (('hourf', 12, 7, '$text'), ('minutef', 60, 11, '$text'))]
    yield 'Slim', H(1), TIME, [C(32, 32, 17, color='$fill'), dict(type='ring', x=32, y=32, radius=17, thickness=3, measure='time', field='second', max=60, color='$accent', bg='$faint')] + hands(32, 32) + [SB(60, 12, '{time:h:mm}', NUM), SB(280, 12, '{time:dddd}', align='right'), T(280, 34, '{time:MMMM d}', CAP, '$dim', align='right')], 'time and date in one line', {}
    yield 'Card', H(2), TIME, head('Clock', '{time:dddd}', '{time:MMMM d}') + [SB(17, 41, '{time:h:mm}', HERO), SB(280, 64, '{time:tt}', align='right'), SB(280, 84, ':{time:ss}', color='$accent', align='right')], 'the time, large', {}
    yield 'Large', H(4), TIME, head('Clock', '{time:dddd}', '{time:MMMM d}') + [T(16, 32, '{time:%h}', 100, weight='bold'), T(16, 128, '{time:mm}', 100, '$accent', weight='bold'), SB(280, 72, '{time:tt}', TITLE, align='right'), SB(280, 168, ':{time:ss}', NUM, color='$dim', align='right'), dict(type='bar', x=20, y=260, w=260, h=6, measure='time', field='second', max=60, color='$accent', bg='$faint')], 'hours over minutes', {}

def weather():
    top = head('Weather', '$place', '{weather.desc}') + [SB(17, 41, '{weather:0}\u00B0', HERO), T(280, 48, '{weather.glyph}', 40, '$accent', align='right', font=GLYPHS), T(280, 106, 'H {weather.high:0}\u00B0   L {weather.low:0}\u00B0', BODY, '$dim', align='right', showIf='{weather.loaded}')]
    yield 'Slim', H(1), WEATHER, [C(32, 32, 18, color='$fill'), T(32, 20, '{weather.glyph}', 18, '$accent', align='center', font=GLYPHS), SB(60, 12, '{weather:0}\u00B0', NUM), SB(280, 12, '$place', align='right'), T(280, 34, '{weather.desc}', CAP, '$dim', align='right')], 'temperature in one line', {}
    yield 'Card', H(2), WEATHER, top, 'temperature, sky, high and low', {}
    days = []
    for i in range(3):
        x, d = 20 + 90 * i, 'day%d' % (i + 1)
        days += [R(x, 144, 80, 128, 14, color='$fill', tooltip='{weather.%sDesc}' % d), SB(x + 40, 154, '{weather.%sName}' % d, align='center'), T(x + 40, 178, '{weather.%sGlyph}' % d, 24, '$accent', align='center', font=GLYPHS),
                 SB(x + 40, 220, '{weather.%sHigh:0}\u00B0' % d, TITLE, align='center'), T(x + 40, 245, '{weather.%sLow:0}\u00B0' % d, CAP, '$dim', align='center')]
    yield 'Large', H(4), WEATHER, top + days, 'today and the next three days', {}

DISCORD = {'discord': {'type': 'discord', 'server': '$server'}}
def discord_open(h): return [R(0, 0, 300, h, onClick='discord:open', tooltip='Open {discord.name} in Discord', showIf='{discord.loaded}')]

def discord_pick(x, cy, w, text):
    k = dict(showIf='{discord.setup}')
    return [R(x, cy - 16, w, 32, 16, color='$accent', hoverColor='$text', onClick='discord:pick', tooltip='Choose which server to show', **k), SB(x + w / 2, cy - 9, text, color='$onAccent', align='center', **k)]

def discord():
    live = dict(showIf='{discord.loaded}')
    top = [I(27, 26, ICON['Discord']), SB(42, 17, '{discord.name}', w=238, showIf='{discord.loaded}'), SB(42, 17, 'Discord', hideIf='{discord.loaded}'), T(280, 19, '{discord.desc}', CAP, '$dim', align='right')]
    yield 'Slim', H(1), DISCORD, discord_open(H(1)) + [C(32, 32, 18, color='$fill'), I(32, 32, ICON['Discord'], 15), SB(60, 12, '{discord.count}', NUM, **live), SB(150, 12, '{discord.name}', align='right', w=130, **live), T(280, 34, '{discord.voiceText}', CAP, '$dim', align='right'),
        SB(62, 12, 'Discord', hideIf='{discord.loaded}'), T(62, 33, '{discord.desc}', CAP, '$dim')] + discord_pick(218, 32, 66, 'Pick'), 'how many are online, in one line', {}
    yield 'Card', H(2), DISCORD, discord_open(H(2)) + top + discord_pick(82, 84, 136, 'Pick a server') + [SB(17, 41, '{discord.count}', HERO, **live), SB(280, 64, 'online', align='right', **live), SB(280, 84, '{discord.voiceText}', color='$accent', align='right', hideIf='{discord.quiet}'), T(280, 84, '{discord.voiceText}', color='$dim', align='right', showIf='{discord.quiet}'), T(160, 107, '{discord.voiceWho}', CAP, '$dim', align='right', w=120)], 'how many are online and who is in voice', {}
    rows = []
    for i in range(1, 10):
        y, f = 24 + 26 * i, 'discord.row%d' % i
        rows += [SB(20, y, '{%shead}' % f), I(27, y + 9, '\uE767', 13, showIf='{%svoice}' % f), T(42, y, '{%svoice}' % f, w=100), C(27, y + 9, 4, color='$accent', showIf='{%son}' % f), C(27, y + 9, 4, color='$dim', showIf='{%saway}' % f),
                 T(42, y, '{%stext}' % f, w=128), T(150, y + 1.5, '{%ssub}' % f, CAP, '$dim', align='right', w=130)]
    yield 'Large', H(4), DISCORD, discord_open(H(4)) + top + discord_pick(82, 146, 136, 'Pick a server') + rows, 'who is in voice and who is online', {}

def notes():
    edit = lambda x, cy: button(x, cy, 14, '\uE70F', 13, 'notes.txt', 'Edit notes.txt')
    page = lambda h: head('Notes', 'Notes') + edit(268, 26) + [T(20, 48, '{notes}', BODY, w=260, h=h - 66, wrap=True, lineHeight=20)]
    yield 'Slim', H(1), NOTES, [C(32, 32, 18, color='$fill'), I(32, 32, ICON['Notes']), SB(62, 12, 'Notes'), T(62, 33, '{notes}', CAP, '$dim', w=176, h=15)] + edit(266, 32), 'the first line of your notes', {}
    yield 'Card', H(3), NOTES, page(H(3)), 'your notes', {}
    yield 'Large', H(4), NOTES, page(H(4)), 'your notes, with more room', {}

def launcher():
    yield 'Slim', H(1), {}, [e for i, (n, g, a) in enumerate(APPS) for e in (C(29 + i * 34.6, 32, 15, color='$fill', hoverColor='$hover', onClick=a, tooltip=n), I(29 + i * 34.6, 32, g))], 'a dock of icons', {}
    grid = []
    for i, (n, g, a) in enumerate(APPS):
        x, y = 20 + 67 * (i % 4), 46 + 78 * (i // 4)
        grid += [R(x, y, 59, 70, 14, color='$fill', hoverColor='$hover', onClick=a), I(x + 29.5, y + 26, g, 18), T(x + 29.5, y + 46, n, CAP, align='center')]
    yield 'Card', H(3), {}, head('Launcher', 'Launcher') + grid, 'a grid of shortcuts', {}
    rows = []
    for i, (n, g, a) in enumerate(APPS):
        y = 44 + 29 * i
        rows += [R(12, y, 276, 29, 12, hoverColor='$fill', onClick=a), I(27, y + 14.5, g), T(42, y + 5.5, n), I(275, y + 14.5, '\uE76C', 9, '$dim')]
    yield 'Large', H(4), {}, head('Launcher', 'Launcher') + rows, 'a list of shortcuts', {}

# ------------------------------------------------------------------ sound, dates, timers, photos and lists

AUDIO = {'audio': {'type': 'audio'}, 'np': {'type': 'media', 'interval': 1000, 'emptyText': 'Visualizer'}}
FAST = dict(updateMs=33)
def SPEC(x, y, w, h, bars, gap=3, **k): return dict(type='spectrum', x=x, y=y, w=w, h=h, measure='audio', bars=bars, gap=gap, color='$accent', **k)

def visualizer():
    yield 'Slim', H(1), AUDIO, [SPEC(22, 12, 256, 40, 40, 2.5, shape='mirror')], 'a moving line of sound', FAST
    top = [I(27, 26, ICON['Visualizer']), SB(42, 17, '{np.title}', w=238)] if STYLE != 'Terminal' else th(COMMANDS['Visualizer'])
    yield 'Card', H(2), AUDIO, top + [SPEC(20, 46, 260, 76, 32)], 'bars that move with what is playing', FAST
    k = dict(onClick='media:open', tooltip='{np.title}  {np.artist}')
    yield 'Large', H(4), AUDIO, [SPEC(150, 146, 0, 0, 72, 2.4, shape='ring', radius=74, length=58), C(150, 146, 56, color='$fill', **k), I(150, 146, '{np.icon}', 34, hideIf='{np.cover}'),
        dict(type='image', x=94, y=90, w=112, h=112, measure='np', radius=56, fit='cover', **k)], 'a ring of sound around the cover', FAST

CAL = {'cal': {'type': 'calendar'}}
def cal_nav(cy=26):
    return button(236, cy, 13, '\uE76B', 10, 'calendar:prev', 'Previous month') + button(268, cy, 13, '\uE76C', 10, 'calendar:next', 'Next month') + [C(252, cy, 2.5, color='$accent', showIf='{cal.away}'), C(252, cy, 7, onClick='calendar:today', tooltip='Back to this month', showIf='{cal.away}')]

def calendar():
    week = [e for i in range(7) for x, f in ((90 + 29.5 * i, 'cal.w%d' % (i + 1)),) for e in (T(x, 11, '{%sName}' % f, CAP, '$dim', align='center'), C(x, 40, 12, color='$accent', showIf='{%sToday}' % f), T(x, 31, '{%s}' % f, align='center', hideIf='{%sToday}' % f), SB(x, 31, '{%s}' % f, color='$onAccent', align='center', showIf='{%sToday}' % f))]
    yield 'Slim', H(1), CAL, [SB(17, 12, '{cal.day}', NUM)] + week, 'this week in one line', {}
    top = [I(27, 26, ICON['Calendar']), SB(42, 17, '{cal.monthYear}', w=170)] if STYLE != 'Terminal' else [M(16, 14, '$ cal {cal.month}', color='$dim')]
    yield 'Card', H(3), CAL, top + cal_nav() + [dict(type='month', x=16, y=43, w=268, h=165, measure='cal')], 'the whole month', {}
    yield 'Large', H(5), CAL, top + cal_nav() + [dict(type='month', x=16, y=43, w=268, h=168, measure='cal'), dict(type='line', x1=20, y1=222, x2=280, y2=222), SB(20, 230, '{cal.year}'), T(280, 232, '{cal.left}', CAP, '$dim', align='right'), dict(type='year', x=18, y=254, w=264, h=100, measure='cal')], 'the month, and a dot for every day of the year', {}

def setup(name, x, cy, w, text, act, tip):
    k = dict(showIf='{%s.setup}' % name)
    return [R(x, cy - 16, w, 32, 16, color='$accent', hoverColor='$text', onClick=act, tooltip=tip, **k), SB(x + w / 2, cy - 9, text, color='$onAccent', align='center', **k)]

CD = {'cd': {'type': 'countdown', 'event': '$event', 'date': '$date', 'since': '$since'}}
def countdown():
    pick = lambda x, cy, w, text: setup('cd', x, cy, w, text, 'countdown:pick', 'Choose what to count down to')
    live = dict(showIf='{cd.loaded}')
    yield 'Slim', H(1), CD, [RING(32, 32, 17, 4, 'cd'), I(32, 32, ICON['Countdown'], 12, '$text'), SB(60, 12, '{cd.name}', w=120, hideIf='{cd.setup}'), T(60, 33, '{cd.short}', CAP, '$dim'), SB(60, 22, 'Countdown', showIf='{cd.setup}'), SB(244, 12, '{cd.days}', NUM, align='right'), T(249, 28, '{cd.unit}', CAP, '$dim')] + pick(214, 32, 70, 'Pick'), 'days left in one line', {}
    top = head('Countdown', '{cd.name}', '{cd.short}')
    yield 'Card', H(2), CD, top + pick(82, 84, 136, 'Pick a date') + [SB(17, 41, '{cd.days}', HERO), SB(280, 64, '{cd.until}', align='right'), SB(280, 84, '{cd.clock}', color='$accent', align='right')], 'days left, large', {}
    yield 'Large', H(4), CD, top + [RING(150, 160, 92, 12, 'cd', **live), SB(150, 106, '{cd.days}', HERO, align='center'), T(150, 190, '{cd.until}', BODY, '$dim', align='center'), T(150, 210, '{cd.clock}', CAP, '$dim', align='center')] + pick(82, 150, 136, 'Pick a date'), 'a ring that fills up until the day', {}

FOCUS = {'fo': {'type': 'focus'}}
def play(x, cy, r, size): return [C(x, cy, r, color='$accent', hoverColor='$text', onClick='focus:toggle', tooltip='Start or pause'), I(x + .5, cy, '{fo.icon}', size, '$onAccent')]
def focus():
    reset, skip = ('\uE72C', 13, 'focus:reset', 'Start this part again'), ('\uE893', 14, 'focus:skip', 'Skip to the next part')
    fast = dict(updateMs=500)
    yield 'Slim', H(1), FOCUS, [RING(32, 32, 17, 4, 'fo'), I(32, 32, ICON['FocusTimer'], 13, '$text'), SB(60, 12, '{fo.left}', NUM), SB(236, 12, '{fo.phase}', align='right'), T(236, 33, '{fo.done}', CAP, '$dim', align='right')] + play(264, 32, 17, 14), 'the time left in one line', fast
    yield 'Card', H(2), FOCUS, head('FocusTimer', '{fo.phase}', '{fo.done}') + [SB(17, 41, '{fo.left}', HERO, tight=dict(Dots=54, Paper=54))] + button(208, 84, 16, *reset, showIf='{fo.started}') + play(256, 84, 22, 18), 'a timer for work and breaks', fast
    yield 'Large', H(4), FOCUS, head('FocusTimer', '{fo.phase}', '{fo.done}') + [RING(150, 134, 78, 10, 'fo'), SB(150, 104, '{fo.left}', 40, align='center'), T(150, 156, '{fo.next}', CAP, '$dim', align='center')] + button(94, 254, 18, *reset) + play(150, 254, 22, 18) + button(206, 254, 18, *skip), 'a big ring that fills up', fast

WORLD = {'z%d' % i: {'type': 'time', 'timezone': '$zone%d' % i} for i in (1, 2, 3, 4)}
def worldclock():
    has = lambda i: dict(showIf='$city%d' % i)
    pick = dict(onClick='worldclock:pick', tooltip='Change cities')
    three = {k: WORLD[k] for k in ('z1', 'z2', 'z3')}
    yield 'Slim', H(1), three, [R(0, 0, 300, 64, **pick)] + [e for i in (1, 2, 3) for x in (20 + 91 * (i - 1),) for e in (SB(x, 11, '{z%d:h:mm tt}' % i, TITLE, **has(i)), T(x, 35, '$city%d' % i, CAP, '$dim', w=84, **has(i)))], 'three cities in one line', {}
    cells = []
    for i in (1, 2, 3, 4):
        x, y = 20 + 138 * ((i - 1) % 2), 46 + 44 * ((i - 1) // 2)
        cells += [T(x, y, '$city%d' % i, CAP, '$dim', w=84, **has(i)), T(x + 122, y, '{z%d.gap}' % i, CAP, '$accent', align='right', **has(i)), SB(x, y + 14, '{z%d:h:mm tt}' % i, TITLE, **has(i))]
    yield 'Card', H(2), WORLD, [R(0, 0, 300, H(2), **pick)] + head('WorldClock', 'World Clock') + cells, 'four cities', {}
    dials = []
    for i in (1, 2, 3, 4):
        x, y = 85 + 130 * ((i - 1) % 2), 82 + 120 * ((i - 1) // 2)
        dials += [C(x, y, 33, color='$fill', **has(i)), dict(type='ticks', x=x, y=y, radius=31, count=12, length=3, thickness=1.2, majorEvery=3, majorLength=5, majorThickness=1.6, color='$dim', majorColor='$text', **has(i))]
        dials += [dict(type='hand', x=x, y=y, measure='z%d' % i, field=f, max=m, length=l, tail=0, thickness=t, color=c, round=True, **has(i)) for f, m, l, t, c in (('hourf', 12, 14, 2.6, '$text'), ('minutef', 60, 22, 2, '$accent'))]
        dials += [SB(x, y + 36, '$city%d' % i, w=120, align='center', **has(i)) | {'x': x - 60}, T(x, y + 55, '{z%d:h:mm tt}  {z%d.gap}' % (i, i), CAP, '$dim', align='center', **has(i))]
    yield 'Large', H(4), WORLD, [R(0, 0, 300, H(4), **pick)] + head('WorldClock', 'World Clock') + dials, 'four small clocks', {}

PHOTOS = {'ph': {'type': 'photos', 'folder': '$folder', 'every': '$every'}}
def photo(x, y, w, h, r): return dict(type='image', x=x, y=y, w=w, h=h, measure='ph', radius=r, fit='cover', onClick='photos:next', tooltip='{ph.name}  (click for the next one)')
def photo_setup(cy, wide=136): return setup('ph', 150 - wide / 2, cy, wide, 'Choose a folder', 'photos:pick', 'Pick a folder of photos to show')
def photos():
    r = 26 if STYLE in ('LiquidGlass', 'Midnight', 'Dots') else 4 if STYLE in ('Paper', 'Terminal') else 12
    m = 14 if STYLE == 'Neon' else 6
    if STYLE == 'Retro': return (yield from photos_retro())
    yield 'Slim', H(1), PHOTOS, [photo(m, m, 300 - 2 * m, 64 - 2 * m, min(r, 32 - m)), T(150, 24, '{ph.status}', hideIf='{ph.setup}', align='center')] + photo_setup(32), 'a strip of a photo', {}
    for look, n in (('Card', 3), ('Large', 5)):
        yield look, H(n), PHOTOS, [I(150, H(n) / 2 - 38, ICON['Photos'], 26, hideIf='{ph.loaded}'), photo(m, m, 300 - 2 * m, H(n) - 2 * m, r - 6 if r > 12 else r), T(150, H(n) / 2 - 8, '{ph.status}', hideIf='{ph.setup}', align='center')] + photo_setup(H(n) / 2 + 8), 'photos from a folder', {}

def photos_retro():
    yield 'Slim', H(1), PHOTOS, [photo(18, 8, 274, 48, 6), T(155, 24, '{ph.status}', hideIf='{ph.setup}', align='center')] + photo_setup(32), 'a strip of a photo', {}
    for look, n in (('Card', 3), ('Large', 5)):
        yield look, H(n), PHOTOS, [I(150, H(n) / 2 - 38, ICON['Photos'], 26, hideIf='{ph.loaded}'), photo(20, 10, 270, H(n) - 20, 8), T(150, H(n) / 2 - 8, '{ph.status}', hideIf='{ph.setup}', align='center')] + photo_setup(H(n) / 2 + 8), 'photos from a folder', {}

GPU = {'gpu': {'type': 'gpu'}, 'vram': {'type': 'gpu', 'what': 'memory'}}
def graphics():
    yield 'Slim', H(1), GPU, mini(32, 'gpu', I(32, 32, ICON['Graphics'], 12, '$text'), '{gpu:0}%', 'Graphics') + mini(174, 'vram', I(174, 32, '\uE964', 12, '$text'), '{vram:0}%', 'Its memory', '$accent2'), 'two small rings', {}
    yield 'Card', H(2), GPU, head('Graphics', '{gpu.name}', '{gpu.temp}') + row(47, 'Usage', '{gpu:0}%', 'gpu') + row(91, 'Memory', '{vram.used:bytes}  \u00B7  {vram:0}%', 'vram', '$accent2', warnAt=95), 'usage and memory bars', {}
    yield 'Large', H(4), GPU, head('Graphics', '{gpu.name}', '{gpu.temp}') + dial(82, 'gpu', '{gpu:0}%', 'Usage', '{gpu.temp}') + dial(218, 'vram', '{vram:0}%', 'Memory', '{vram.used:bytes} of {vram.total:bytes}', '$accent2') + [dict(GRAPH(196, 76, 'gpu', 'vram'), min=0, max=100)], 'rings and history', {}

VOL = {'vol': {'type': 'volume'}}
def volume():
    line = lambda x, y, w: dict(BAR(x, y, w, 'vol', onClick='volume:set', tooltip='Click to set, or scroll the mouse wheel'), field='shown', min=0, max=100)
    mute, down, up = ('{vol.icon}', 16, 'volume:mute', 'Mute'), ('\uE738', 14, 'volume:down', 'Quieter'), ('\uE710', 14, 'volume:up', 'Louder')
    fast = dict(updateMs=250)
    yield 'Slim', H(1), VOL, [C(32, 32, 18, color='$fill')] + button(32, 32, 18, *mute) + [line(64, 29, 154), SB(280, 22, '{vol.text}', TITLE, align='right')], 'a slider in one line', fast
    yield 'Card', H(2), VOL, (head('Volume', '') + button(268, 26, 14, '{vol.icon}', 14, 'volume:mute', 'Mute') if STYLE == 'Terminal' else button(27, 26, 14, '{vol.icon}', 14, 'volume:mute', 'Mute') + head('Volume', '{vol.device}')[1:]) + [SB(17, 36, '{vol.shown:0}', HERO)] + button(214, 78, 18, *down) + button(258, 78, 18, *up) + [line(20, 118, 260)], 'the volume, large', fast
    yield 'Large', H(4), VOL, head('Volume', '{vol.device}') + [dict(RING(150, 146, 82, 12, 'vol'), field='shown', min=0, max=100, start=135, sweep=270), SB(150, 110, '{vol.shown:0}', 48, align='center'), T(150, 172, 'Muted', BODY, '$dim', align='center', showIf='{vol.muted}')] + button(94, 254, 18, *down) + [C(150, 254, 22, color='$accent', hoverColor='$text', onClick='volume:mute', tooltip='Mute'), I(150, 254, '{vol.icon}', 17, '$onAccent')] + button(206, 254, 18, *up), 'a big dial', fast

def todo():
    TD = lambda n: {'todo': {'type': 'todo', 'rows': n}}
    add = lambda x, cy: button(x, cy, 14, '\uE710', 13, 'todo:add', 'Add something to do')
    def line(i, y):
        has, open_, done = ({'showIf': '{todo.%s%d}' % (f, i)} for f in ('has', 'row', 'done'))
        return [R(10, y - 5, 280, 29, 10, hoverColor='$fill', onClick='todo:toggle:%d' % i, tooltip='Click to tick or untick', **has), C(28, y + 9.5, 7.5, stroke='$dim', strokeWidth=1.5, **open_), C(28, y + 9.5, 8.5, color='$accent', **done), I(28, y + 9.5, '\uE73E', 9, '$onAccent', **done),
                T(46, y, '{todo.row%d}' % i, w=232), T(46, y, '{todo.done%d}' % i, color='$dim', w=232, strike=True)]
    none = lambda cy: [T(150, cy - 40, 'Nothing to do yet', color='$dim', align='center', showIf='{todo.empty}'), R(90, cy - 10, 120, 32, 16, color='$accent', hoverColor='$text', onClick='todo:add', tooltip='Add something to do', showIf='{todo.empty}'), SB(150, cy - 3, 'Add a task', color='$onAccent', align='center', showIf='{todo.empty}')]
    top = head('ToDo', 'To Do') + [T(246, 19, '{todo.count}', CAP, '$dim', align='right')] + add(268, 26)
    yield 'Slim', H(1), TD(1), [RING(32, 32, 17, 4, 'todo'), I(32, 32, ICON['ToDo'], 12, '$text'), SB(62, 12, '{todo.next}', w=176, tooltip='{todo.next}'), T(62, 33, 'To do', CAP, '$dim', showIf='{todo.empty}'), T(62, 33, '{todo.count}', CAP, '$dim')] + add(266, 32), 'the next thing to do', {}
    yield 'Card', H(3), TD(5), top + none(130) + [e for i in range(5) for e in line(i + 1, 48 + 32 * i)], 'five things to do', {}
    yield 'Large', H(5), TD(9), top + none(190) + [e for i in range(9) for e in line(i + 1, 48 + 32 * i)] + [T(20, 341, '{todo.more}', CAP, '$dim'), T(280, 341, 'Clear done', CAP, '$accent', align='right', hoverColor='$text', onClick='todo:clear', tooltip='Remove everything that is ticked off', showIf='{todo.anyDone}')], 'a longer list', {}

# ------------------------------------------------------------------ special looks

def gauges(widget, title, ms, a, b, labels, values, size):
    e = head(widget, title)
    for x, m, col, l, v in ((82, a, '$accent', labels[0], values[0]), (218, b, '$accent2', labels[1], values[1])):
        e += [dict(type='ticks', x=x, y=126, radius=58, count=25, start=150, sweep=240, measure=m, length=9, thickness=3, color='$faint', activeColor=col),
              dict(type='hand', x=x, y=126, start=150, sweep=240, measure=m, length=38, tail=6, thickness=2.5, color='$text', cap=5, capColor='$text'),
              SB(x, 152 if size == BODY else 148, v, size, align='center'), T(x, 176, l, CAP, '$dim', align='center')]
    return 'Gauges', H(3), ms, e, 'dials with needles', {}

def leds(widget, title, ms, a, b, labels, values):
    e = head(widget, title)
    for x, m, col, l, v in ((82, a, '$accent', labels[0], values[0]), (218, b, '$accent2', labels[1], values[1])):
        e += [dict(type='ticks', x=x, y=122, radius=58, count=30, dots=True, length=0, thickness=7, measure=m, color='$faint', activeColor=col), SB(x, 100, v, NUM, align='center'), T(x, 136, l, CAP, '$dim', align='center')]
    return 'LED', H(3), ms, e, 'dotted rings', {}

def analog(glass):
    c, big = 146, dict(weight='semibold')
    e = [dict(type='ticks', x=c, y=c, radius=118, count=60, length=4, thickness=1.2, color='$dim', majorEvery=5, majorLength=11, majorThickness=3, majorColor='$text', round=True)]
    e += [T(x, y, n, 22, align='center', **big) for n, x, y in (('12', c, 42), ('3', c + 88, c - 15), ('6', c, 220), ('9', c - 88, c - 15))]
    e += [R(c - 40, 182, 80, 24, 12, color='$fill'), T(c, 187, '{time:ddd d}', CAP, align='center', weight='bold', transform='upper')]
    for f, m, l, t, th, col in (('hourf', 12, 64, 10, 8, '$text'), ('minutef', 60, 100, 12, 5, '$text'), ('secondf', 60, 112, 22, 1.8, '$accent')):
        e.append(dict(type='hand', x=c, y=c, measure='time', field=f, max=m, length=l, tail=t, thickness=th, color=col, round=True, shadow=True, **(dict(cap=6, capColor='$accent') if f == 'secondf' else {})))
    return 'Analog', H(4), TIME, e + [C(c, c, 2.2, color='$onAccent')], 'a classic dial', dict(width=292, updateMs=100, background=dict(material='glass', radius=146, bezel=30, refraction=22) if glass else {'color': '$panel', 'radius': 146, 'border': '$border'})

def time_rings():
    e = [dict(type='ring', x=86, y=108, radius=r, thickness=10, measure='time', field=f, max=m, color=c, bg='$faint') for r, f, m, c in ((60, 'hourf', 12, '$accent'), (45, 'minutef', 60, '$accent2'), (30, 'secondf', 60, '$text'))]
    return 'Rings', H(3), TIME, e + [SB(172, 62, '{time:h:mm}', 40), SB(174, 116, '{time:dddd}'), T(174, 136, '{time:MMMM d}', BODY, '$dim')], 'hours, minutes and seconds as rings', dict(updateMs=200)

BARE = dict(background=None)
WALL = dict(color='$wallText', shadow='$wallShadow')
def wall(x, y, text, size, **k): return dict(type='text', x=x, y=y, text=text, size=size, **WALL, **k)
SKY = '$place  \u00B7  {weather.desc}  \u00B7  H {weather.high:0}\u00B0  L {weather.low:0}\u00B0'

def nobox():
    line = lambda x, w, m, **k: dict(type='bar', x=x, y=112, w=w, h=3, measure=m, color='$wallText', bg='#50FFFFFF', **k)
    big = lambda x, v, label, m: [wall(x - 3, 18, v, 60, weight='light', tight=dict(Dots=52, Paper=46)), wall(x, 88, label, BODY, weight='semibold'), line(x, 120, m)]
    yield 'System', ('No Box', H(2), CPU, big(20, '{cpu:0}%', 'CPU', 'cpu') + big(160, '{mem:0}%', 'Memory', 'mem'), 'only the numbers, straight on the wallpaper', BARE)
    net = lambda x, v, label, m: [wall(x - 1, 44, v, NUM, weight='light', tight=dict(Dots=19, Paper=25)), wall(x, 88, label, BODY, weight='semibold'), line(x, 120, m)]
    yield 'Network', ('No Box', H(2), NET, net(20, '{down}', 'Download', 'down') + net(160, '{up}', 'Upload', 'up'), 'only the numbers, straight on the wallpaper', BARE)
    yield 'Graphics', ('No Box', H(2), GPU, big(20, '{gpu:0}%', 'Graphics', 'gpu') + big(160, '{vram:0}%', 'Its memory', 'vram'), 'only the numbers, straight on the wallpaper', BARE)
    btn = lambda x, g, size, act, tip, **k: [C(x, 104, 17, hoverColor='#40FFFFFF', onClick=act, tooltip=tip, **k), wall(x, 104 - size / 2, g, size, align='center', font='$icons', **k)]
    k = dict(onClick='media:open', tooltip='Open {np.app}')
    yield 'NowPlaying', ('No Box', H(2), NP, [R(12, 16, 108, 108, 10, color='#38000000', **k), wall(66, 54, '{np.icon}', 32, align='center', font='$icons', hideIf='{np.cover}'), dict(type='image', x=12, y=16, w=108, h=108, measure='np', radius=10, **k),
        wall(134, 18, '{np.title}', 18, weight='semibold', w=154), wall(134, 45, '{np.artist}', BODY, w=154), dict(type='bar', x=134, y=74, w=152, h=3, measure='np', color='$wallText', bg='#50FFFFFF', onClick='media:seek', tooltip='Click to jump', showIf='{np.canSeek}')]
        + btn(150, '\uE892', 15, 'media:prev', 'Previous', showIf='{np.canPrev}') + btn(190, '{np.playIcon}', 20, 'media:playpause', 'Play / pause', **ON) + btn(230, '\uE893', 15, 'media:next', 'Next', showIf='{np.canNext}'), 'the cover and song, straight on the wallpaper', BARE)
    yield 'Visualizer', ('No Box', H(2), AUDIO, [dict(SPEC(10, 8, 280, 124, 40, 3), color='$wallText')], 'bars, straight on the wallpaper', dict(FAST, background=None))

def moreclocks():
    y, h = 14, 112
    yield 'Clock', ('Flip', H(2), TIME, [dict(type='flip', x=x, y=y, w=130, h=h, text=t, size=92, radius=12) for x, t in ((14, '{time:%h}'), (156, '{time:mm}'))] + [T(25, 21, '{time:tt}', CAP, '$flipText', weight='semibold')], 'cards that flip over', dict(updateMs=250))
    yield 'Clock', ('Words', H(3), TIME, [T(20, 24, '{time.hourWord}', 42, '$accent', weight='bold', tight=dict(Dots=36)), T(20, 76, '{time.minuteWord}', 42, weight='light', tight=dict(Dots=33)), SB(20, 142, '{time.partWord}', TITLE), T(20, 172, '{time:dddd, MMMM d}', BODY, '$dim')], 'spells the time', {})
    yield 'Clock', ('Fill', H(2), TIME, [T(140, -8, '{time:%h}', 104, weight='bold', align='right', tight=dict(Paper=88)), T(160, -8, '{time:mm}', 104, '$faint', weight='bold', fillColor='$accent', measure='time', field='secondf', max=60, tight=dict(Paper=88)), T(150, 114, '{time:dddd, MMMM d}', CAP, '$dim', align='center')], 'the minutes fill up with color, once a minute', dict(updateMs=250))

def morelooks(style):
    yield from moreclocks()
    yield from nobox()
    yield 'Visualizer', ('Wave', H(2), AUDIO, [SPEC(0 if style == 'Midnight' else 12, 30, 300 if style == 'Midnight' else 276, 96, 24, shape='wave')], 'a flowing line', FAST)
    yield 'Visualizer', ('Lights', H(2), AUDIO, [SPEC(20, 20, 260, 100, 26, 3.4, shape='lights')], 'columns of little lights', FAST)
    yield 'Calendar', ('Year', H(3), CAL, head('Calendar', '{cal.year}', '{cal.left}') + [dict(type='year', x=18, y=46, w=264, h=152, measure='cal')], 'a dot for every day of the year', {})
    yield 'Graphics', gauges('Graphics', '{gpu.name}', GPU, 'gpu', 'vram', ('Usage', 'Memory'), ('{gpu:0}%', '{vram:0}%'), TITLE)
    yield 'Photos', ('Polaroid', H(4), PHOTOS, [R(14, 14, 272, 222, color='#FFE4E0D6'), photo(14, 14, 272, 222, 1), T(150, 250, '{ph.date}', 16, '#FF3A3A40', align='center', font='Segoe Print, Ink Free, Segoe UI'), T(150, 110, '{ph.status}', color='#FF3A3A40', hideIf='{ph.setup}', align='center')] + photo_setup(125), 'an instant photo', dict(background={'color': '#FFFDFBF4', 'radius': 3, 'border': '#22000000'}))

def extras(style):
    glass = style == 'LiquidGlass'
    face = dict(material='glass') if glass else WALL
    name = 'Glass Numerals' if glass else 'Minimal'
    weight = 'bold' if glass else 'light'
    yield 'Clock', analog(glass)
    yield 'Clock', (name, H(2), TIME, [wall(150, 2, '{time:dddd, MMMM d}', TITLE, weight='semibold', align='center'), dict(type='text', x=150, y=4, text='{time:h:mm}', size=108, weight=weight, align='center', **face)], 'only the time, straight on the wallpaper', BARE)
    yield 'Clock', time_rings()
    yield 'Weather', (name, H(2), WEATHER, [dict(type='text', x=10, y=-16, text='{weather:0}\u00B0', size=104, weight=weight, **face), wall(286, 18, '{weather.glyph}', 40, align='right', font=GLYPHS), wall(16, 114, SKY, BODY, weight='semibold', w=270)], 'only the temperature, straight on the wallpaper', BARE)
    yield 'System', gauges('System', 'System', CPU, 'cpu', 'mem', ('CPU', 'Memory'), ('{cpu:0}%', '{mem:0}%'), TITLE)
    yield 'System', leds('System', 'System', CPU, 'cpu', 'mem', ('CPU %', 'Memory %'), ('{cpu:0}', '{mem:0}'))
    yield 'Network', gauges('Network', 'Network', NET, 'down', 'up', ('Download', 'Upload'), ('{down}', '{up}'), BODY)
    paper = dict(material='glass', radius='$radius', tint='$accent', tintAmount=.98, paper=1, dim=0, adaptive=0) if glass else {'color': '$accent', 'radius': 6}
    yield 'Notes', ('Sticky', H(3), NOTES, [R(0, 0, 300, H(3), onClick='notes.txt', tooltip='Click to edit notes.txt'), T(22, 20, '{notes}', BODY, '$onAccent', w=256, h=H(3) - 38, wrap=True, lineHeight=23, font='Segoe Print, Ink Free, Segoe UI')], 'a sticky note', dict(background=paper))

# ------------------------------------------------------------------ Terminal

def M(x, y, text, size=BODY, color='$text', **k): return T(x, y, text, size, color, font='$mono', **k)
LIT = dict(hoverColor='#FFFFFFFF', weight='bold')
def th(cmd): return [M(16, 14, 'user@desktop:~$ ' + cmd, color='$dim')]
def tr(y, label, m, value, **k): return [M(16, y, label, **k), dict(type='bar', x=84, y=y + 4, w=110, h=9, measure=m, segments=14, gap=2, radius=0, color='$text', bg='$faint', warnAt=90 if m in 'cpu mem c d'.split() else 101, **k), M(284, y, value, align='right', **k)]
def tg(y, h, *ms): return [dict(type='graph', x=16, y=y, w=268, h=h, measures=list(ms), colors=['$accent', '$accent2'], thickness=1.4, points=60, bg='$fill', radius=0)]
def slim(cmd, text, **k): return [M(16, 12, '$ ' + cmd, color='$dim'), M(16, 33, text, w=268, weight='bold', **k)]

def terminal():
    s = tr(46, 'cpu', 'cpu', '{cpu:0}%') + tr(72, 'memory', 'mem', '{mem:0}%') + [M(16, 98, 'uptime'), M(284, 98, '{up}', align='right')]
    yield 'System', ('Slim', H(1), CPU, slim('top', 'cpu {cpu:0}%  mem {mem:0}%'), 'one line', {})
    yield 'System', ('Card', H(2), CPU, th('top') + s, 'bars', {})
    yield 'System', ('Large', H(3), CPU, th('top') + s + tg(132, 68, 'cpu', 'mem'), 'bars and history', {})
    n = tr(46, 'down', 'down', '{down}') + tr(72, 'up', 'up', '{up}') + [M(16, 98, 'received'), M(284, 98, '{net.receivedTotal:bytes}', align='right')]
    yield 'Network', ('Slim', H(1), NET, slim('netstat', '\u2193 {down}  \u2191 {up}'), 'one line', {})
    yield 'Network', ('Card', H(2), NET, th('netstat') + n, 'bars', {})
    yield 'Network', ('Large', H(3), NET, th('netstat') + n + tg(132, 68, 'down', 'up'), 'bars and history', {})
    def d(m, l, y, **k): return [R(8, y - 4, 284, 25, hoverColor='$fill', onClick=l + ':\\', tooltip='Open %s:' % l, **k)] + tr(y, l + ':', m, '{%s.free:bytes}' % m, **k)
    det = lambda m, l, y, **k: [M(16, y, '%s:' % l, **k), M(284, y, '{%s.used:bytes} of {%s.total:bytes}' % (m, m), align='right', color='$dim', **k)]
    yield 'Drives', ('Slim', H(1), DISK, slim('df', 'C: {c:0}%  D: {d:0}%', **HASD) + [M(16, 33, 'C: {c:0}% used', weight='bold', hideIf='{d.present}')], 'one line', {})
    yield 'Drives', ('Card', H(2), DISK, th('df -h') + d('c', 'C', 50) + d('d', 'D', 80, **HASD), 'bars', {})
    yield 'Drives', ('Large', H(3), DISK, th('df -h --all') + d('c', 'C', 50) + det('c', 'used', 76) + d('d', 'D', 118, **HASD) + det('d', 'used', 144, **HASD), 'bars and totals', {})
    yield 'Clock', ('Slim', H(1), TIME, slim('date', '{time:ddd MMM d  h:mm:ss tt}'), 'one line', {})
    yield 'Clock', ('Card', H(2), TIME, th('date') + [M(14, 42, '{time:h:mm:ss}', 40, weight='bold'), M(284, 64, '{time:tt}', align='right', color='$dim'), M(16, 104, '{time:dddd, MMMM d}')], 'time and date', {})
    yield 'Clock', ('Large', H(3), TIME, th('date') + [M(12, 48, '{time:h:mm}', HERO, weight='bold'), M(16, 140, '{time:dddd, MMMM d}'), dict(type='bar', x=16, y=180, w=268, h=9, measure='time', field='second', max=60, segments=30, gap=2, radius=0, color='$text', bg='$faint')], 'the time, large', {})
    wt = [M(14, 40, '{weather:0}\u00B0', NUM, weight='bold'), M(284, 46, '$place', align='right'), M(16, 84, '{weather.desc}'), M(16, 106, 'high {weather.high:0}\u00B0  low {weather.low:0}\u00B0', color='$dim', showIf='{weather.loaded}')]
    yield 'Weather', ('Slim', H(1), WEATHER, slim('weather', '{weather:0}\u00B0  {weather.desc}'), 'one line', {})
    yield 'Weather', ('Card', H(2), WEATHER, th('weather') + wt, 'today', {})
    yield 'Weather', ('Large', H(3), WEATHER, th('weather --days 3') + wt + [e for i in (1, 2, 3) for e in (M(16, 114 + 21 * i, '{weather.day%dName}' % i), M(64, 114 + 21 * i, '{weather.day%dDesc}' % i, w=130, color='$dim'), M(284, 114 + 21 * i, '{weather.day%dHigh:0}\u00B0 {weather.day%dLow:0}\u00B0' % (i, i), align='right'))], 'today and three more days', {})
    ask = lambda y: [M(16, y, '{discord.desc}', w=170, color='$dim'), M(284, y, '[pick]', align='right', onClick='discord:pick', tooltip='Choose which server to show', showIf='{discord.setup}', **LIT)]
    yield 'Discord', ('Slim', H(1), DISCORD, discord_open(H(1)) + [M(16, 12, '$ who', color='$dim'), M(16, 33, '{discord.count} online  {discord.voice:0} in voice', w=268, weight='bold', showIf='{discord.loaded}')] + ask(33), 'one line', {})
    yield 'Discord', ('Card', H(2), DISCORD, discord_open(H(2)) + th('who') + [M(14, 40, '{discord.count}', NUM, weight='bold', showIf='{discord.loaded}'), M(154, 46, '{discord.name}', align='right', w=130, showIf='{discord.loaded}'), M(16, 84, '{discord.voiceText}'), M(16, 106, '{discord.voiceWho}', w=268, color='$dim')] + ask(46), 'how many are online', {})
    yield 'Discord', ('Large', H(3), DISCORD, discord_open(H(3)) + th('who --all') + ask(42) + [e for i in range(1, 9) for f in ['discord.row%d' % i] for e in (M(16, 20 + 21 * i, '{%shead}' % f, weight='bold'), M(16, 20 + 21 * i, '  {%svoice}' % f, w=130), M(16, 20 + 21 * i, '  {%stext}' % f, w=130), M(154, 20 + 21 * i, '{%ssub}' % f, w=130, align='right', color='$dim'))], 'who is in voice and who is online', {})
    edit = lambda y: [M(284, y, '[edit]', align='right', onClick='notes.txt', tooltip='Edit notes.txt', **LIT)]
    yield 'Notes', ('Slim', H(1), NOTES, slim('head notes.txt', '{notes}', h=17) + edit(12), 'one line', {})
    for look, n_ in (('Card', 3), ('Large', 4)):
        yield 'Notes', (look, H(n_), NOTES, [M(16, 14, '$ cat notes.txt', color='$dim')] + edit(14) + [M(16, 42, '{notes}', w=268, h=H(n_) - 58, wrap=True, lineHeight=19)], 'your notes', {})
    short = ['docs', 'downloads', 'pictures', 'pc', 'calc', 'term', 'settings', 'trash']
    yield 'Launcher', ('Slim', H(1), {}, [M(16, 12, '$ open', color='$dim')] + [M(16 + 36 * i, 33, g, 14, onClick=a, tooltip=n, hoverColor='#FFFFFFFF') | {'font': '$icons'} for i, (n, g, a) in enumerate(APPS)], 'icons', {})
    yield 'Launcher', ('Card', H(2), {}, th('ls ~') + [M(16 + 140 * (i % 2), 42 + 22 * (i // 2), short[i] + '/', onClick=a, tooltip=n, **LIT) for i, (n, g, a) in enumerate(APPS)], 'two columns', {})
    yield 'Launcher', ('Large', H(4), {}, th('ls -l ~') + [e for i, (n, g, a) in enumerate(APPS) for e in (M(16, 46 + 28 * i, 'drwx', color='$dim'), M(66, 46 + 28 * i, short[i] + '/', onClick=a, tooltip=n, **LIT))], 'a list', {})
    song = [M(16, 40, '> {np.title}', w=268, weight='bold', tooltip='{np.title}  {np.artist}'), M(16, 60, '  {np.artist}', w=268, color='$dim'),
            dict(type='bar', x=16, y=88, w=160, h=9, measure='np', segments=20, gap=2, radius=0, color='$text', bg='$faint', onClick='media:seek', tooltip='Click to jump', showIf='{np.canSeek}'),
            dict(type='bar', x=16, y=88, w=160, h=9, measure='np', segments=20, gap=2, radius=0, color='$text', bg='$faint', showIf='{np.duration}', hideIf='{np.canSeek}'),
            M(284, 84, '{np.position}/{np.duration}', align='right', color='$dim', showIf='{np.duration}')]
    def ctl(y): return [M(16, y, '[<<]', onClick='media:prev', tooltip='Previous', showIf='{np.canPrev}', **LIT), M(58, y, '[play/pause]', onClick='media:playpause', **LIT, **ON), M(158, y, '[>>]', onClick='media:next', tooltip='Next', showIf='{np.canNext}', **LIT),
                        M(284, y, '[open]', align='right', onClick='media:open', tooltip='Open {np.app}', **LIT, **ON), M(16, y, '[open spotify]', onClick='media:open', showIf='{np.hasSpotify}', hideIf='{np.app}', **LIT)]
    flag = lambda x, name, can: [M(x, 140, '--' + name, color='$dim', onClick='media:' + name, hoverColor='#FFFFFFFF', showIf='{np.%s}' % can, hideIf='{np.%s}' % name), M(x, 140, '--' + name, onClick='media:' + name, showIf='{np.%s}' % name, **LIT)]
    yield 'NowPlaying', ('Slim', H(1), NP, [M(16, 12, '$ play', color='$dim')] + [M(16, 33, '{np.title}', w=268, weight='bold', hoverColor='#FFFFFFFF', onClick='media:playpause', tooltip='{np.title}  {np.artist}')], 'one line; click to play or pause', {})
    yield 'NowPlaying', ('Card', H(2), NP, th('play') + song + ctl(110), 'song and controls', {})
    yield 'NowPlaying', ('Large', H(3), NP, th('play') + song + ctl(112) + flag(16, 'shuffle', 'canShuffle') + flag(104, 'repeat', 'canRepeat') + [M(16, 172, 'source'), M(284, 172, '{np.app}', align='right', color='$dim')], 'song, controls and options', {})

# ------------------------------------------------------------------ the same looks in each theme's style

COMMANDS = {'Clock': 'date', 'System': 'top', 'Network': 'netstat', 'NowPlaying': 'play', 'Weather': 'weather', 'Drives': 'df', 'Notes': 'cat', 'Launcher': 'ls', 'Discord': 'who', 'Visualizer': 'listen', 'Calendar': 'cal',
            'Countdown': 'until {cd.name}', 'FocusTimer': 'sleep {fo.left}', 'WorldClock': 'date --all', 'Photos': 'open', 'Graphics': 'gpu {gpu.temp}', 'Volume': 'volume', 'ToDo': 'todo'}
CLEAR = '#00000000'

def restyle(style, e, bare):
    e = dict(e)
    kind, fit = e['type'], e.pop('tight', {}).get(style)  # tight: a smaller size where a theme's letters are wider
    icon = e.get('font') in ('$icons', GLYPHS)
    words = kind == 'text' and not icon
    big = words and e['size'] >= 22
    if style == 'Dots':
        if big:
            e.update(font='dots', size=fit or e['size'])
            e.pop('weight', None)
            if e['size'] >= 40 and not bare and 'fillColor' not in e: e['offColor'] = '$fill'
        elif kind == 'bar' and e['h'] <= 9 and e['w'] > 40: e.update(segments=round((e['w'] + 3) / 9), gap=3, radius=3, h=6)
        elif kind == 'ring':
            size = max(2.4, e['thickness'] * .75)
            keep = {k: e[k] for k in ('x', 'y', 'radius', 'start', 'sweep', 'measure', 'field', 'min', 'max', 'showIf', 'hideIf') if k in e}
            e = dict(type='ticks', dots=True, length=0, thickness=size, count=round(6.283 * e['radius'] * e.get('sweep', 360) / 360 / (size * 1.55)), color='$faint', activeColor=e['color'], **keep)
        elif kind == 'graph': e.update(dots=6.5, radius=8, bg=CLEAR)
        elif kind == 'spectrum' and e.get('shape', 'bars') in ('bars', 'mirror') and not bare: e.update(shape='lights', bars=26, gap=3.4)
        elif kind == 'flip': e.update(font='dots', size=e['size'] * .92)
    elif style == 'Retro':
        if words and e['size'] >= 100 and e['y'] < 10: e['y'] += 11  # its capitals are taller
        elif kind == 'bar' and e['h'] <= 9 and not bare: e.update(segments=round(e['w'] / 10), gap=2, radius=1, h=8, y=e['y'] - 1)
        elif kind == 'ring': e.update(round=False, **(dict(dash='0.28 0.12') if e['radius'] >= 60 else {}))
        elif kind == 'graph': e.update(radius=4)
        elif kind == 'rect' and e.get('radius'): e['radius'] = min(e['radius'], 7)
        elif kind == 'month': e['shape'] = 'square'
    elif style == 'Paper':
        if words and e['size'] <= 18 and 'font' not in e: e.update(size=round(e['size'] * 1.17, 1), y=e['y'] - 1, **({'h': round(e['h'] * 1.17 + 4)} if e.get('h', 99) < 30 else {}))
        elif big and fit: e.update(size=fit, y=e['y'] + (e['size'] - fit) * .9)
        elif kind == 'bar' and e['h'] <= 9 and not bare: e.update(bg=CLEAR, stroke='$dim', h=8, y=e['y'] - 1, radius=3)
        elif kind == 'graph': e.update(bg=CLEAR, radius=2)
        elif kind == 'rect' and e.get('radius'): e['radius'] = min(e['radius'], 8)
        elif kind == 'flip': e.update(stroke='$dim', strokeWidth=1.2, seamColor='$dim', radius=5)
        elif kind == 'month': e['size'] = 15
    elif style == 'Neon':
        if big: e.update(glow='$accent', **({'weight': 'normal'} if bare else {}))
        elif kind == 'spectrum' and e.get('shape') == 'mirror': e.update(x=e['x'] + 6, w=e['w'] - 12, glow='$accent')
        elif kind == 'bar' and not bare: e.update(glow=e['color'], h=min(e['h'], 4), y=e['y'] + 1)
        elif kind == 'ring': e.update(glow=e['color'], thickness=round(e['thickness'] * .55, 1))
        elif kind in ('graph', 'spectrum', 'month', 'year'): e['glow'] = '$accent'
        elif kind == 'flip': e.update(stroke='$accent', strokeWidth=1.2)
        if kind == 'graph': e['bg'] = CLEAR
    elif style == 'Terminal':
        if words and 'font' not in e:
            e['font'] = '$mono'
            if big: e.update(size=round(e['size'] * .84, 1), weight='bold', y=e['y'] + e['size'] * .08)
        elif kind == 'bar' and 'segments' not in e: e.update(segments=round(e['w'] / 9), gap=2, radius=0, h=9, y=e['y'] - 1.5, color='$text')
        elif kind == 'graph': e.update(radius=0)
        elif kind == 'rect' and e.get('radius'): e['radius'] = 2
        elif kind == 'spectrum' and 'shape' not in e: e['corner'] = 0
        elif kind == 'flip': e.update(color='$text', font='$mono', radius=4)
        elif kind in ('month', 'year'): e.update(font='$mono', shape='square')
    return e

def background(style, slim, round_=False):
    r = 146 if round_ else None
    return {'LiquidGlass': dict(material='glass', radius=32, bezel=18, refraction=12) if slim else dict(material='glass', radius='$radius'),
            'Midnight': {'color': '$panel', 'radius': 32 if slim else 22, 'border': '$border'},
            'Terminal': {'color': '$term', 'radius': r or 6, 'border': '$border'},
            'Dots': {'color': '$panel', 'radius': r or (32 if slim else 28), 'border': '$border'},
            'Retro': {'color': '$panel', 'radius': r or 14, 'border': '$border', 'borderWidth': 1.5, **({} if round_ else {'stripes': ['$accent', '$accent2', '$text'], 'stripeWidth': 3})},
            'Paper': {'color': '$panel', 'radius': r or 4, 'border': '$border', 'grid': '$grid', 'gridSize': 12, **({} if round_ else {'tape': '$accent2'})},
            'Neon': {'color': '$panel', 'radius': r or (25 if slim else 18), 'border': '$accent', 'borderWidth': 1.5, 'glow': '$accent'}}[style]

# ------------------------------------------------------------------ writing

ORDER = ['Card', 'Slim', 'Large']
written = set()

def tidy(v):
    if isinstance(v, float): return round(v, 1) if round(v, 1) != int(v) else int(v)
    return v

def write(widget, style, look, height, measures, elements, note, extra):
    folder = os.path.join(OUT, widget, style)
    os.makedirs(folder, exist_ok=True)
    order = ORDER.index(look) + 1 if look in ORDER else 4 + sum(1 for w in written if os.path.dirname(w) == folder and os.path.basename(w)[:-5] not in ORDER)
    slim_ = height == H(1)
    bg = background(style, slim_)
    bg = extra.get('background', bg)
    if style not in ('LiquidGlass', 'Midnight') and bg and bg.get('radius') == 146: bg = background(style, False, True)
    j = lambda o: re.sub(r'\\u([0-9a-f]{4})', lambda m: '\\u' + m[1].upper(), json.dumps(o))
    x, y = POS[widget]
    s = '{\n  // %s: %s. Drawn by tools/make-looks.py; edit freely, your changes are kept when Perch updates.\n' % (look, note)
    s += '  "title": %s,\n  "look": "%s", "order": %d,\n' % (j(TITLES.get(widget, widget)), look, order)
    if widget in AUTO: s += '  "autoLoad": true,\n'
    s += '  "x": %d, "y": %d,\n  "width": %d, "height": %d,\n' % (x, y, extra.get('width', 300), height)
    if 'updateMs' in extra or widget == 'NowPlaying': s += '  "updateMs": %d,\n' % extra.get('updateMs', 500 if widget == 'NowPlaying' else 1000)
    if bg: s += '  "background": %s,\n' % j(bg)
    if measures: s += '\n  "measures": {\n' + ',\n'.join('    %s: %s' % (j(k), j(v)) for k, v in measures.items()) + '\n  },\n'
    s += '\n  "elements": [\n' + ',\n'.join('    ' + j({k: tidy(v) for k, v in e.items()}) for e in elements) + '\n  ]\n}\n'
    path = os.path.join(folder, look.replace(' ', '') + '.json')
    open(path, 'w', encoding='utf-8', newline='\n').write(s)
    written.add(path)

def looks_of(style):
    """Every look of one theme, in the order they are listed."""
    base = [('Clock', clock), ('System', system), ('Network', network), ('NowPlaying', now_playing), ('Weather', weather), ('Drives', drives), ('Notes', notes), ('Launcher', launcher), ('Discord', discord)]
    new = [('Visualizer', visualizer), ('Calendar', calendar), ('Countdown', countdown), ('FocusTimer', focus), ('WorldClock', worldclock), ('Photos', photos), ('Graphics', graphics), ('Volume', volume), ('ToDo', todo)]
    if style == 'Terminal': yield from terminal()
    for widget, looks in new if style == 'Terminal' else base + new:
        for l in looks(): yield widget, l
    if style != 'Terminal': yield from extras(style)
    yield from (x for x in morelooks(style) if style != 'Terminal' or x[1][0] in ('Flip', 'Words', 'Fill', 'Lights', 'Year'))

if __name__ == '__main__':
    for STYLE in ('LiquidGlass', 'Midnight', 'Terminal', 'Dots', 'Retro', 'Paper', 'Neon'):
        for widget, (look, height, measures, elements, note, extra) in looks_of(STYLE):
            write(widget, STYLE, look, height, measures, [restyle(STYLE, e, extra.get('background', 1) is None) for e in elements], note, extra)
    print(len(written), 'looks written')
