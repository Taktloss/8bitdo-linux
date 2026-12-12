#!/usr/bin/env python3
"""Generates Views/ControllerView.axaml – own vector drawing of a Pro 3 style pad (no 8BitDo artwork).

Layout idea: the controller sits in the middle, every mappable part gets a callout in a column on its
side.  A callout reads "[physical key] output" and is joined to its part by a leader line that runs
horizontally at a hand-picked height ("lane") and, where a part is hidden behind another one, turns
by 90 degrees to reach it from below/above.  Callout rows are spread with a minimum gap and joined to
their lane by a short diagonal ("joggle"); because rows and lanes are both sorted top-to-bottom the
joggles never cross, and the lanes themselves were chosen so no leader crosses another leader or a
foreign part.  `check()` verifies that at generation time.

Slot indices = Pro3KeySlot: A0 B1 X2 Y3 L1 4 R1 5 L2 6 R2 7 L3 8 R3 9 Select10 Start11 Star12 Home13
Up14 Down15 Left16 Right17 P1 18 (R4) P2 19 (L4) P3 20 P4 21.
Run from src/EightBitDo.Gui:  python3 tools/gen_controller.py
"""
import os
import re

W, H = 940, 550          # canvas (design units, scaled by a Viewbox)
DX = 20                  # base geometry below is drawn around x=450; shift to centre it in W
COLW = 160               # callout column width (left: 0..COLW, right: W-COLW..W)
ROW_H = 38               # callout height
GAP = 46                 # minimum distance between callout rows
JOG = 20                 # width of the diagonal joggle next to the column

# keycap glyph colours in the callouts (blue Pro 3 variant: X/Y light grey, A teal, B red)
FACE = {"X": "#d9dbe2", "Y": "#d9dbe2", "A": "#33d1b0", "B": "#ff5d66"}


def mirror(x):
    return 900 - x


# ---------------------------------------------------------------- body outline (left half, mirrored)
# Traced by eye after photos of the real pad: SNES-like wide upper shell, long grips, narrow bridge.
LEFT_HALF = [  # cubic segments from top centre, counter-clockwise, to bottom centre
    ((370, 130), (290, 130), (250, 134)),
    ((200, 139), (172, 168), (171, 215)),
    ((170, 262), (172, 302), (178, 342)),
    ((186, 400), (198, 462), (216, 490)),
    ((234, 516), (282, 518), (296, 492)),
    ((306, 472), (314, 440), (328, 412)),
    ((342, 390), (372, 384), (405, 385)),
    ((425, 385), (440, 386), (450, 386)),
]
TOP = 131


def body_path(scale=1.0, cy=300):
    def p(x, y):
        x = 450 + (x - 450) * scale
        y = cy + (y - cy) * scale
        return f"{x + DX:.1f},{y:.1f}"
    d = [f"M {p(450, TOP)}"]
    for c1, c2, e in LEFT_HALF:
        d.append(f"C {p(*c1)} {p(*c2)} {p(*e)}")
    pts = [(450, TOP)] + [s[2] for s in LEFT_HALF]
    for i in range(len(LEFT_HALF) - 1, -1, -1):
        c1, c2, _ = LEFT_HALF[i]
        start = pts[i]
        d.append(f"C {p(mirror(c2[0]), c2[1])} {p(mirror(c1[0]), c1[1])} {p(mirror(start[0]), start[1])}")
    return " ".join(d) + " Z"


def mirror_path(d):
    """Mirror every 'x,y' pair of a path string around x=450."""
    return re.sub(r"(-?[\d.]+),(-?[\d.]+)", lambda m: f"{mirror(float(m.group(1))):g},{m.group(2)}", d)


# ---------------------------------------------------------------- parts
# kind: circle (cx, cy, r, style) | rect (x, y, w, h, corner radius, style) | stick (cx, cy)
#       | path (data in base coords, style)
# style picks the look: light / teal / red / star / home / shoulder / trigger / paddle / slider
# route: lane y, then the remaining points of the leader (the last one is the anchor on the part)
DPX, DPY, ARM, REACH = 276, 228, 17, 50


def dpad():
    a, r = ARM, REACH
    return {
        14: ("rect", (DPX - a, DPY - r, 2 * a, r - a, "5,5,0,0", "dpad:up")),
        15: ("rect", (DPX - a, DPY + a, 2 * a, r - a, "0,0,5,5", "dpad:down")),
        16: ("rect", (DPX - r, DPY - a, r - a, 2 * a, "5,0,0,5", "dpad:left")),
        17: ("rect", (DPX + a, DPY - a, r - a, 2 * a, "0,5,5,0", "dpad:right")),
    }


