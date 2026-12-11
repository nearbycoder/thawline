"""Thawline UI icons: 128x128 RGBA white glyphs with a soft bevel, tintable in-game.

Each glyph is designed as a 2D signed distance field (see brandkit.py), turned into
an extruded + bevelled Blender curve, and rendered top-down with an orthographic
camera in EEVEE.  The material is a flat emission whose brightness comes from the
surface normal (soft light from the top, slightly darker bottom bevel), so the
icons stay white / light grey and can be tinted any colour by the game.

Usage (from the repo root):
    blender -b --factory-startup -P art/blender/icons.py                # all icons + preview
    blender -b --factory-startup -P art/blender/icons.py -- star lock   # just some icons

Outputs:
    game/Assets/Thawline/Resources/UI/Icons/<name>.png   (128x128 RGBA)
    art/icons_preview.png                                (contact sheet on #0b1222)
"""
import math
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bpy  # noqa: E402
import numpy as np  # noqa: E402

from brandkit import (  # noqa: E402
    Grid, Path, S, U, I, View, add_camera, curve_from_loops, downsample, hex_rgb, loops_bbox,
    load_png_premul, new_material, over, regular_points, render_to_array, repo_path, reset_scene, resize_area,
    save_image, script_args, sd_arc, sd_arrowhead, sd_bar, sd_box, sd_circle, sd_ellipse,
    sd_halfplane, sd_polygon, sd_polyline, sd_ring, sd_rpoly, sd_segment, sd_taper, sd_teardrop,
    sdf_to_loops, setup_render, smooth_union, star_points, tmp_path,
)

ICON_DIR = os.path.join("game", "Assets", "Thawline", "Resources", "UI", "Icons")
PREVIEW = os.path.join("art", "icons_preview.png")

SIZE = 128          # final icon size
SS = 8              # supersampling factor (render 1024 -> box-filter to 128)
FILL = 98 / 128     # the [-1, 1] design box maps to 98 px  (~12 % padding each side)
BEVEL = 0.045       # bevel radius in design units (~2.2 px at 128)
T = 0.12            # default stroke half-width
R = 0.06            # default corner rounding (>= BEVEL keeps the bevel clean)
rad = math.radians


# ----------------------------------------------------------------------------
# Glyph designs.  Coordinates: design box [-1, 1]^2, y up.  Negative = inside.
# ----------------------------------------------------------------------------

def ic_ember(g):
    """Round glowing ember crowned by a flame, with a stray spark."""
    ox, oy, r = 0.0, -0.34, 0.62
    orb = sd_circle(g, ox, oy, r)
    p = Path(0.10, 1.0)
    p.C(0.20, 0.78, 0.42, 0.62, 0.42, 0.40)
    p.C(0.52, 0.50, 0.62, 0.56, 0.66, 0.66)
    p.C(0.74, 0.40, 0.68, 0.08, 0.56, -0.04)
    p.L(ox, oy)
    p.L(-0.56, -0.04)
    p.C(-0.64, 0.30, -0.32, 0.50, -0.16, 0.66)
    p.C(-0.04, 0.76, 0.06, 0.86, 0.10, 1.0)
    flame = sd_polygon(g, p.pts())
    body = smooth_union(orb, flame, 0.08)
    glow = sd_arc(g, ox, oy, 0.38, 0.075, rad(198), rad(262))
    spark = sd_circle(g, -0.62, 0.62, 0.1)
    return U(S(body, glow), spark)


def ic_lance(g):
    """Sharp spear head pointing right on a short shaft."""
    blade = sd_rpoly(g, [(1.0, 0.0), (0.24, 0.46), (-0.12, 0.17), (-0.12, -0.17), (0.24, -0.46)], 0.05)
    collar = sd_box(g, -0.28, 0.0, 0.09, 0.27, 0.06)
    shaft = sd_box(g, -0.62, 0.0, 0.40, 0.13, 0.06)
    butt = sd_box(g, -0.93, 0.0, 0.08, 0.2, 0.06)
    groove = sd_bar(g, 0.0, 0.0, 0.6, 0.0, 0.032)
    return U(S(blade, groove), collar, shaft, butt)


def ic_arc(g):
    """Chunky lightning bolt."""
    pts = [(0.10, 1.0), (0.66, 1.0), (0.28, 0.22), (0.72, 0.22), (-0.32, -1.0), (-0.04, -0.12), (-0.50, -0.12)]
    return sd_rpoly(g, pts, 0.06)


def ic_comet(g):
    """Orb with a streaming tail toward the lower left."""
    cx, cy, r = 0.42, 0.42, 0.5
    ux, uy = -math.sqrt(0.5), -math.sqrt(0.5)      # tail direction
    px, py = math.sqrt(0.5), -math.sqrt(0.5)       # perpendicular
    body = U(sd_circle(g, cx, cy, r), sd_taper(g, cx, cy, -0.94, -0.94, r * 0.8, 0.05))
    streaks = []
    for side in (-1, 1):
        o = 0.56 * side
        a = (cx + px * o + ux * 0.18, cy + py * o + uy * 0.18)
        b = (cx + px * o * 0.9 + ux * 1.18, cy + py * o * 0.9 + uy * 1.18)
        streaks.append(sd_taper(g, a[0], a[1], b[0], b[1], 0.1, 0.04))
    return U(body, S(U(*streaks), body, gap=0.08))


