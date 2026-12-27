"""Draws every built-in look from one layout system, so they all match. Run from anywhere:  python tools/make-looks.py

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
       'Drives': (-624, 392), 'Notes': (-624, 544), 'Launcher': (-936, 12), 'Discord': (-936, 240)}
AUTO = {'Clock', 'System', 'Network', 'NowPlaying', 'Weather'}
TITLES = {'NowPlaying': 'Now Playing'}
ICON = {'Clock': '\uE823', 'System': '\uE950', 'Network': '\uE968', 'NowPlaying': '\uE8D6', 'Weather': '\uE707', 'Drives': '\uEDA2',
        'Notes': '\uE70B', 'Launcher': '\uE8FC', 'Discord': '\uE8F2'}
WEATHER = {'weather': {'type': 'weather', 'latitude': '$latitude', 'longitude': '$longitude', 'units': '$units'}}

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
    return [I(27, 26, ICON[widget]), SB(42, 17, title, w=130 if right else 200, **k)] + ([T(280, 19, right, CAP, '$dim', align='right')] if right else [])

def row(y, label, value, m, color='$accent', **k):
    return [T(20, y, label, **k), SB(280, y, value, align='right', **k), BAR(20, y + 23, 260, m, color, **k)]

def dial(x, m, value, label, sub, color='$accent', size=NUM, click=None, **k):
    e = [R(x - 62, 42, 124, 150, 14, hoverColor='$fill', onClick=click[0], tooltip=click[1], **k)] if click else []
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
    e[1]['warnAt'] = 90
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
    paper = dict(material='glass', radius='$radius', tint='$accent', tintAmount=.85, lift=.1, dim=0) if glass else {'color': '$accent', 'radius': 6}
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
    bg = {'LiquidGlass': dict(material='glass', radius=32, bezel=18, refraction=12) if slim_ else dict(material='glass', radius='$radius'),
          'Midnight': {'color': '$panel', 'radius': 32 if slim_ else 22, 'border': '$border'}, 'Terminal': {'color': '$term', 'radius': 6, 'border': '$border'}}[style]
    bg = extra.get('background', bg)
    j = lambda o: re.sub(r'\\u([0-9a-f]{4})', lambda m: '\\u' + m[1].upper(), json.dumps(o))
    x, y = POS[widget]
    s = '{\n  // %s: %s. Drawn by tools/make-looks.py; edit freely, your changes are kept when Perch updates.\n' % (look, note)
    s += '  "title": %s,\n  "look": "%s", "order": %d,\n' % (j(TITLES.get(widget, widget)), look, order)
    if widget in AUTO: s += '  "autoLoad": true,\n'
    s += '  "x": %d, "y": %d,\n  "width": %d, "height": %d,\n' % (x, y, extra.get('width', 300), height)
    if 'updateMs' in extra or widget == 'NowPlaying': s += '  "updateMs": %d,\n' % extra.get('updateMs', 500)
    if bg: s += '  "background": %s,\n' % j(bg)
    if measures: s += '\n  "measures": {\n' + ',\n'.join('    %s: %s' % (j(k), j(v)) for k, v in measures.items()) + '\n  },\n'
    s += '\n  "elements": [\n' + ',\n'.join('    ' + j({k: tidy(v) for k, v in e.items()}) for e in elements) + '\n  ]\n}\n'
    path = os.path.join(folder, look.replace(' ', '') + '.json')
    open(path, 'w', encoding='utf-8', newline='\n').write(s)
    written.add(path)

if __name__ == '__main__':
    BASE = [('Clock', clock), ('System', system), ('Network', network), ('NowPlaying', now_playing), ('Weather', weather), ('Drives', drives), ('Notes', notes), ('Launcher', launcher), ('Discord', discord)]
    for style in ('LiquidGlass', 'Midnight'):
        for widget, looks in BASE:
            for l in looks(): write(widget, style, *l)
        for widget, l in extras(style): write(widget, style, *l)
    for widget, l in terminal(): write(widget, 'Terminal', *l)
    print(len(written), 'looks written')