SR, CR = 46, 31          # stick collar / cap radius
LSX, RSX, SY = 362, 538, 318
DP = dpad()
FRONT_L = [  # slot, kind, geometry, lane, points
    (6, "rect", (334, 117, 50, 30, "9,9,3,3", "shoulder"), 96, [(359, 96), (359, 118)]),
    (4, "rect", (198, 121, 126, 32, "16,12,3,3", "shoulder"), 108, [(262, 108), (262, 122)]),
    (10, "rect", (402, 220, 44, 16, "8", "light"), 157, [(424, 157), (424, 220)]),
    (14, *DP[14], 195, [(DPX - ARM, 195)]),
    (16, *DP[16], 228, [(DPX - REACH, 228)]),
    (15, *DP[15], 262, [(DPX - ARM, 262)]),
    (17, *DP[17], 292, [(308, 292), (308, DPY + ARM)]),
    (12, "circle", (276, 330, 13, "star"), 330, [(263, 330)]),
    (8, "stick", (LSX, SY), 356, [(LSX - 26, 356)]),
]
FRONT_R = [
    (7, "rect", (mirror(384), 117, 50, 30, "9,9,3,3", "shoulder"), 96, [(mirror(359), 96), (mirror(359), 118)]),
    (5, "rect", (mirror(324), 121, 126, 32, "12,16,3,3", "shoulder"), 108, [(mirror(262), 108), (mirror(262), 122)]),
    (11, "rect", (mirror(446), 220, 44, 16, "8", "light"), 157, [(mirror(424), 157), (mirror(424), 220)]),
    (2, "circle", (624, 188, 19, "light"), 188, [(643, 188)]),
    (0, "circle", (672, 230, 19, "teal"), 230, [(691, 230)]),
    (1, "circle", (624, 272, 19, "red"), 272, [(643, 272)]),
    (3, "circle", (576, 230, 19, "light"), 303, [(590, 303), (590, 242.8)]),
    (13, "circle", (624, 330, 15, "home"), 330, [(639, 330)]),
    (9, "stick", (RSX, SY), 356, [(RSX + 26, 356)]),
]

# ---- which mapping slot sits where (edit here once verified on the device) ---------------------------
# Back view, by IMAGE side (l = image-left = controller's right side):
#   top_*    = small button on the top edge between bumper and centre (seen from behind)
#   paddle_* = grip paddle (printed "PR" / "PL" on the shell)
# value = (Pro3KeySlot index, small print shown next to the key name on the callout)
BACK_BUTTONS = {
    "paddle_l": (18, ""), "paddle_r": (19, ""),
    "top_l": (21, ""), "top_r": (20, ""),
}
# Front view: the small top-edge buttons next to the bumpers (controller's left / right side)
FRONT_TOP = {"top_l": (20, ""), "top_r": (21, "")}
CHIP_NOTE = {slot: note for slot, note in BACK_BUTTONS.values() if note}

# Back view, seen from behind like on the photos: the right grip (R4 / "PR") is on the LEFT of the image.
PADDLE = ("M 300,262 C 318,255 343,257 347,272 L 347,300 C 347,319 335,331 318,339 "
          "C 303,346 289,341 287,326 L 285,290 C 284,274 288,265 300,262 Z")
BACK_L = [  # image-left column = controller's right side
    (5, "rect", (226, 121, 116, 34, "16,10,3,3", "shoulder"), 131, [(228, 131)]),
    (7, "rect", (248, 136, 86, 44, "10,10,16,16", "trigger"), 158, [(248, 158)]),
    (BACK_BUTTONS["top_l"][0], "rect", (346, 152, 44, 16, "8", "slider"), 197, [(368, 197), (368, 168)]),
    (BACK_BUTTONS["paddle_l"][0], "path", (PADDLE, "paddle"), 300, [(285.5, 300)]),
]
BACK_R = [
    (4, "rect", (mirror(342), 121, 116, 34, "10,16,3,3", "shoulder"), 131, [(mirror(228), 131)]),
    (6, "rect", (mirror(334), 136, 86, 44, "10,10,16,16", "trigger"), 158, [(mirror(248), 158)]),
    (BACK_BUTTONS["top_r"][0], "rect", (mirror(390), 152, 44, 16, "8", "slider"), 197, [(mirror(368), 197), (mirror(368), 168)]),
    (BACK_BUTTONS["paddle_r"][0], "path", (mirror_path(PADDLE), "paddle"), 300, [(mirror(285.5), 300)]),
]


def rows_for(lanes):
    """Isotonic fit: rows as close to their lanes as possible, at least GAP apart."""
    t = [l - i * GAP for i, l in enumerate(lanes)]
    blocks = []  # [sum, count]
    for v in t:
        blocks.append([v, 1])
        while len(blocks) > 1 and blocks[-2][0] / blocks[-2][1] > blocks[-1][0] / blocks[-1][1]:
            s, c = blocks.pop()
            blocks[-1][0] += s
            blocks[-1][1] += c
    out = []
    for s, c in blocks:
        out += [s / c] * c
    rows = [v + i * GAP for i, v in enumerate(out)]
    shift = max(0, ROW_H / 2 + 4 - rows[0])
    return [r + shift for r in rows]


# ---------------------------------------------------------------- geometry checks
def segs(poly):
    return list(zip(poly, poly[1:]))


def cross(a, b):
    (p1, p2), (p3, p4) = a, b

    def o(p, q, r):
        v = (q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0])
        return (v > 1e-9) - (v < -1e-9)
    return o(p1, p2, p3) * o(p1, p2, p4) < 0 and o(p3, p4, p1) * o(p3, p4, p2) < 0


def check(leaders):
    for i in range(len(leaders)):
        for j in range(i + 1, len(leaders)):
            for a in segs(leaders[i][1]):
                for b in segs(leaders[j][1]):
                    if cross(a, b):
                        raise SystemExit(f"leader of slot {leaders[i][0]} crosses slot {leaders[j][0]}")


# ---------------------------------------------------------------- AXAML emitters
def b(slot, prop, conv=None):
    c = f", Converter={{x:Static vm:Converters.{conv}}}" if conv else ""
    return f"{{Binding Mapping[{slot}].{prop}{c}}}"


def cmd(slot):
    return (f'Command="{{Binding SelectKeyCommand}}" CommandParameter="{{Binding Mapping[{slot}]}}" '
            f'Classes.down="{{Binding Mapping[{slot}].IsPressed}}" Classes.blind="{{Binding Mapping[{slot}].LiveBlind}}" ToolTip.Tip="{b(slot, "Label")}"')