def iso_cube(g, cx, cy, s, groove=0.035):
    hexa = [(cx + s * math.cos(rad(a)), cy + s * math.sin(rad(a))) for a in (30, 90, 150, 210, 270, 330)]
    body = sd_rpoly(g, hexa, 0.06)
    ys = [sd_bar(g, cx, cy, cx + s * math.cos(rad(a)), cy + s * math.sin(rad(a)), groove) for a in (30, 150, 270)]
    return body, S(body, *ys)


def ic_brine(g):
    """Cluster of three salt cubes."""
    s = 0.54
    bl_body, bl = iso_cube(g, -0.50, -0.43, s)
    br_body, br = iso_cube(g, 0.50, -0.43, s)
    tp_body, tp = iso_cube(g, 0.0, 0.43, s)
    tp = S(tp, bl_body, br_body, gap=0.07)
    return U(bl, br, tp)


def ic_nova(g):
    """Eight-point starburst explosion with a hot inner burst."""
    pts = []
    for i in range(16):
        a = math.pi / 2 + i * math.pi / 8
        if i % 2 == 0:
            r = 1.0 if (i // 2) % 2 == 0 else 0.74
        else:
            r = 0.42
        pts.append((r * math.cos(a), r * math.sin(a)))
    outer = sd_rpoly(g, pts, 0.05)
    inner = sd_rpoly(g, star_points(0, 0, 8, 0.36, 0.2, rot=math.pi / 2 + math.pi / 8), 0.04)
    return U(S(outer, inner, gap=0.075), inner)


def ic_shard(g):
    """Three diamond splinters fanning out."""
    def splinter(bx, by, ang, L, w):
        loc = [(0, 0), (w, 0.40 * L), (0, L), (-w, 0.40 * L)]
        c, s = math.cos(ang), math.sin(ang)
        return [(bx + c * x - s * y, by + s * x + c * y) for x, y in loc]
    mid = sd_rpoly(g, splinter(0.0, -0.98, 0.0, 1.96, 0.25), 0.05)
    left = sd_rpoly(g, splinter(-0.16, -0.92, rad(34), 1.52, 0.22), 0.05)
    right = sd_rpoly(g, splinter(0.16, -0.92, rad(-34), 1.52, 0.22), 0.05)
    return U(mid, S(left, mid, gap=0.07), S(right, mid, gap=0.07))


def ic_dowser(g):
    """Pendulum crystal hanging from a ring on a short chain, mid-swing."""
    v = View(g, ang=rad(10), dx=-0.12, dy=0.84)      # local frame hangs down from the pivot
    ring = sd_ring(v, 0, 0, 0.15, 0.075)
    link = np.abs(sd_segment(v, 0, -0.32, 0, -0.42, 0.1)) - 0.06
    gem_pts = [(0, -0.56), (0.56, -0.84), (0.42, -1.22), (0, -1.80), (-0.42, -1.22), (-0.56, -0.84)]
    gem = sd_rpoly(v, gem_pts, 0.06)
    facet = U(sd_bar(v, 0, -0.74, 0, -1.6, 0.036), sd_bar(v, -0.5, -1.0, 0.5, -1.0, 0.036))
    return U(ring, link, S(gem, facet))


def ic_seeker(g):
    """Small sun with eight short rays."""
    rays = [sd_segment(g, 0.64 * math.cos(a), 0.64 * math.sin(a), 0.9 * math.cos(a), 0.9 * math.sin(a), 0.1)
            for a in np.arange(8) * math.pi / 4]
    return U(sd_circle(g, 0, 0, 0.42), *rays)


def ic_relic(g):
    """Ornate old key, bow at upper-left, bit at lower-right."""
    v = View(g, ang=rad(-45), dx=0.0, dy=0.0)
    bc = -0.78
    lobes = [sd_circle(v, bc + 0.2 * math.cos(a), 0.2 * math.sin(a), 0.22) for a in np.arange(4) * math.pi / 2]
    bow = S(U(*lobes, sd_circle(v, bc, 0, 0.3)), sd_circle(v, bc, 0, 0.13))
    collar = sd_box(v, -0.34, 0, 0.065, 0.17, 0.06)
    shaft = sd_box(v, 0.32, 0, 0.88, 0.1, 0.06)
    bit = U(sd_box(v, 0.98, -0.24, 0.2, 0.18, 0.06))
    notch = sd_box(v, 0.98, -0.34, 0.06, 0.12, 0.0)
    return U(bow, collar, shaft, S(bit, notch))


def ic_dawnstone(g):
    """Faceted gem with short rays above it."""
    gy = -0.16
    gem_pts = [(-0.42, gy + 0.36), (0.42, gy + 0.36), (0.74, gy + 0.02), (0, gy - 0.84), (-0.74, gy + 0.02)]
    gem = sd_rpoly(g, gem_pts, 0.05)
    w = 0.03
    facets = U(sd_bar(g, -0.74, gy + 0.02, 0.74, gy + 0.02, w),
               sd_bar(g, -0.2, gy + 0.02, 0, gy - 0.84, w), sd_bar(g, 0.2, gy + 0.02, 0, gy - 0.84, w),
               sd_bar(g, -0.42, gy + 0.36, -0.2, gy + 0.02, w), sd_bar(g, 0.42, gy + 0.36, 0.2, gy + 0.02, w))
    rays = []
    for a, r0, r1 in ((90, 0.64, 0.96), (48, 0.7, 0.98), (132, 0.7, 0.98), (14, 0.86, 1.0), (166, 0.86, 1.0)):
        a = rad(a)
        rays.append(sd_segment(g, r0 * math.cos(a), gy + r0 * math.sin(a), r1 * math.cos(a), gy + r1 * math.sin(a), 0.075))
    return U(S(gem, facets), *rays)


def ic_aurora(g):
    """Tall pointed crystal (upgrade-point currency) with a small companion."""
    main = sd_rpoly(g, [(-0.14, 1.0), (0.18, 0.56), (0.18, -0.98), (-0.46, -0.98), (-0.46, 0.56)], 0.05)
    facet = sd_bar(g, -0.14, 0.86, -0.20, -0.86, 0.03)
    v = View(g, ang=rad(-22), dx=0.58, dy=-0.98)
    comp_pts = [(0.0, 1.08), (0.2, 0.8), (0.2, 0.06), (-0.2, 0.06), (-0.2, 0.8)]
    comp = sd_rpoly(v, comp_pts, 0.05)
    comp = I(comp, sd_halfplane(g, 0, -0.98, 0, -1))   # flat on the ground line
    return U(S(main, facet), S(comp, main, gap=0.07))


def ic_crystal(g):
    """Small cut gem (octahedron) with facet lines."""
    gem = sd_rpoly(g, [(0, 1.0), (0.74, 0.16), (0, -1.0), (-0.74, 0.16)], 0.06)
    w = 0.032
    facets = U(sd_bar(g, -0.74, 0.16, 0.74, 0.16, w), sd_bar(g, 0, 1.0, -0.26, 0.16, w),
               sd_bar(g, 0, 1.0, 0.26, 0.16, w), sd_bar(g, -0.26, 0.16, 0, -1.0, w), sd_bar(g, 0.26, 0.16, 0, -1.0, w))
    return S(gem, facets)


def ic_drop(g):
    """Water droplet with a curved highlight."""
    cy, r = -0.32, 0.66
    p = Path(0.0, 1.0)
    p.C(0.12, 0.72, r, 0.24, r, cy)
    p.A(0, cy, r, 0, -180)
    p.C(-r, 0.24, -0.12, 0.72, 0.0, 1.0)
    drop = sd_polygon(g, p.pts())
    hl = sd_arc(g, 0, cy, 0.42, 0.075, rad(196), rad(252))
    return S(drop, hl)


def ic_recall(g):
    """Circular arrow (return / recall)."""
    Rr, t = 0.66, 0.13
    a0, a1 = 100, 400
    arc = sd_arc(g, 0, 0, Rr, t, rad(a0), rad(a1 - 10), caps="flat")
    cap = sd_arc(g, 0, 0, Rr, t, rad(a0), rad(a0 + 20), caps="round")
    e = rad(a1 - 14)
    ex, ey = Rr * math.cos(e), Rr * math.sin(e)
    ta = e + math.pi / 2                                # CCW tangent
    head = sd_arrowhead(g, ex + 0.36 * math.cos(ta), ey + 0.36 * math.sin(ta), ta + rad(8), 0.46, 0.33, 0.05)
    return U(arc, cap, head)


def ic_heatwave(g):
    """Three wavy heat lines rising."""
    ds = []
    for x0 in (-0.6, 0.0, 0.6):
        ys = np.linspace(-0.84, 0.84, 49)
        pts = [(x0 + 0.15 * math.sin(2 * math.pi * (y + 0.84) / 0.84), y) for y in ys]
        ds.append(sd_polyline(g, pts, 0.105))
    return U(*ds)


def ic_autothrow(g):
    """Double chevron >>."""
    t = 0.15
    c1 = sd_polyline(g, [(-0.78, 0.72), (-0.08, 0.0), (-0.78, -0.72)], t)
    c2 = sd_polyline(g, [(0.08, 0.72), (0.78, 0.0), (0.08, -0.72)], t)
    return U(c1, c2)


def ic_fusion(g):
    """Two droplet flames swirling together and merging."""
    v = View(g, ang=rad(-30))
    Rb = 0.97
    big = sd_circle(v, 0, 0, Rb)
    top = sd_circle(v, 0, Rb / 2, Rb / 2)
    bot = sd_circle(v, 0, -Rb / 2, Rb / 2)
    a = S(U(I(big, -v.X), top), bot)
    b = S(U(I(big, v.X), bot), top)
    gap = 0.05
    return U(a + gap, b + gap)


def ic_lock(g):
    """Padlock with keyhole."""
    body = sd_box(g, 0, -0.34, 0.76, 0.6, 0.14)
    shackle = sd_arc(g, 0, 0.32, 0.46, 0.13, 0, math.pi, caps="flat")
    legs = U(sd_box(g, -0.46, 0.2, 0.13, 0.26), sd_box(g, 0.46, 0.2, 0.13, 0.26))
    key = U(sd_circle(g, 0, -0.24, 0.16), sd_rpoly(g, [(-0.1, -0.26), (0.1, -0.26), (0.13, -0.62), (-0.13, -0.62)], 0.06))
    return S(U(body, shackle, legs), key)


def ic_settings(g):
    """Gear."""
    body = sd_circle(g, 0, 0, 0.68)
    teeth = []
    for a in np.arange(8) * math.pi / 4 + math.pi / 8:
        v = View(g, ang=a)
        teeth.append(sd_rpoly(v, [(0.5, -0.21), (0.98, -0.15), (0.98, 0.15), (0.5, 0.21)], 0.06))
    return S(U(body, *teeth), sd_circle(g, 0, 0, 0.3))


def ic_stats(g):
    """Bar chart."""
    b = -0.9
    def bar(x, top):
        return sd_box(g, x, (b + top) / 2, 0.2, (top - b) / 2, 0.07)
    base = sd_box(g, 0, -0.95, 0.98, 0.0, 0.0)
    return U(bar(-0.6, -0.06), bar(0.0, 0.92), bar(0.6, 0.42))


def ic_trophy(g):
    """Trophy cup with handles."""
    p = Path(-0.6, 0.92)
    p.L(0.6, 0.92)
    p.C(0.6, 0.28, 0.4, -0.08, 0.12, -0.14)
    p.L(-0.12, -0.14)
    p.C(-0.4, -0.08, -0.6, 0.28, -0.6, 0.92)
    cup = sd_rpoly(g, p.pts(), 0.0)
    cup = U(cup, sd_box(g, 0, 0.9, 0.66, 0.08, 0.06))
    hr = sd_ring(g, 0.6, 0.48, 0.27, 0.085)
    hl = sd_ring(g, -0.6, 0.48, 0.27, 0.085)
    handles = U(I(hr, sd_halfplane(g, 0.58, 0, -1, 0)), I(hl, sd_halfplane(g, -0.58, 0, 1, 0)))
    stem = sd_box(g, 0, -0.36, 0.1, 0.3)
    plinth = sd_box(g, 0, -0.66, 0.3, 0.1, 0.06)
    base = sd_box(g, 0, -0.84, 0.52, 0.13, 0.07)
    star = sd_rpoly(g, star_points(0, 0.42, 5, 0.25, 0.11), 0.03)
    return U(S(cup, star, gap=0.0), handles, stem, plinth, base)


def ic_close(g):
    a = 0.7
    return U(sd_segment(g, -a, -a, a, a, 0.16), sd_segment(g, -a, a, a, -a, 0.16))


def ic_pause(g):
    return U(sd_box(g, -0.4, 0, 0.22, 0.86, 0.09), sd_box(g, 0.4, 0, 0.22, 0.86, 0.09))


def ic_play(g):
    return sd_rpoly(g, [(-0.66, 0.9), (0.92, 0.0), (-0.66, -0.9)], 0.13)


def ic_constellation(g):
    """Four stars joined by lines."""
    P = [(-0.72, -0.64), (-0.26, 0.10), (0.30, -0.26), (0.66, 0.62)]
    sizes = [0.26, 0.3, 0.26, 0.34]
    lines = U(*[sd_segment(g, *P[i], *P[i + 1], 0.072) for i in range(3)])
    clear = U(*[sd_circle(g, x, y, s + 0.06) for (x, y), s in zip(P, sizes)])
    stars = U(*[sd_rpoly(g, star_points(x, y, 4, s, s * 0.42, rot=math.pi / 2), 0.035)
                for (x, y), s in zip(P, sizes)])
    return U(S(lines, clear), stars)


def _magnifier(g):
    c = (-0.18, 0.18)
    lens = sd_ring(g, c[0], c[1], 0.58, 0.12)
    handle = sd_segment(g, 0.28, -0.28, 0.84, -0.84, 0.165)
    return c, U(lens, handle)


def ic_zoom_in(g):
    c, m = _magnifier(g)
    plus = U(sd_box(g, c[0], c[1], 0.3, 0.085, 0.06), sd_box(g, c[0], c[1], 0.085, 0.3, 0.06))
    return U(m, plus)


def ic_zoom_out(g):
    c, m = _magnifier(g)
    return U(m, sd_box(g, c[0], c[1], 0.3, 0.085, 0.06))


def ic_sound(g):
    """Speaker with two sound waves."""
    body = sd_rpoly(g, [(-0.96, 0.3), (-0.58, 0.3), (-0.12, 0.76), (-0.12, -0.76), (-0.58, -0.3), (-0.96, -0.3)], 0.07)
    w1 = sd_arc(g, -0.12, 0, 0.44, 0.095, rad(-46), rad(46))
    w2 = sd_arc(g, -0.12, 0, 0.84, 0.095, rad(-48), rad(48))
    return U(body, w1, w2)


def ic_music(g):
    """Beamed pair of notes."""
    h1 = sd_ellipse(g, -0.5, -0.66, 0.32, 0.23, rad(24))
    h2 = sd_ellipse(g, 0.56, -0.50, 0.32, 0.23, rad(24))
    s1 = sd_box(g, -0.255, 0.03, 0.07, 0.68)
    s2 = sd_box(g, 0.805, 0.2, 0.07, 0.68)
    beam = sd_polygon(g, [(-0.325, 0.56), (0.875, 0.76), (0.875, 1.0), (-0.325, 0.80)])
    return U(h1, h2, s1, s2, beam)


def ic_star(g):
    return sd_rpoly(g, star_points(0, 0.06, 5, 1.0, 0.44), 0.08)


def ic_check(g):
    return sd_polyline(g, [(-0.80, 0.04), (-0.28, -0.50), (0.84, 0.64)], 0.165)


def ic_heat(g):
    """Thermometer."""
    outer = U(sd_segment(g, 0, -0.42, 0, 0.74, 0.3), sd_circle(g, 0, -0.6, 0.42))
    shell = S(outer, outer + 0.13)
    mercury = U(sd_segment(g, 0, -0.6, 0, 0.26, 0.085), sd_circle(g, 0, -0.6, 0.2))
    ticks = U(*[sd_bar(g, 0.42, y, 0.66, y, 0.06) for y in (0.62, 0.34, 0.06)])
    return U(shell, mercury, ticks)


def ic_speed(g):
    """Motion lines trailing a fast orb."""
    orb = sd_circle(g, 0.52, 0.0, 0.42)
    lines = U(sd_segment(g, -0.62, 0.52, 0.14, 0.52, 0.1),
              sd_segment(g, -0.96, 0.0, -0.06, 0.0, 0.1),
              sd_segment(g, -0.62, -0.52, 0.14, -0.52, 0.1))
    return U(orb, S(lines, sd_circle(g, 0.52, 0.0, 0.42), gap=0.08))


def ic_damage(g):
    """Flame."""
    p = Path(0.0, -0.98)
    p.C(0.54, -0.98, 0.80, -0.62, 0.74, -0.18)
    p.C(0.70, 0.14, 0.56, 0.30, 0.60, 0.52)
    p.C(0.40, 0.40, 0.34, 0.30, 0.30, 0.18)
    p.C(0.40, 0.56, 0.22, 0.84, -0.02, 1.0)
    p.C(0.02, 0.66, -0.38, 0.52, -0.60, 0.16)
    p.C(-0.82, -0.26, -0.56, -0.98, 0.0, -0.98)
    flame = sd_polygon(g, p.pts())
    q = Path(0.02, -0.80)
    q.C(0.30, -0.80, 0.40, -0.56, 0.32, -0.36)
    q.C(0.26, -0.20, 0.12, -0.10, 0.08, 0.10)
    q.C(-0.02, -0.08, -0.32, -0.20, -0.32, -0.46)
    q.C(-0.32, -0.66, -0.18, -0.80, 0.02, -0.80)
    inner = sd_polygon(g, q.pts())
    return S(flame, inner)


def ic_pierce(g):
    """Arrow passing diagonally through an ice block."""
    v = View(g, ang=rad(35))
    block = sd_box(g, -0.08, 0.0, 0.52, 0.52, 0.09)
    shaft = sd_bar(v, -1.0, 0, 0.66, 0, 0.085)
    head = sd_arrowhead(v, 1.08, 0, 0, 0.44, 0.33, 0.05)
    fl = sd_polygon(v, [(-0.76, 0), (-0.96, 0.32), (-1.12, 0.32), (-0.94, 0), (-1.12, -0.32), (-0.96, -0.32)])
    arrow = U(shaft, head, fl)
    return U(S(block, arrow, gap=0.08), arrow)


def ic_radius(g):
    """Ring with a centre dot and outward arrows."""
    rg = sd_ring(g, 0, 0, 0.86, 0.085)
    dot = sd_circle(g, 0, 0, 0.15)
    arrows = []
    for a in np.arange(4) * math.pi / 2 + math.pi / 4:
        ca, sa = math.cos(a), math.sin(a)
        arrows.append(sd_segment(g, 0.28 * ca, 0.28 * sa, 0.54 * ca, 0.54 * sa, 0.075))
        arrows.append(sd_arrowhead(g, 0.68 * ca, 0.68 * sa, a, 0.26, 0.19, 0.04))
    return U(rg, dot, *arrows)


def ic_chain(g):
    """Two interlocked chain links."""
    ang = rad(-45)
    def link(cx, cy):
        v = View(g, ang=ang, dx=cx, dy=cy)
        d = sd_segment(v, -0.3, 0, 0.3, 0, 0.3)
        return np.abs(d) - 0.105
    A = link(-0.34, 0.34)
    B = link(0.34, -0.34)
    side = (g.X + g.Y)               # >0 on the upper-right side of the chain axis
    gap = 0.075
    A2 = np.where(side < 0, S(A, B, gap=gap), A)
    B2 = np.where(side > 0, S(B, A, gap=gap), B)
    return U(A2, B2)


def ic_split(g):
    """One arrow splitting into three."""
    o = (0.0, -0.18)
    parts = [sd_segment(g, 0, -1.0, o[0], o[1], 0.11)]
    for tip in ((-0.74, 0.72), (0.0, 0.98), (0.74, 0.72)):
        a = math.atan2(tip[1] - o[1], tip[0] - o[0])
        L = math.hypot(tip[0] - o[0], tip[1] - o[1])
        e = (o[0] + (L - 0.3) * math.cos(a), o[1] + (L - 0.3) * math.sin(a))
        parts.append(sd_segment(g, o[0], o[1], e[0], e[1], 0.11))
        parts.append(sd_arrowhead(g, tip[0], tip[1], a, 0.4, 0.27, 0.05))
    return U(*parts)


def ic_time(g):
    """Hourglass."""
    top = sd_box(g, 0, 0.88, 0.68, 0.11, 0.06)
    bot = sd_box(g, 0, -0.88, 0.68, 0.11, 0.06)
    glass_pts = [(-0.54, 0.84), (0.54, 0.84), (0.14, 0.0), (0.54, -0.84), (-0.54, -0.84), (-0.14, 0.0)]
    glass = sd_rpoly(g, glass_pts, 0.08)
    frame = S(glass, glass + 0.11)
    sand_top = sd_rpoly(g, [(-0.28, 0.40), (0.28, 0.40), (0.0, 0.10)], 0.04)
    sand_bot = sd_rpoly(g, [(-0.40, -0.66), (0.40, -0.66), (0.0, -0.26)], 0.05)
    return U(top, bot, frame, sand_top, sand_bot)


def ic_width(g):
    """Left-right arrows between two bars."""
    bars = U(sd_box(g, -0.9, 0, 0.09, 0.72, 0.06), sd_box(g, 0.9, 0, 0.09, 0.72, 0.06))
    shaft = sd_bar(g, -0.5, 0, 0.5, 0, 0.095)
    heads = U(sd_arrowhead(g, -0.7, 0, math.pi, 0.36, 0.32, 0.05), sd_arrowhead(g, 0.7, 0, 0, 0.36, 0.32, 0.05))
    return U(bars, shaft, heads)


def ic_spread(g):
    """Dots radiating out from a centre."""
    ds = [sd_circle(g, 0, 0, 0.19)]
    for i in range(8):
        a = i * math.pi / 4
        ds.append(sd_circle(g, 0.52 * math.cos(a), 0.52 * math.sin(a), 0.115))
        b = a + math.pi / 8
        ds.append(sd_circle(g, 0.86 * math.cos(b), 0.86 * math.sin(b), 0.1))
    return U(*ds)


def ic_life(g):
    """Heart."""
    s = 1.5
    x = np.abs(g.X) / s
    y = g.Y / s + 0.53
    d1 = np.hypot(x - 0.25, y - 0.75) - math.sqrt(2) / 4
    m = np.maximum(x + y, 0) * 0.5
    d2 = np.sqrt(np.minimum(x ** 2 + (y - 1) ** 2, (x - m) ** 2 + (y - m) ** 2)) * np.sign(x - y)
    return np.where(x + y > 1, d1, d2) * s


def ic_rate(g):
    """Clock with a circular arrow."""
    Rr, t = 0.7, 0.11
    arc = sd_arc(g, 0, 0, Rr, t, rad(110), rad(390), caps="flat")
    cap = sd_arc(g, 0, 0, Rr, t, rad(110), rad(130), caps="round")
    e = rad(386)
    ex, ey = Rr * math.cos(e), Rr * math.sin(e)
    ta = e + math.pi / 2
    head = sd_arrowhead(g, ex + 0.3 * math.cos(ta), ey + 0.3 * math.sin(ta), ta + rad(8), 0.4, 0.29, 0.05)
    hands = U(sd_segment(g, 0, 0, 0, 0.36, 0.085), sd_segment(g, 0, 0, 0.27, -0.16, 0.085))
    return U(arc, cap, head, hands)


def ic_magnet(g):
    """Horseshoe magnet with separated poles."""
    Rm, t, cy = 0.56, 0.24, 0.14
    arc = sd_arc(g, 0, cy, Rm, t, 0, math.pi, caps="flat")
    legs = U(sd_box(g, -Rm, (cy + 0.1 - 0.5) / 2, t, (cy + 0.1 + 0.5) / 2, 0.0),
             sd_box(g, Rm, (cy + 0.1 - 0.5) / 2, t, (cy + 0.1 + 0.5) / 2, 0.0))
    upper = I(U(arc, legs), sd_halfplane(g, 0, -0.46, 0, -1))
    tips = U(sd_box(g, -Rm, -0.72, t, 0.18, 0.06), sd_box(g, Rm, -0.72, t, 0.18, 0.06))
    return U(upper, tips)


def ic_sun(g):
    """Sun disc with long pointed rays."""
    rays = []
    for i in range(12):
        a = i * math.pi / 6
        ca, sa = math.cos(a), math.sin(a)
        rays.append(sd_taper(g, 0.6 * ca, 0.6 * sa, 0.96 * ca, 0.96 * sa, 0.1, 0.045))
    return U(sd_circle(g, 0, 0, 0.44), *rays)


def ic_eye(g):
    h = 0.62
    c = (1 - h * h) / (2 * h)
    Rr = c + h
    almond = I(sd_circle(g, 0, -c, Rr), sd_circle(g, 0, c, Rr))
    return U(S(almond, sd_circle(g, 0, 0, 0.5)), sd_circle(g, 0, 0, 0.33))


ICONS = [
    ("ember", ic_ember), ("lance", ic_lance), ("arc", ic_arc), ("comet", ic_comet), ("brine", ic_brine),
    ("nova", ic_nova), ("shard", ic_shard),
    ("dowser", ic_dowser), ("seeker", ic_seeker), ("relic", ic_relic), ("dawnstone", ic_dawnstone),
    ("aurora", ic_aurora), ("crystal", ic_crystal), ("drop", ic_drop),
    ("recall", ic_recall), ("heatwave", ic_heatwave), ("autothrow", ic_autothrow), ("fusion", ic_fusion),
    ("lock", ic_lock), ("settings", ic_settings), ("stats", ic_stats), ("trophy", ic_trophy),
    ("close", ic_close), ("pause", ic_pause), ("play", ic_play), ("constellation", ic_constellation),
    ("zoom_in", ic_zoom_in), ("zoom_out", ic_zoom_out), ("sound", ic_sound), ("music", ic_music),
    ("star", ic_star), ("check", ic_check), ("heat", ic_heat), ("speed", ic_speed), ("damage", ic_damage),
    ("pierce", ic_pierce), ("radius", ic_radius), ("chain", ic_chain), ("split", ic_split), ("time", ic_time),
    ("width", ic_width), ("spread", ic_spread), ("life", ic_life), ("rate", ic_rate), ("magnet", ic_magnet),
    ("sun", ic_sun), ("eye", ic_eye),
]

# Optional per-icon size tweaks (1.0 = the [-1, 1] design box fills 98 px).
ZOOM = {}


# ----------------------------------------------------------------------------
# Rendering
# ----------------------------------------------------------------------------

def icon_material():
    """White emission shaded by the surface normal: soft light from the top,
    darker bottom bevel, and a faint top-to-bottom gradient on the face."""
    m, nt, out = new_material("IconWhite")
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    dot = nt.nodes.new("ShaderNodeVectorMath")
    dot.operation = "DOT_PRODUCT"
    nt.links.new(geo.outputs["Normal"], dot.inputs[0])
    L = np.array([-0.2, 0.55, 0.81])
    dot.inputs[1].default_value = (L / np.linalg.norm(L)).tolist()
    shade = nt.nodes.new("ShaderNodeMath")
    shade.operation = "MULTIPLY_ADD"
    shade.use_clamp = True
    nt.links.new(dot.outputs["Value"], shade.inputs[0])
    shade.inputs[1].default_value = 0.44
    shade.inputs[2].default_value = 0.6
    tc = nt.nodes.new("ShaderNodeTexCoord")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(tc.outputs["Generated"], sep.inputs[0])
    grad = nt.nodes.new("ShaderNodeMath")
    grad.operation = "MULTIPLY_ADD"
    nt.links.new(sep.outputs["Y"], grad.inputs[0])
    grad.inputs[1].default_value = 0.07
    grad.inputs[2].default_value = 0.93
    mul = nt.nodes.new("ShaderNodeMath")
    mul.operation = "MULTIPLY"
    mul.use_clamp = True
    nt.links.new(shade.outputs[0], mul.inputs[0])
    nt.links.new(grad.outputs[0], mul.inputs[1])
    em = nt.nodes.new("ShaderNodeEmission")
    nt.links.new(mul.outputs[0], em.inputs["Color"])
    nt.links.new(em.outputs[0], out.inputs["Surface"])
    return m


def render_icon(name, fn, g, cam, mat):
    F = fn(g)
    sil = sdf_to_loops(F, g)                 # true silhouette (for framing)
    cap = sdf_to_loops(F + BEVEL, g)         # eroded outline: the flat front face
    ob = curve_from_loops("icon_" + name, cap, extrude=0.05, bevel=BEVEL, bevel_res=5, offset=0.0, material=mat)
    x0, y0, x1, y1 = loops_bbox(sil)
    w, h = x1 - x0, y1 - y0
    osc = 2.0 / FILL / ZOOM.get(name, 1.0)
    span = max(w, h) / osc * SIZE
    if span > FILL * SIZE + 1.0:             # never break the padding
        print("  [%s] %.1f px > safe area, shrinking" % (name, span))
        osc *= span / (FILL * SIZE)
    wpp = osc / SIZE                          # world units per final pixel
    mx = round((SIZE - w / wpp) / 2)
    my = round((SIZE - h / wpp) / 2)
    cam.data.ortho_scale = osc
    cam.location.x = x0 - mx * wpp + (SIZE / 2) * wpp
    cam.location.y = y0 - my * wpp + (SIZE / 2) * wpp
    arr = render_to_array(tmp_path("icons", name + ".exr"))
    bpy.data.objects.remove(ob)
    small = downsample(arr, SS)
    small[..., :3] = np.minimum(small[..., :3], small[..., 3:4])   # keep premultiplied colour <= alpha
    return small


def label_strip(names, cell_w, cell_h, cols, font_px=11, scale=4):
    """Render the icon names with Blender's text objects (white on transparent)."""
    import bpy as _bpy
    s = _bpy.context.scene
    rows = (len(names) + cols - 1) // cols
    W, H = cols * cell_w, rows * cell_h
    mat, nt, out = new_material("LabelWhite")
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Color"].default_value = (0.62, 0.68, 0.78, 1)
    nt.links.new(em.outputs[0], out.inputs["Surface"])
    objs = []
    for i, n in enumerate(names):
        cu = _bpy.data.curves.new("lbl", "FONT")
        cu.body = n
        cu.size = font_px
        cu.align_x = "CENTER"
        cu.materials.append(mat)
        ob = _bpy.data.objects.new("lbl", cu)
        s.collection.objects.link(ob)
        c, r = i % cols, i // cols
        ob.location = (c * cell_w + cell_w / 2, -(r * cell_h + cell_h - 9), 0)
        objs.append(ob)
    setup_render(W * scale, H * scale, samples=8)
    cam = s.camera
    cam.data.ortho_scale = W
    cam.location = (W / 2, -H / 2, 10)
    arr = render_to_array(tmp_path("icons", "labels.exr"))
    for ob in objs:
        _bpy.data.objects.remove(ob)
    return downsample(arr, scale)


def build_preview(icons):
    """Contact sheet: 4 rows x N columns of 64 px icons on #0b1222, names below,
    plus a strip of 32 px tinted icons to check legibility and tinting."""
    names = [n for n, _ in ICONS if n in icons]
    cols = (len(names) + 3) // 4
    cell_w, cell_h, pad = 96, 92, 16
    bg = np.array(list(hex_rgb("#0b1222")) + [1.0], dtype=np.float32)
    strip_h = 2 * 44 + 16
    W = cols * cell_w + 2 * pad
    H = 4 * cell_h + 2 * pad + strip_h
    sheet = np.empty((H, W, 4), np.float32)
    sheet[:] = bg
    labels = label_strip(names, cell_w, cell_h, cols)
    for i, n in enumerate(names):
        c, r = i % cols, i // cols
        x = pad + c * cell_w + (cell_w - 64) // 2
        y = pad + r * cell_h + 6
        ic = resize_area(icons[n], 64, 64)
        sheet[y:y + 64, x:x + 64] = over(ic, sheet[y:y + 64, x:x + 64])
    lh, lw = labels.shape[:2]
    sheet[pad:pad + lh, pad:pad + lw] = over(labels, sheet[pad:pad + lh, pad:pad + lw])
    tints = [hex_rgb("#ffb347"), hex_rgb("#8fe3ff"), (1.0, 1.0, 1.0), hex_rgb("#ff7a3d"), hex_rgb("#c9a7ff")]
    per_row = (len(names) + 1) // 2
    step = (W - 2 * pad) / per_row
    for i, n in enumerate(names):
        r, c = i // per_row, i % per_row
        x = int(pad + c * step + (step - 32) / 2)
        y = H - strip_h + 8 + r * 44
        ic = resize_area(icons[n], 32, 32)
        tint = np.array(list(tints[i % len(tints)]) + [1.0], dtype=np.float32)
        sheet[y:y + 32, x:x + 32] = over(ic * tint, sheet[y:y + 32, x:x + 32])
    return sheet


def main():
    wanted = script_args()
    reset_scene()
    setup_render(SIZE * SS, SIZE * SS, samples=16)
    mat = icon_material()
    cam = add_camera(ortho_scale=2.0 / FILL, location=(0, 0, 5))
    g = Grid(n=640, extent=1.25)
    icons = {}
    out_dir = repo_path(ICON_DIR, "x")
    out_dir = os.path.dirname(out_dir)
    for name, fn in ICONS:
        if wanted and name not in wanted:
            path = os.path.join(out_dir, name + ".png")
            if os.path.exists(path):
                icons[name] = load_png_premul(path)
            continue
        t0 = time.time()
        icons[name] = render_icon(name, fn, g, cam, mat)
        save_image(icons[name], os.path.join(out_dir, name + ".png"))
        print("icon %-14s %.2fs" % (name, time.time() - t0))
    if len(icons) == len(ICONS) or not wanted:
        sheet = build_preview(icons)
        save_image(sheet, repo_path(PREVIEW), rgb_only=True)
    else:
        sheet = build_preview(icons)
        save_image(sheet, tmp_path("icons_preview_partial.png"), rgb_only=True)


if __name__ == "__main__":
    main()