FILL = {"light": "KeyLight", "teal": "KeyTeal", "red": "KeyRed", "star": "BodyKey", "home": "BodyKey",
        "shoulder": "ShoulderGrad", "trigger": "TriggerGrad", "paddle": "PaddleGrad", "slider": "KeyLight"}
LETTER = {"light": "#8a8d98", "teal": "#f4fffc", "red": "#fff4f4"}
TRI = {"up": "M 0,7 L 5,0 L 10,7 Z", "down": "M 0,0 L 10,0 L 5,7 Z",
       "left": "M 7,0 L 7,10 L 0,5 Z", "right": "M 0,0 L 7,5 L 0,10 Z"}


def ring(slot, shape, margin, extra=""):
    """Hover outline + selection ring for a part (shape = Ellipse/Border/Path)."""
    sel = b(slot, "IsSelected", "SelectedRing")
    if shape == "Ellipse":
        return (f'                <Ellipse Classes="hl" Margin="{margin + 1}" StrokeThickness="2"/>\n'
                f'                <Ellipse Margin="{margin - 1}" StrokeThickness="3" Stroke="{sel}"/>')
    if shape == "Border":
        return (f'                <Border Classes="hl" Margin="{margin + 1}" CornerRadius="{extra}" BorderThickness="2"/>\n'
                f'                <Border Margin="{margin - 1}" CornerRadius="{extra}" BorderThickness="3" BorderBrush="{sel}"/>')
    return (f'                <Path Classes="hl" Data="{extra}" StrokeThickness="2.5"/>\n'
            f'                <Path Data="{extra}" StrokeThickness="3.5" Stroke="{sel}"/>')


def grow(rad, d):
    return ",".join(f"{float(v) + d:g}" for v in str(rad).split(","))


def shift(d, ox, oy):
    return re.sub(r"(-?[\d.]+),(-?[\d.]+)",
                  lambda m: f"{float(m.group(1)) - ox:g},{float(m.group(2)) - oy:g}", d)


def part(slot, kind, g, glyph):
    o = []
    if kind == "circle":
        cx, cy, r, style = g
        m = 5
        o.append(f'        <Button Classes="part" {cmd(slot)} Canvas.Left="{cx - r - m + DX}" Canvas.Top="{cy - r - m}">')
        o.append(f'            <Panel Width="{2 * (r + m)}" Height="{2 * (r + m)}">')
        o.append(f'                <Ellipse Margin="{m}" Fill="#000" Opacity="0.35" RenderTransform="translate(0px,2px)"/>')
        if style == "home":
            o.append(f'                <Ellipse Margin="{m}" Fill="{{StaticResource BodyKey}}" Stroke="#262979" StrokeThickness="1"/>')
            o.append(f'                <Ellipse Margin="{m + 2.5}" Stroke="#cfd1d8" StrokeThickness="2.6"/>')
            o.append(f'                <Ellipse Margin="{m + 7}" Fill="#3a3d9c" Stroke="#5a5fc6" StrokeThickness="1" StrokeDashArray="1,1.6"/>')
        else:
            edge = "#262979" if style == "star" else "#40000000"
            o.append(f'                <Ellipse Margin="{m}" Fill="{{StaticResource {FILL[style]}}}" Stroke="{edge}" StrokeThickness="1"/>')
            o.append(f'                <Ellipse Margin="{m + 1.5}" Stroke="#ffffff" StrokeThickness="1" Opacity="0.22"/>')
            if style == "star":
                o.append('                <TextBlock Text="★" Foreground="#a4a8ee" FontSize="12" HorizontalAlignment="Center" VerticalAlignment="Center"/>')
            elif glyph:
                o.append(f'                <TextBlock Text="{glyph}" Foreground="{LETTER[style]}" FontSize="17" FontWeight="Bold" '
                         'HorizontalAlignment="Center" VerticalAlignment="Center" Margin="0,0,0,1"/>')
        o.append(ring(slot, "Ellipse", m))
    elif kind == "stick":
        cx, cy = g
        m, R = 4, SR
        o.append(f'        <Button Classes="part" {cmd(slot)} Canvas.Left="{cx - R - m + DX}" Canvas.Top="{cy - R - m}">')
        o.append(f'            <Panel Width="{2 * (R + m)}" Height="{2 * (R + m)}">')
        o.append(f'                <Ellipse Margin="{m}" Fill="{{StaticResource CollarGrad}}" Stroke="#24276f" StrokeThickness="1.2"/>')
        o.append(f'                <Ellipse Margin="{m + 1.5}" Stroke="#8d92ea" StrokeThickness="1" Opacity="0.45"/>')
        o.append(f'                <Ellipse Margin="{R + m - CR - 4}" Fill="#1d1f5c"/>')
        o.append(f'                <Ellipse Margin="{R + m - CR}" Fill="#000" Opacity="0.4" RenderTransform="translate(0px,3px)"/>')
        o.append(f'                <Ellipse Margin="{R + m - CR}" Fill="{{StaticResource CapGrad}}" Stroke="#8e9099" StrokeThickness="1"/>')
        o.append(f'                <Ellipse Margin="{R + m - CR + 3}" Stroke="#a9abb3" StrokeThickness="2" StrokeDashArray="0.6,1.4"/>')
        o.append(f'                <Ellipse Margin="{R + m - 21}" Fill="{{StaticResource CapDish}}"/>')
        o.append(ring(slot, "Ellipse", m))
    elif kind == "rect":
        x, y, w, h, rad, style = g
        m = 4
        o.append(f'        <Button Classes="part" {cmd(slot)} Canvas.Left="{x - m + DX}" Canvas.Top="{y - m}">')
        o.append(f'            <Panel Width="{w + 2 * m}" Height="{h + 2 * m}">')
        if style.startswith("dpad"):
            o.append(f'                <Border Margin="{m}" CornerRadius="{rad}" Background="{{StaticResource KeyLight}}"/>')
            o.append(f'                <Path Data="{TRI[style[5:]]}" Fill="#a3a6b0" HorizontalAlignment="Center" VerticalAlignment="Center"/>')
        elif style == "trigger":
            o.append(f'                <Border Margin="{m}" CornerRadius="{rad}" Background="{{StaticResource TriggerGrad}}" BorderBrush="#7d8089" BorderThickness="1"/>')
            o.append(f'                <Border Margin="{m + 7},{m + 6},{m + 7},{m + 12}" CornerRadius="10" Background="{{StaticResource TriggerDish}}"/>')
        elif style == "slider":
            o.append(f'                <Border Margin="{m}" CornerRadius="{rad}" Background="#23256a" BorderBrush="#5b60c4" BorderThickness="1"/>')
            knob = "Left" if x < 450 else "Right"
            o.append(f'                <Ellipse Margin="{m + 1}" Width="{h - 2}" Height="{h - 2}" HorizontalAlignment="{knob}" '
                     'Fill="{StaticResource KeyLight}" Stroke="#8e9099" StrokeThickness="1"/>')
        else:
            line = ' BorderBrush="#7d8089" BorderThickness="1"' if style == "shoulder" else ""
            o.append(f'                <Border Margin="{m}" CornerRadius="{rad}" Background="{{StaticResource {FILL[style]}}}"{line}/>')
        o.append(ring(slot, "Border", m, grow(rad, 2)))
    elif kind == "path":
        d, style = g
        xs = [float(v) for v in re.findall(r"(-?[\d.]+),", d)]
        ys = [float(v) for v in re.findall(r",(-?[\d.]+)", d)]
        ox, oy = min(xs) - 5, min(ys) - 5
        ld = shift(d, ox, oy)
        o.append(f'        <Button Classes="part" {cmd(slot)} Canvas.Left="{ox + DX:g}" Canvas.Top="{oy:g}">')
        o.append(f'            <Panel Width="{max(xs) - ox + 5:g}" Height="{max(ys) - oy + 5:g}">')
        o.append(f'                <Path Data="{shift(d, ox, oy - 3)}" Fill="#000" Opacity="0.35"/>')
        o.append(f'                <Path Data="{ld}" Fill="{{StaticResource {FILL[style]}}}" Stroke="#24276f" StrokeThickness="1.2"/>')
        o.append(f'                <Path Data="{shift(d, ox - 0.8, oy - 1)}" Stroke="#8d92ea" StrokeThickness="1" Opacity="0.45"/>')
        o.append(ring(slot, "Path", 0, ld))
    o.append('            </Panel>')
    o.append('        </Button>')
    return "\n".join(o)


def callout(slot, side, row, note=""):
    """[key] output pill; anchored to the inner edge of its column."""
    left = 0 if side == "L" else W - COLW - 3
    align = "Right" if side == "L" else "Left"
    face = FACE.get(SHORT.get(slot, ""), "#d4d5da")
    extra = (f'\n                                    <TextBlock Text="{note}" Foreground="#8f949e" FontSize="11" FontWeight="SemiBold" '
             'VerticalAlignment="Center" Margin="4,1,0,0"/>') if note else ""
    return f'''        <Panel Canvas.Left="{left}" Canvas.Top="{row - ROW_H / 2 - 3:.1f}" Width="{COLW + 3}" Height="{ROW_H + 6}">
            <Button Classes="part callout" HorizontalAlignment="{align}" {cmd(slot)}>
                <Panel>
                    <Border CornerRadius="11" BorderThickness="2" BorderBrush="{b(slot, "IsSelected", "SelectedRing")}"/>
                    <Border Margin="3" Height="{ROW_H}" CornerRadius="8" BorderThickness="1.5" Padding="5,0,13,0"
                            Background="{b(slot, "IsChanged", "ChangedFill")}" BorderBrush="{b(slot, "IsChanged", "ChangedBorder")}">
                        <StackPanel Orientation="Horizontal" Spacing="10">
                            <Border MinWidth="28" Height="28" Padding="5,0" CornerRadius="6" Background="#383b42" VerticalAlignment="Center">
                                <StackPanel Orientation="Horizontal" HorizontalAlignment="Center">
                                    <TextBlock Text="{b(slot, "Short")}" Foreground="{face}" FontSize="14" FontWeight="Bold"
                                               VerticalAlignment="Center"/>{extra}
                                </StackPanel>
                            </Border>
                            <TextBlock Text="{b(slot, "Badge")}" FontSize="19" FontWeight="SemiBold" VerticalAlignment="Center"
                                       Foreground="{b(slot, "IsChanged", "ChangedBrush")}"/>
                        </StackPanel>
                    </Border>
                    <Border Classes="hov" Margin="3" CornerRadius="8" IsHitTestVisible="False"/>
                </Panel>
            </Button>
        </Panel>'''


SHORT = {0: "A", 1: "B", 2: "X", 3: "Y"}
GLYPH = {0: "A", 1: "B", 2: "X", 3: "Y"}


def side(items, side_name, rows):
    leaders, lines, dots = [], [], []
    for (slot, kind, g, lane, pts), row in zip(items, rows):
        # everything in base coords (centre 450); canvas x = base + DX
        if side_name == "L":
            sx, jx = COLW + 4 - DX, COLW + 4 + JOG - DX
        else:
            sx, jx = W - COLW - 4 - DX, W - COLW - 4 - JOG - DX
        poly = [(sx, row), (jx, lane)] + pts
        leaders.append((slot, poly))
        txt = " ".join(f"{x + DX:.1f},{y:.1f}" for x, y in poly)
        lines.append(f'        <Polyline Points="{txt}" Stroke="{b(slot, "IsSelected", "LeaderBrush")}" '
                     f'StrokeThickness="1.4" StrokeJoin="Round"/>')
        ax, ay = pts[-1]
        dots.append(f'        <Ellipse Canvas.Left="{ax + DX - 4:.1f}" Canvas.Top="{ay - 4:.1f}" Width="8" Height="8" '
                    f'Fill="{b(slot, "IsSelected", "LeaderBrush")}" Stroke="#f4f4f6" StrokeThickness="1.5" IsHitTestVisible="False"/>')
    return leaders, lines, dots


# ---------------------------------------------------------------- optional photo skin (Skins.cs)
# Photos are NOT part of the app; users may drop their own cut-outs into
# ~/.local/share/8bitdo-linux/skins/pro3/{front,back}.png.  Hotspots are measured on the vendor's
# product renders (front: 260 px straight-on render with the stand cut away; back: 1591 px render
# seen from behind) and expressed in photo pixels; the photo is stretched into PHOTO_*["rect"].
# hotspot shapes: ("ell", cx, cy, rx, ry) | ("rr", x, y, w, h, radius) | ("path", data) – all photo px
def photo_map(cfg):
    pw, ph = cfg["size"]
    x0, y0, w = cfg["rect"]
    s = w / pw
    return s, (lambda px: x0 + px * s), (lambda py: y0 + py * s)


PHOTO_BACK = {"source": "BackPhoto", "size": (1374, 897), "rect": (171, 124, 558)}
_s, _fx, _fy = photo_map(PHOTO_BACK)


def _mx(px):  # mirror in photo px (the render is symmetric)
    return PHOTO_BACK["size"][0] - px


def _mpath(d):
    return re.sub(r"(-?[\d.]+),", lambda m: f"{_mx(float(m.group(1))):g},", d)


# measured on the 1374x897 cut-out of the vendor's back render (bumper arc, trigger, top-edge button, paddle)
BUMPER_B = "M 138,84 C 146,50 185,26 245,16 L 300,10 L 300,0 L 418,0 L 418,14 L 300,24 C 250,32 200,48 168,84 Z"
PADDLE_B = ("M 300,350 C 330,343 400,343 425,347 C 440,352 440,365 440,380 L 438,440 C 410,450 345,470 320,510 "
            "C 312,528 300,540 290,530 C 272,500 270,430 280,385 C 284,362 290,352 300,350 Z")


def back_photo(side):
    """Hotspots of one image side ('l' = image-left = controller's right side)."""
    t = BACK_BUTTONS
    m = (lambda x: x) if side == "l" else _mx
    mp = (lambda d: d) if side == "l" else _mpath
    ms = (lambda x: x) if side == "l" else mirror
    bumper, trigger = (5, 7) if side == "l" else (4, 6)
    return [
        (t["top_" + side][0], "hot", ("rr", m(480) - 35, 4, 70, 17, 8), 100, [(ms(_fx(480)), 100), (ms(_fx(480)), _fy(4))]),
        (bumper, "hot", ("path", mp(BUMPER_B)), 152, [(ms(_fx(150)), 152)]),
        (trigger, "hot", ("rr", m(410) if side == "r" else 195, 27, 215, 108, 30), _fy(100), [(ms(_fx(205)), _fy(100))]),
        (t["paddle_" + side][0], "hot", ("path", mp(PADDLE_B)), _fy(440), [(ms(_fx(276)), _fy(440))]),
    ]


PHOTO_BACK_L = back_photo("l")
PHOTO_BACK_R = back_photo("r")

# Front: cut-out of the vendor's 1500x1500 front render (stand removed), trimmed to 1358x897.
PHOTO_FRONT = {"source": "FrontPhoto", "size": (1358, 897), "rect": (171, 124, 558)}
_s, _fx, _fy = photo_map(PHOTO_FRONT)


def _fmx(px):
    return 1356 - px   # symmetry axis of the front render (photo px)


def _arm(cx, cy, dx, dy):  # D-pad arm hotspot in photo px
    a, r = 37, 110
    if dx:
        x = cx + a if dx > 0 else cx - r
        return ("rr", x, cy - a, r - a, 2 * a, 6)
    y = cy + a if dy > 0 else cy - r
    return ("rr", cx - a, y, 2 * a, r - a, 6)


BUMPER_F = "M 140,84 C 150,45 200,15 300,6 L 420,3 L 420,14 L 300,20 C 230,28 175,55 160,86 Z"
DPF = (304, 227)
_tl, _tr = FRONT_TOP["top_l"][0], FRONT_TOP["top_r"][0]
PHOTO_FRONT_L = [
    (_tl, "hot", ("rr", 441, 2, 68, 16, 7), 100, [(_fx(475), 100), (_fx(475), _fy(3))]),
    (4, "hot", ("path", BUMPER_F), 114, [(_fx(300), 114), (_fx(300), _fy(8))]),
    (10, "hot", ("rr", 566, 203.5, 100, 33, 16.5), 165.5, [(_fx(616), 165.5), (_fx(616), _fy(203.5))]),
    (14, "hot", _arm(*DPF, 0, -1), 187, [(_fx(267), 187)]),
    (16, "hot", _arm(*DPF, -1, 0), _fy(227), [(_fx(194), _fy(227))]),
    (15, "hot", _arm(*DPF, 0, 1), 247.5, [(_fx(267), 247.5)]),
    (17, "hot", _arm(*DPF, 1, 0), 272, [(320, 272), (320, _fy(264))]),
    (12, "hot", ("ell", 307, 444, 28, 28), _fy(444), [(_fx(279), _fy(444))]),
    (8, "hot", ("ell", 474, 404, 103, 103), 326, [(_fx(474) - 22.2, 326)]),
]
PHOTO_FRONT_R = [
    (_tr, "hot", ("rr", _fmx(509), 2, 68, 16, 7), 100, [(_fx(_fmx(475)), 100), (_fx(_fmx(475)), _fy(3))]),
    (5, "hot", ("path", re.sub(r"(-?[\d.]+),", lambda m: f"{_fmx(float(m.group(1))):g},", BUMPER_F)), 114,
     [(_fx(_fmx(300)), 114), (_fx(_fmx(300)), _fy(8))]),
    (2, "hot", ("ell", 1051, 137, 47, 47), _fy(137), [(_fx(1098), _fy(137))]),
    (0, "hot", ("ell", 1157, 224, 47, 47), _fy(224), [(_fx(1204), _fy(224))]),
    (1, "hot", ("ell", 1051, 317, 47, 47), _fy(317), [(_fx(1098), _fy(317))]),
    (3, "hot", ("ell", 945, 224, 47, 47), 282.6, [(576, 282.6), (576, 225.6)]),
    (13, "hot", ("ell", 1051, 444, 36, 36), _fy(444), [(_fx(1087), _fy(444))]),
    (9, "hot", ("ell", 882, 404, 103, 103), 326, [(_fx(882) + 22.2, 326)]),
    # Start: reached from below between the sticks (from above it would cross X / the R1 bumper)
    (11, "hot", ("rr", 692, 203.5, 100, 33, 16.5), 342, [(_fx(742), 342), (_fx(742), _fy(236.5))]),
]


def hotspot(slot, shape, cfg):
    """Transparent clickable area on a photo: hover outline, accent outline when changed, selection ring."""
    s, fx, fy = photo_map(cfg)
    sel = b(slot, "IsSelected", "SelectedRing")
    chg = b(slot, "IsChanged")
    kind = shape[0]
    m = 5
    if kind == "path":
        d = shape[1]
        xs = [float(v) for v in re.findall(r"(-?[\d.]+),", d)]
        ys = [float(v) for v in re.findall(r",(-?[\d.]+)", d)]
        ox, oy = min(xs), min(ys)
        sd = re.sub(r"(-?[\d.]+),(-?[\d.]+)",
                    lambda mm: f"{(float(mm.group(1)) - ox) * s + m:.1f},{(float(mm.group(2)) - oy) * s + m:.1f}", d)
        w, h = (max(xs) - ox) * s + 2 * m, (max(ys) - oy) * s + 2 * m
        left, top = fx(ox) - m, fy(oy) - m
        body = (f'                <Path Data="{sd}" Fill="#01000000"/>\n'
                f'                <Path Data="{sd}" Stroke="#3fa9e6" StrokeThickness="2" StrokeDashArray="2,1.5" IsVisible="{chg}"/>\n'
                f'                <Path Classes="hl" Data="{sd}" StrokeThickness="2.5"/>\n'
                f'                <Path Data="{sd}" StrokeThickness="3.5" Stroke="{sel}"/>')
    else:
        if kind == "ell":
            _, cx, cy, rx, ry = shape
            x, y, ww, hh = cx - rx, cy - ry, 2 * rx, 2 * ry
        else:
            _, x, y, ww, hh, _r = shape
        left, top = fx(x) - m, fy(y) - m
        w, h = ww * s + 2 * m, hh * s + 2 * m
        if kind == "ell":
            body = (f'                <Ellipse Margin="{m}" Fill="#01000000"/>\n'
                    f'                <Ellipse Margin="{m - 2}" Stroke="#3fa9e6" StrokeThickness="2" StrokeDashArray="2,1.5" IsVisible="{chg}"/>\n'
                    f'                <Ellipse Classes="hl" Margin="{m - 2}" StrokeThickness="2"/>\n'
                    f'                <Ellipse Margin="{m - 4}" StrokeThickness="3" Stroke="{sel}"/>')
        else:
            r = shape[5] * s
            body = (f'                <Border Margin="{m}" CornerRadius="{r:.1f}" Background="#01000000"/>\n'
                    f'                <Border Margin="{m - 2}" CornerRadius="{r + 2:.1f}" BorderBrush="#3fa9e6" BorderThickness="2" IsVisible="{chg}"/>\n'
                    f'                <Border Classes="hl" Margin="{m - 2}" CornerRadius="{r + 2:.1f}" BorderThickness="2"/>\n'
                    f'                <Border Margin="{m - 4}" CornerRadius="{r + 4:.1f}" BorderThickness="3" BorderBrush="{sel}"/>')
    return (f'        <Button Classes="part" {cmd(slot)} Canvas.Left="{left + DX:.1f}" Canvas.Top="{top:.1f}">\n'
            f'            <Panel Width="{w:.1f}" Height="{h:.1f}">\n{body}\n            </Panel>\n        </Button>')


def canvas(left, right, name, visible, back, photo=None):
    o = [f'    <Canvas Name="{name}" Width="{W}" Height="{H}" IsVisible="{visible}">']
    rows_l = rows_for([it[3] for it in left])
    rows_r = rows_for([it[3] for it in right])
    rows_l = rows_r = [(x + y) / 2 for x, y in zip(rows_l, rows_r)]  # calm, symmetric columns
    items = left + right
    if photo is not None:
        x0, y0, w = photo["rect"]
        pw, ph = photo["size"]
        o.append(f'        <Image Canvas.Left="{x0 + DX:.1f}" Canvas.Top="{y0:.1f}" Width="{w:.1f}" Height="{w * ph / pw:.1f}" '
                 f'Stretch="Uniform" RenderOptions.BitmapInterpolationMode="HighQuality" Source="{{x:Static local:Skins.{photo["source"]}}}" IsHitTestVisible="False"/>')
        for it in items:
            o.append(hotspot(it[0], it[2], photo))
        if back:
            o.append(f'        <TextBlock Canvas.Left="{DX}" Canvas.Top="{H - 20}" Width="900" TextAlignment="Center" '
                     'Text="Ansicht von hinten: Paddle PR liegt hier links, PL rechts" Foreground="#8b8f97" FontSize="14"/>')
    else:
        # bumpers sit behind the shell; everything else (triggers on the back view too) on top of it
        behind = [it for it in items if it[1] == "rect" and it[2][5] == "shoulder"]
        rest = [it for it in items if it not in behind]
        for it in behind:
            o.append(part(it[0], it[1], it[2], ""))
        o.append(f'        <Path Data="{body_path()}" Fill="{{StaticResource BodyGrad}}" Stroke="#23266c" StrokeThickness="1.2">')
        o.append('            <Path.Effect><DropShadowEffect BlurRadius="30" OffsetX="0" OffsetY="12" Opacity="0.6" Color="#000000"/></Path.Effect>')
        o.append('        </Path>')
        o.append(f'        <Path Data="{body_path(0.985, 300)}" Stroke="#8d92ea" StrokeThickness="1.1" Opacity="0.35"/>')
        if back:
            # mode switch (S / D / S-X) and grip screws: details only, not clickable
            o.append(f'        <Border Canvas.Left="{436 + DX}" Canvas.Top="300" Width="28" Height="13" CornerRadius="6.5" Background="#26296e" IsHitTestVisible="False"/>')
            o.append(f'        <Ellipse Canvas.Left="{445 + DX}" Canvas.Top="301.5" Width="10" Height="10" Fill="#4f53bd" IsHitTestVisible="False"/>')
            for sx in (222, mirror(222)):
                o.append(f'        <Ellipse Canvas.Left="{sx - 4 + DX}" Canvas.Top="452" Width="8" Height="8" Fill="#b7b9c1" Stroke="#2a2d7a" IsHitTestVisible="False"/>')
            o.append(f'        <TextBlock Canvas.Left="{DX}" Canvas.Top="{H - 20}" Width="900" TextAlignment="Center" '
                     'Text="Ansicht von hinten: Paddle PR liegt hier links, PL rechts" Foreground="#8b8f97" FontSize="14"/>')
        else:
            # raised face plate rim
            o.append(f'        <Border Canvas.Left="{186 + DX}" Canvas.Top="144" Width="528" Height="222" CornerRadius="84" '
                     'BorderBrush="#24276f" BorderThickness="1.6" IsHitTestVisible="False"/>')
            o.append(f'        <Border Canvas.Left="{187.5 + DX}" Canvas.Top="145.6" Width="525" Height="219" CornerRadius="83" '
                     'BorderBrush="#8d92ea" BorderThickness="1" Opacity="0.45" IsHitTestVisible="False"/>')
            # select/start recess, LEDs, pair button
            o.append(f'        <Border Canvas.Left="{390 + DX}" Canvas.Top="208" Width="120" Height="40" CornerRadius="20" '
                     'Background="#2f3289" BorderBrush="#7c81dc" BorderThickness="0,0,0,1" IsHitTestVisible="False"/>')
            for i, x in enumerate((440, 450, 460)):
                o.append(f'        <Ellipse Canvas.Left="{x - 2 + DX}" Canvas.Top="292" Width="4" Height="4" Fill="#d8cf8a" Opacity="{0.9 if i == 0 else 0.45}"/>')
            o.append(f'        <Border Canvas.Left="{437 + DX}" Canvas.Top="308" Width="26" Height="14" CornerRadius="7" '
                     'Background="#3e42a8" BorderBrush="#8d92ea" BorderThickness="1.2" IsHitTestVisible="False"/>')
            # D-pad shadow
            a, r = ARM, REACH
            o.append(f'        <Border Canvas.Left="{DPX - a + DX}" Canvas.Top="{DPY - r + 3}" Width="{2 * a}" Height="{2 * r}" CornerRadius="5" Background="#000" Opacity="0.3"/>')
            o.append(f'        <Border Canvas.Left="{DPX - r + DX}" Canvas.Top="{DPY - a + 3}" Width="{2 * r}" Height="{2 * a}" CornerRadius="5" Background="#000" Opacity="0.3"/>')
        for it in rest:
            o.append(part(it[0], it[1], it[2], GLYPH.get(it[0], "")))
        if not back:  # D-pad hub with its dimple
            a = ARM
            o.append(f'        <Border Canvas.Left="{DPX - a + DX}" Canvas.Top="{DPY - a}" Width="{2 * a}" Height="{2 * a}" Background="{{StaticResource KeyLight}}" IsHitTestVisible="False"/>')
            o.append(f'        <Ellipse Canvas.Left="{DPX - 9 + DX}" Canvas.Top="{DPY - 9}" Width="18" Height="18" Fill="{{StaticResource DimpleGrad}}" IsHitTestVisible="False"/>')
    lead_l, lines_l, dots_l = side(left, "L", rows_l)
    lead_r, lines_r, dots_r = side(right, "R", rows_r)
    check(lead_l + lead_r)
    o += lines_l + lines_r + dots_l + dots_r
    for it, r in zip(left, rows_l):
        o.append(callout(it[0], "L", r, CHIP_NOTE.get(it[0], "") if back else ""))
    for it, r in zip(right, rows_r):
        o.append(callout(it[0], "R", r, CHIP_NOTE.get(it[0], "") if back else ""))
    o.append('    </Canvas>')
    return "\n".join(o)


RES = '''  <UserControl.Resources>
    <LinearGradientBrush x:Key="BodyGrad" StartPoint="0%,0%" EndPoint="0%,100%">
      <GradientStop Offset="0" Color="#5256c2"/><GradientStop Offset="0.5" Color="#3f43a5"/><GradientStop Offset="1" Color="#2c2f80"/>
    </LinearGradientBrush>
    <LinearGradientBrush x:Key="BodyKey" StartPoint="0%,0%" EndPoint="0%,100%">
      <GradientStop Offset="0" Color="#4549ae"/><GradientStop Offset="1" Color="#363994"/>
    </LinearGradientBrush>
    <LinearGradientBrush x:Key="CollarGrad" StartPoint="0%,0%" EndPoint="0%,100%">
      <GradientStop Offset="0" Color="#5559c6"/><GradientStop Offset="1" Color="#353898"/>
    </LinearGradientBrush>
    <LinearGradientBrush x:Key="KeyLight" StartPoint="0%,0%" EndPoint="0%,100%">
      <GradientStop Offset="0" Color="#eceef2"/><GradientStop Offset="1" Color="#b8bbc4"/>
    </LinearGradientBrush>
    <LinearGradientBrush x:Key="KeyTeal" StartPoint="0%,0%" EndPoint="0%,100%">
      <GradientStop Offset="0" Color="#4fe0c2"/><GradientStop Offset="1" Color="#1fa88d"/>
    </LinearGradientBrush>
    <LinearGradientBrush x:Key="KeyRed" StartPoint="0%,0%" EndPoint="0%,100%">
      <GradientStop Offset="0" Color="#ff6a70"/><GradientStop Offset="1" Color="#d42a36"/>
    </LinearGradientBrush>
    <LinearGradientBrush x:Key="ShoulderGrad" StartPoint="0%,0%" EndPoint="0%,100%">
      <GradientStop Offset="0" Color="#e3e5ea"/><GradientStop Offset="1" Color="#a9acb5"/>
    </LinearGradientBrush>
    <LinearGradientBrush x:Key="TriggerGrad" StartPoint="0%,0%" EndPoint="0%,100%">
      <GradientStop Offset="0" Color="#c9ccd3"/><GradientStop Offset="1" Color="#9a9da7"/>
    </LinearGradientBrush>
    <LinearGradientBrush x:Key="TriggerDish" StartPoint="0%,0%" EndPoint="0%,100%">
      <GradientStop Offset="0" Color="#9fa2ac"/><GradientStop Offset="1" Color="#d6d8de"/>
    </LinearGradientBrush>
    <LinearGradientBrush x:Key="PaddleGrad" StartPoint="0%,0%" EndPoint="100%,100%">
      <GradientStop Offset="0" Color="#4f53bf"/><GradientStop Offset="1" Color="#343794"/>
    </LinearGradientBrush>
    <RadialGradientBrush x:Key="CapGrad" Center="40%,35%" GradientOrigin="40%,35%" RadiusX="70%" RadiusY="70%">
      <GradientStop Offset="0" Color="#f1f2f5"/><GradientStop Offset="1" Color="#a7aab3"/>
    </RadialGradientBrush>
    <LinearGradientBrush x:Key="CapDish" StartPoint="0%,0%" EndPoint="0%,100%">
      <GradientStop Offset="0" Color="#b4b7bf"/><GradientStop Offset="1" Color="#e4e6ea"/>
    </LinearGradientBrush>
    <LinearGradientBrush x:Key="DimpleGrad" StartPoint="0%,0%" EndPoint="0%,100%">
      <GradientStop Offset="0" Color="#a9acb5"/><GradientStop Offset="1" Color="#e6e8ec"/>
    </LinearGradientBrush>
  </UserControl.Resources>'''


xaml = f'''<!-- generated by tools/gen_controller.py – do not edit by hand -->
<UserControl xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:vm="using:EightBitDo.Gui.ViewModels"
             xmlns:local="using:EightBitDo.Gui"
             x:Class="EightBitDo.Gui.Views.ControllerView"
             x:DataType="vm:ProfileEditorViewModel">
{RES}
  <Viewbox Stretch="Uniform" StretchDirection="Both">
  <Panel>
  <Panel IsVisible="{{Binding !ShowBack}}">
{canvas(FRONT_L, FRONT_R, "Front", "{x:Static local:Skins.NoFrontPhoto}", False)}
{canvas(PHOTO_FRONT_L, PHOTO_FRONT_R, "FrontPhoto", "{x:Static local:Skins.HasFrontPhoto}", False, PHOTO_FRONT)}
  </Panel>
  <Panel IsVisible="{{Binding ShowBack}}">
{canvas(BACK_L, BACK_R, "Back", "{x:Static local:Skins.NoBackPhoto}", True)}
{canvas(PHOTO_BACK_L, PHOTO_BACK_R, "BackPhoto", "{x:Static local:Skins.HasBackPhoto}", True, PHOTO_BACK)}
  </Panel>
  </Panel>
  </Viewbox>
</UserControl>
'''
here = os.path.dirname(os.path.abspath(__file__))
open(os.path.join(here, "..", "Views", "ControllerView.axaml"), "w", encoding="utf-8").write(xaml)
print("ok")
