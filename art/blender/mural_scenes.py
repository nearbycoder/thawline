"""Thawline mural - procedural vignettes modelled in Blender and rendered as
Freestyle line art (vector strokes are captured, see mural_geo.render_lines).

Usage (normally called through build_mural.py):
    blender -b --factory-startup -P art/blender/mural_scenes.py -- --work DIR [--only a,b] [--png]
Writes DIR/strokes/<scene>.json (+ DIR/renders/<scene>.png with --png).
"""

import math
import os
import sys
import time

import bpy

sys.dont_write_bytecode = True     # keep art/blender free of __pycache__
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import mural_geo as G  # noqa: E402
from mural_geo import (box, cyl, cone, sphere, lathe, prism, tube, loft, sheet,  # noqa: E402,F401
                       mesh_from, union, wire, wire_arc, catenary, bezier, arch_poly,
                       star_poly, rng, group)
from mathutils import Vector  # noqa: E402

SCENES = {}


def scene(name, az=0.0, el=10.0, ppu=40.0, crease=125.0, margin=10, frame=None):
    def deco(fn):
        SCENES[name] = dict(fn=fn, az=az, el=el, ppu=ppu, crease=crease,
                            margin=margin, frame=frame)
        return fn
    return deco


# =========================================================================== parts
def pine(h=3.0, r=1.0, tiers=3, loc=(0, 0, 0), seed=0, snow=False):
    """Stylised fir: stacked cones on a short trunk."""
    R = rng(seed)
    with group(loc=loc, rot=(0, 0, R.uniform(0, 360))):
        cyl(r=0.09 * r / 0.5 if r < 0.5 else 0.12 * r, h=h * 0.22, segs=10)
        z = h * 0.15
        th = (h - z) / (tiers * 0.72 + 0.28)
        for i in range(tiers):
            k = 1 - i / (tiers + 0.6)
            cone(r=r * k, h=th, loc=(0, 0, z), segs=24)
            z += th * 0.62


def pennant(top, length=0.7, height=0.32, direction=1.0, wave=0.07):
    """Small waving triangular flag starting at a pole point."""
    tx, ty, tz = top

    def fn(u, v):
        hh = height * (1 - u) + 0.03 * u
        return (tx + direction * u * length,
                ty + wave * math.sin(u * math.pi * 1.6),
                tz - height / 2 + (v - 0.5) * hh)
    sheet(fn, nu=8, nv=1, name="flag")


def flag_pole(base, height, flag_len=0.7, flag_h=0.32, direction=1.0):
    bx, by, bz = base
    wire([(bx, by, bz), (bx, by, bz + height)])
    pennant((bx, by, bz + height - flag_h / 2), flag_len, flag_h, direction)


def arch_window(w, h, loc, rot_z=0.0, depth=0.05):
    prism(arch_poly(w, h), depth=depth, loc=loc, rot=(0, 0, rot_z), name="win")


def merlons(x0, x1, y, z, along="x", size=0.44, gap=0.42, thick=0.5, height=0.4):
    n = max(1, int((x1 - x0 + gap) // (size + gap)))
    span = n * size + (n - 1) * gap
    start = (x0 + x1) / 2 - span / 2 + size / 2
    for i in range(n):
        c = start + i * (size + gap)
        if along == "x":
            box((size, thick, height), loc=(c, y, z))
        else:
            box((thick, size, height), loc=(y, c, z))


def gable_roof(w, d, h, loc=(0, 0, 0), rot_z=0.0, overhang=0.15, thick=0.12):
    """Pitched roof with ridge along local Y; w = span along X."""
    hw = w / 2 + overhang
    poly = [(-hw, 0), (-hw, thick), (0, h + thick), (hw, thick), (hw, 0), (0, h)]
    prism(poly, depth=d + 2 * overhang, loc=loc, rot=(0, 0, rot_z), name="roof")


def slab(poly, z0=-0.2, z1=0.0, name="slab", loc=(0, 0, 0), rot=(0, 0, 0)):
    """Horizontal slab from an XY polygon."""
    n = len(poly)
    verts = [(x, y, z0) for x, y in poly] + [(x, y, z1) for x, y in poly]
    faces = [list(range(n))[::-1], list(range(n, 2 * n))]
    faces += [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)]
    return mesh_from(verts, faces, name=name, loc=loc, rot=rot)


def blob_poly(rx, ry, n=40, jag=0.06, seed=0, spikes=0.0):
    """Irregular closed outline (for ice sheets, snow patches...)."""
    R = rng(seed)
    out = []
    ph = [R.uniform(0, 6.28) for _ in range(3)]
    for i in range(n):
        a = 2 * math.pi * i / n
        k = 1 + jag * (math.sin(3 * a + ph[0]) + 0.6 * math.sin(5 * a + ph[1]) + 0.4 * math.sin(9 * a + ph[2]))
        if spikes and i % 2:
            k *= 1 - spikes * R.uniform(0.3, 1.0)
        out.append((rx * k * math.cos(a), ry * k * math.sin(a)))
    return out


def zigzag(a, b, n=6, amp=0.15, seed=0, z=0.02):
    """Crack-like zigzag polyline between two XY points (as a wire)."""
    R = rng(seed)
    ax, ay = a
    bx, by = b
    dx, dy = bx - ax, by - ay
    L = math.hypot(dx, dy) or 1.0
    nx, ny = -dy / L, dx / L
    pts = []
    for i in range(n + 1):
        t = i / n
        o = 0 if i in (0, n) else R.uniform(-amp, amp)
        pts.append((ax + dx * t + nx * o, ay + dy * t + ny * o, z))
    wire(pts)
    return pts


def bird(loc, span=0.5, flap=0.18):
    """Little 'v' seagull."""
    x, y, z = loc
    wire([(x - span, y, z + flap), (x - span * 0.45, y, z + flap * 0.35), (x, y, z)])
    wire([(x, y, z), (x + span * 0.45, y, z + flap * 0.35), (x + span, y, z + flap)])


def icicle_row(p0, p1, n=6, length=(0.15, 0.35), seed=0):
    """Hanging icicle triangles along a horizontal edge (local coords)."""
    R = rng(seed)
    a, b = Vector(p0), Vector(p1)
    verts, faces = [], []
    for i in range(n):
        u0, u1 = i / n, (i + 1) / n
        q0, q1 = a.lerp(b, u0 + 0.08 / n), a.lerp(b, u1 - 0.08 / n)
        m = (q0 + q1) / 2
        m.z -= R.uniform(*length)
        k = len(verts)
        verts += [tuple(q0), tuple(q1), tuple(m)]
        faces.append((k, k + 1, k + 2))
    mesh_from(verts, faces, name="icicles")


def window(w, h, loc, rot_z=0.0, cross=True, depth=0.05):
    """Rectangular window slab with a mullion cross (wires).  loc = bottom centre, on a -Y facing wall."""
    prism([(-w / 2, 0), (w / 2, 0), (w / 2, h), (-w / 2, h)], depth=depth, loc=loc, rot=(0, 0, rot_z), name="win")
    if cross:
        with group(loc=loc, rot=(0, 0, rot_z)):
            wire([(0, -depth / 2 - 0.012, 0.02), (0, -depth / 2 - 0.012, h - 0.02)])
            wire([(-w / 2 + 0.02, -depth / 2 - 0.012, h / 2), (w / 2 - 0.02, -depth / 2 - 0.012, h / 2)])


def smoke(base, height=2.2, drift=0.9, seed=0, curls=1.6):
    """Curling wisp of chimney smoke (two strands)."""
    R = rng(seed)
    bx, by, bz = base
    for k, off in enumerate((0.0, 0.16)):
        pts = []
        n = 40
        ph = R.uniform(0, 1)
        for i in range(n + 1):
            t = i / n
            amp = 0.08 + 0.32 * t
            x = bx + drift * t * t + amp * math.sin(2 * math.pi * (curls * t + ph * 0.2)) + off * t
            pts.append((x, by, bz + height * t * (1 - 0.18 * k)))
        wire(pts[: int(n * (1 - 0.3 * k))])


def house(w=2.0, d=1.6, h=1.3, roof=0.9, gable_front=True, door=True, chimney=True,
          windows=2, seed=0, smoke_puffs=False, ice=True):
    """Cottage centred at the origin, front facing -Y."""
    box((w, d, h))
    if gable_front:
        gable_roof(w, d, roof, loc=(0, 0, h), rot_z=0, overhang=0.14, thick=0.14)
        eave_y = -d / 2 - 0.14
        if ice:
            for sx in (-1, 1):
                pass
    else:
        gable_roof(d, w, roof, loc=(0, 0, h), rot_z=90, overhang=0.14, thick=0.14)
        if ice:
            icicle_row((-w / 2 - 0.1, -d / 2 - 0.16, h - 0.02), (w / 2 + 0.1, -d / 2 - 0.16, h - 0.02),
                       n=max(4, int(w * 3.2)), seed=seed)
    fy = -d / 2 - 0.02
    if door:
        dx = -w * 0.22 if windows else 0.0
        prism([(-0.22, 0), (0.22, 0), (0.22, 0.72), (0.0, 0.84), (-0.22, 0.72)], depth=0.05, loc=(dx, fy, 0.0))
        wx = [w * 0.22] if windows == 1 else ([w * 0.24] if windows else [])
    else:
        wx = [-w * 0.22, w * 0.22] if windows >= 2 else [0.0]
    if door and windows >= 2:
        wx = [w * 0.2]
    for x in wx:
        window(0.42, 0.42, (x, fy, h * 0.42))
    if gable_front:
        window(0.3, 0.3, (0, fy, h + roof * 0.28), cross=False)
    if chimney:
        cx = w * 0.25 if gable_front else w * 0.3
        box((0.3, 0.3, roof * 0.9 + 0.3), loc=(cx, d * 0.12, h + roof * 0.35))
        if smoke_puffs:
            smoke((cx, d * 0.12, h + roof * 1.25 + 0.35), seed=seed)


# =========================================================================== castle
@scene("castle", az=-30, el=15, ppu=44)
def build_castle():
    R = rng(11)
    # snowy mound the castle sits on
    prof = [(9.0, -1.6), (8.4, -1.0), (7.6, -0.45), (6.8, -0.08), (6.2, 0.0), (0.0, 0.0)]
    lathe(prof, segs=96, scale=(1.0, 0.72, 1.0), marks=(3,), name="mound")

    with group(loc=(0, 0, 0.03)):
        # curtain wall
        W, D, HW, T = 4.3, 2.6, 2.0, 0.5
        box((2 * W, T, HW), loc=(0, -D, 0))
        box((2 * W, T, HW), loc=(0, D, 0))
        box((T, 2 * D, HW), loc=(-W, 0, 0))
        box((T, 2 * D, HW), loc=(W, 0, 0))
        merlons(-W + 1.0, -1.7, -D, HW)
        merlons(1.7, W - 1.0, -D, HW)
        merlons(-D + 1.0, D - 1.0, -W, HW, along="y")
        merlons(-D + 1.0, D - 1.0, W, HW, along="y")
        merlons(-W + 1.0, W - 1.0, D, HW)

        # corner towers with conical roofs and pennants
        for i, (x, y) in enumerate([(-W, -D), (W, -D), (-W, D), (W, D)]):
            h = 3.5 if y < 0 else 3.9
            cyl(r=0.92, h=h, loc=(x, y, 0), segs=40)
            cyl(r=1.05, h=0.32, loc=(x, y, h - 0.32), segs=40)
            cone(r=1.18, h=2.3, loc=(x, y, h), segs=40)
            with group(loc=(x, y, h)):
                G.icicles(1.16, 0.0, n=16, length=(0.3, 0.75), seed=i)
            flag_pole((x, y, h + 2.3), 0.85, 0.75, 0.32, direction=1.0)
            for a in (200, 250, 300):
                ang = math.radians(a)
                arch_window(0.2, 0.46, (x + 0.93 * math.cos(ang), y + 0.93 * math.sin(ang), h * 0.55),
                            rot_z=a + 90 - 180)

        # gatehouse
        for x in (-1.08, 1.08):
            cyl(r=0.64, h=3.0, loc=(x, -D - 0.05, 0), segs=36)
            cyl(r=0.74, h=0.26, loc=(x, -D - 0.05, 2.74), segs=36)
            cone(r=0.82, h=1.45, loc=(x, -D - 0.05, 3.0), segs=36)
        box((1.6, 0.9, 2.55), loc=(0, -D - 0.1, 0))
        merlons(-0.6, 0.6, -D - 0.1, 2.55, size=0.3, gap=0.28, thick=0.9, height=0.28)
        gx, gy = 0.0, -D - 0.58
        prism(arch_poly(1.0, 1.6), depth=0.06, loc=(gx, gy, 0), name="gate")
        # portcullis bars as wires
        r = 0.42
        for x in (-0.3, -0.1, 0.1, 0.3):
            top = 1.6 - 0.5 + math.sqrt(max(r * r - x * x, 0.0)) - 0.05
            wire([(x, gy - 0.05, 0.02), (x, gy - 0.05, top)])
        for z in (0.45, 0.9):
            wire([(-0.42, gy - 0.05, z), (0.42, gy - 0.05, z)])
        wire([(-0.5, gy - 0.05, 1.2 - 0.12), (0.5, gy - 0.05, 1.2 - 0.12)])

        # keep with a slender turret
        kx, ky, kw, kh = 0.9, 0.9, 2.7, 5.4
        box((kw, kw, kh), loc=(kx, ky, 0))
        merlons(kx - kw / 2 + 0.5, kx + kw / 2, ky - kw / 2 + 0.15, kh, thick=0.3)
        merlons(ky - kw / 2 + 0.5, ky + kw / 2, kx - kw / 2 + 0.15, kh, along="y", thick=0.3)
        for (x, z) in ((kx - 0.6, 3.4), (kx + 0.6, 3.4), (kx, 1.9)):
            arch_window(0.32, 0.72, (x, ky - kw / 2 - 0.03, z))
        for (y, z) in ((ky - 0.6, 3.6), (ky + 0.5, 3.6)):
            arch_window(0.3, 0.7, (kx - kw / 2 - 0.03, y, z), rot_z=90)
        tx, ty = kx - kw / 2, ky - kw / 2
        cyl(r=0.46, h=7.0, loc=(tx, ty, 0), segs=32)
        cyl(r=0.56, h=0.25, loc=(tx, ty, 6.75), segs=32)
        cone(r=0.62, h=1.9, loc=(tx, ty, 7.0), segs=32)
        flag_pole((tx, ty, 8.9), 0.9, 0.9, 0.36, direction=-1.0)
        arch_window(0.2, 0.44, (tx - 0.2, ty - 0.43, 5.9), rot_z=-25)

        # great hall with a pitched roof
        hx, hy = -2.3, 0.7
        box((2.4, 1.8, 2.3), loc=(hx, hy, 0))
        gable_roof(1.8, 2.4, 1.2, loc=(hx, hy, 2.3), rot_z=90)
        box((0.3, 0.3, 0.8), loc=(hx - 0.6, hy + 0.3, 2.8))

    # pines on the slopes
    for i, (x, y, s) in enumerate([(-7.2, -0.8, 1.0), (-6.4, -2.9, 1.2), (-7.6, 1.6, 0.9),
                                   (6.9, -2.2, 1.15), (7.5, 0.4, 0.95), (6.0, -3.9, 0.8)]):
        rho = math.hypot(x, y / 0.72)
        z = _mound_z(prof, rho)
        pine(h=2.6 * s, r=0.75 * s, tiers=3, loc=(x, y, z - 0.05), seed=i)

    # path from the gate down the slope
    for off in (-0.55, 0.55):
        pts = []
        for i in range(25):
            t = i / 24
            y = -D - 0.7 - t * 4.2
            x = off * (1 + 0.6 * t) + 1.6 * math.sin(t * 2.2) * t
            rho = math.hypot(x, y / 0.72)
            pts.append((x, y, _mound_z(prof, rho) + 0.03))
        wire(pts)


def _mound_z(prof, rho):
    pts = sorted(prof[:-1], key=lambda p: p[0])
    if rho <= pts[0][0]:
        return pts[0][1]
    for (r0, z0), (r1, z1) in zip(pts[:-1], pts[1:]):
        if r0 <= rho <= r1:
            t = (rho - r0) / (r1 - r0)
            return z0 + (z1 - z0) * t
    return pts[-1][1]



# =========================================================================== harbor (N)
def tall_ship(scale=1.0, brace=-48.0):
    """Three-masted ship, bow towards local +X, deck edge near z = 0."""
    hull = G.ship_hull(length=10.0, beam=1.6, depth=1.6, sheer=0.45, marks_k=(1, 7))
    box((1.8, 2.3, 0.7), loc=(-4.15, 0, 0.18))                  # stern castle
    for y in (-0.62, 0.0, 0.62):
        prism([(-0.15, 0), (0.15, 0), (0.15, 0.32), (-0.15, 0.32)], depth=0.05,
              loc=(-5.07, y, 0.36), rot=(0, 0, 90))
    box((1.1, 1.0, 0.5), loc=(1.3, 0, -0.05))                    # deck house
    for x in (-2.4, -1.4, -0.4, 0.6, 1.6, 2.6, 3.4):              # gun ports
        y = -1.58 * (0.95 if x < 3 else 0.8)
        prism([(-0.14, 0), (0.14, 0), (0.14, 0.24), (-0.14, 0.24)], depth=0.06,
              loc=(x, y, -0.62), rot=(0, 0, 0))
    tube([(4.6, 0, 0.3), (7.8, 0, 1.6)], radius=[0.1, 0.06], segs=10)   # bowsprit
    masts = [(2.6, 8.2, 3.3), (0.1, 9.4, 3.7), (-2.5, 7.2, 2.9)]
    for (mx, mh, sw) in masts:
        cyl(r=0.14, r2=0.07, h=mh + 0.4, loc=(mx, 0, -0.4), segs=12)
        cyl(r=0.4, h=0.08, loc=(mx, 0, 0.44 * mh), segs=24)
    yards = [(0.40, 1.0), (0.60, 0.84), (0.78, 0.68), (0.92, 0.5)]
    for j, (mx, mh, sw) in enumerate(masts):
        ys = yards if j < 2 else yards[1:]
        for k, (zf, wk) in enumerate(ys):
            wdt = sw * wk
            z_top = zf * mh
            z_bot = (ys[k - 1][0] * mh + 0.12) if k > 0 else 0.2 * mh
            with group(loc=(mx, 0, z_top), rot=(0, 0, brace)):
                wire([(0.1, -wdt / 2 - 0.2, 0.02), (0.1, wdt / 2 + 0.2, 0.02)])
                hh = z_top - z_bot
                low = 0.0 if k > 0 else 0.12

                def sail(u, v, wdt=wdt, hh=hh, low=low, wb=(ys[k - 1][1] * sw if k > 0 else wdt * 1.05)):
                    w = wdt + (wb - wdt) * v
                    y = (u - 0.5) * w
                    belly = 0.42 * math.sin(math.pi * u) * math.sin(math.pi * (0.1 + 0.8 * v))
                    sag = low * math.sin(math.pi * u) * v
                    return (0.1 + belly, y, -v * hh * 0.97 + sag)
                sheet(sail, nu=10, nv=6, name="sail")
    # spanker on the mizzen
    mx, mh = masts[2][0], masts[2][1]
    tube([(mx, 0, 0.8), (mx - 2.5, 0, 1.0)], radius=0.045, segs=8)
    tube([(mx, 0, 0.6 * mh), (mx - 2.1, 0, 0.6 * mh + 0.8)], radius=0.045, segs=8)

    def spanker(u, v):
        x = mx - 0.1 - u * (2.0 + 0.3 * v)
        z0 = 0.6 * mh + 0.8 * u
        return (x, -0.3 * math.sin(math.pi * u) * math.sin(math.pi * v), z0 + (1.0 + 0.2 * u - z0) * v)
    sheet(spanker, nu=8, nv=6, name="spanker")
    # jibs
    fx, fh = masts[0][0], masts[0][1]
    for (zt, bx) in ((0.74 * fh, 7.6), (0.55 * fh, 6.4)):
        a = Vector((fx + 0.18, 0, zt))
        b = Vector((bx, 0, 0.3 + (bx - 4.6) * 0.406))
        c = Vector((fx + 0.7, 0, 0.75))

        def jib(u, v, a=a, b=b, c=c):
            p = a.lerp(b, u)
            q = c.lerp(b, u)
            r = q.lerp(p, v)
            return (r.x, -0.3 * math.sin(math.pi * u) * math.sin(math.pi * v), r.z)
        sheet(jib, nu=8, nv=4, name="jib")
    # standing rigging
    for (mx, mh, sw) in masts:
        for side in (-1, 1):
            for dx in (-0.5, 0.0, 0.5):
                wire([(mx + dx, side * 1.45, 0.25), (mx, side * 0.12, 0.44 * mh)])
    wire([(masts[0][0], 0, 0.95 * masts[0][1]), (7.75, 0, 1.58)])
    wire([(masts[1][0], 0, 0.96 * masts[1][1]), (masts[0][0], 0, 0.62 * masts[0][1])])
    wire([(masts[2][0], 0, 0.96 * masts[2][1]), (masts[1][0], 0, 0.6 * masts[1][1])])
    wire([(masts[2][0], 0, 0.96 * masts[2][1]), (-5.0, 0, 0.9)])
    flag_pole((masts[1][0], 0, masts[1][1]), 0.7, 1.5, 0.34, direction=-1.0)
    return hull


@scene("harbor", az=-14, el=14, ppu=36, crease=130)
def build_harbor():
    R = rng(5)
    slab(blob_poly(11.0, 5.0, n=60, jag=0.035, seed=3), z0=-0.3, z1=0.0, name="icesheet")

    # rocky outcrop + lighthouse
    LX, LY = -6.6, 0.9
    rocks = [((1.9, 1.6, 1.25), (LX + 0.1, LY + 0.3, 0.75), 1), ((1.4, 1.2, 1.0), (LX - 1.8, LY - 0.5, 0.35), 2),
             ((1.3, 1.1, 0.95), (LX + 1.8, LY - 0.7, 0.3), 3), ((0.95, 0.8, 0.7), (LX - 0.6, LY - 1.7, 0.15), 4),
             ((0.7, 0.6, 0.5), (LX + 2.9, LY - 1.8, 0.05), 5), ((0.9, 0.8, 0.65), (LX - 3.1, LY - 0.2, 0.1), 6),
             ((0.55, 0.5, 0.4), (LX - 2.2, LY - 1.9, 0.0), 7), ((0.5, 0.45, 0.38), (LX + 1.3, LY - 2.3, 0.0), 8)]
    with G.soft():
        for size, loc, seed in rocks:
            G.contact_line(G.rock(size, loc=loc, seed=seed, n=16, jitter=0.12, flat_bottom=-0.55, smooth=True))
    top = 2.05
    with group(loc=(LX, LY, top)):
        cyl(r=1.3, h=0.6, segs=8, smooth=False, loc=(0, 0, -0.45))
        zs = [0, 1.6, 2.4, 3.6, 4.4, 6.0]
        prof = [(1.0 - 0.32 * z / 6.0, z) for z in zs] + [(0.0, 6.0)]
        lathe(prof, segs=48, marks=(1, 2, 3, 4), name="tower")
        cyl(r=1.02, h=0.2, loc=(0, 0, 6.0), segs=48)
        for k in range(16):
            a = 2 * math.pi * k / 16
            wire([(0.97 * math.cos(a), 0.97 * math.sin(a), 6.2), (0.97 * math.cos(a), 0.97 * math.sin(a), 6.62)])
        wire([(0.97 * math.cos(2 * math.pi * k / 64), 0.97 * math.sin(2 * math.pi * k / 64), 6.62) for k in range(65)])
        cyl(r=0.56, h=0.95, loc=(0, 0, 6.2), segs=40)
        for a in (-150, -120, -90, -60, -30):
            t = math.radians(a)
            wire([(0.57 * math.cos(t), 0.57 * math.sin(t), 6.25), (0.57 * math.cos(t), 0.57 * math.sin(t), 7.1)])
        lathe([(0.72, 0.0), (0.66, 0.16), (0.5, 0.4), (0.28, 0.56), (0.0, 0.62)], segs=40, loc=(0, 0, 7.15), name="dome")
        sphere(0.11, loc=(0, 0, 7.86), segs=16, rings=8)
        wire([(0, 0, 7.95), (0, 0, 8.4)])
        for (z, w, h) in ((0.0, 0.46, 0.85), (2.9, 0.26, 0.5), (4.9, 0.24, 0.46)):
            r = 1.0 - 0.32 * (z + h / 2) / 6.0
            arch_window(w, h, (0.0, -r - 0.01, z + 0.02), depth=0.06)
        c = Vector((0, 0, 6.67))
        for (dx, dz) in ((-1.0, 0.17), (-1.0, -0.06)):
            d = Vector((dx, -0.15, dz)).normalized()
            wire([c + d * 0.62, c + d * 4.4])
        for (dx, dz) in ((1.0, 0.24), (1.0, 0.05)):
            d = Vector((dx, -0.3, dz)).normalized()
            wire([c + d * 0.62, c + d * 2.2])
    with group(loc=(LX - 2.5, LY + 1.6, 0.03), rot=(0, 0, -6)):     # keeper's cottage
        box((1.7, 1.2, 1.0))
        gable_roof(1.2, 1.7, 0.7, loc=(0, 0, 1.0), rot_z=90, overhang=0.12)
        box((0.26, 0.26, 0.6), loc=(0.45, 0.2, 1.3))
        prism([(-0.2, 0), (0.2, 0), (0.2, 0.62), (-0.2, 0.62)], depth=0.05, loc=(-0.35, -0.62, 0))
        prism([(-0.17, 0), (0.17, 0), (0.17, 0.3), (-0.17, 0.3)], depth=0.05, loc=(0.35, -0.62, 0.42))

    # the tall ship, listing in the ice
    with group(loc=(3.6, 0.8, 0.95), rot=(-4, 2, -12)):
        hull = tall_ship()
    G.contact_line(hull, 0.0)
    # floes jammed around the hull and a little pressure ridge near the bow
    for i, (x, y, w) in enumerate([(-0.6, -1.5, 0.9), (1.3, -2.1, 0.7), (3.2, -1.9, 1.0), (5.1, -2.2, 0.75),
                                   (7.0, -1.5, 0.95), (2.2, -3.4, 0.6), (6.2, -3.3, 0.7), (-2.4, -2.6, 0.65)]):
        G.contact_line(slab(blob_poly(w, w * 0.62, n=7, jag=0.16, seed=60 + i), z0=-0.12, z1=0.1,
                            loc=(x, y, 0), rot=(R.uniform(-7, 7), R.uniform(-9, 9), R.uniform(0, 180)), name="floe"))
    for i, (x, y, rz, rx) in enumerate(((8.9, -0.9, 20, 24), (9.8, -0.6, -15, -20))):
        slab(blob_poly(0.8, 0.5, n=6, jag=0.12, seed=80 + i), z0=-0.1, z1=0.1, loc=(x, y, 0.1), rot=(rx, 0, rz))
    for (a, b) in [((-1.6, -1.6), (-3.6, -3.9)), ((8.3, -1.8), (9.8, -3.6)), ((5.4, -2.2), (6.0, -4.2)),
                   ((1.6, -2.3), (0.8, -4.3)), ((-4.2, -1.9), (-6.6, -3.4))]:
        zigzag(a, b, n=7, amp=0.2, seed=int(a[0] * 10))
    bird((-3.0, 0.0, 10.4), 0.42)
    bird((-1.8, 0.0, 11.1), 0.32)
    bird((-9.0, 0.0, 9.8), 0.36)



# =========================================================================== village (S)
def windmill():
    cyl(r=1.0, r2=0.66, h=4.0, segs=8, smooth=False)
    cyl(r=0.78, h=0.2, loc=(0, 0, 4.0), segs=8, smooth=False)
    lathe([(0.82, 0.0), (0.78, 0.35), (0.55, 0.72), (0.0, 0.95)], segs=24, loc=(0, 0, 4.2), name="cap", smooth=False)
    prism([(-0.28, 0), (0.28, 0), (0.28, 0.75), (0.0, 0.95), (-0.28, 0.75)], depth=0.06, loc=(0, -0.99, 0.0), rot=(0, 0, 0))
    window(0.3, 0.36, (0.0, -0.84, 2.35), cross=False)
    hub = Vector((0, -0.95, 4.55))
    cyl(r=0.19, h=0.3, loc=tuple(hub), rot=(90, 0, 0), segs=16)
    for k in range(4):
        a = math.radians(30 + 90 * k)
        d = Vector((math.cos(a), 0, math.sin(a)))
        n = Vector((-math.sin(a), 0, math.cos(a)))
        y = hub.y - 0.2
        p0 = Vector((hub.x, y, hub.z))
        wire([p0 + d * 0.15, p0 + d * 3.3])
        a0, a1 = p0 + d * 0.75, p0 + d * 3.3
        b0, b1 = a0 + n * 0.62, a1 + n * 0.62
        wire([a0, b0, b1, a1])
        for t in (0.25, 0.5, 0.75):
            wire([a0.lerp(a1, t), b0.lerp(b1, t)])
        wire([a0.lerp(b0, 0.5), a1.lerp(b1, 0.5)])


def bell_tower():
    box((1.7, 1.7, 4.4))
    for (x, y) in ((-0.7, -0.7), (0.7, -0.7), (-0.7, 0.7), (0.7, 0.7)):
        box((0.3, 0.3, 1.3), loc=(x, y, 4.4))
    box((1.95, 1.95, 0.25), loc=(0, 0, 5.7))
    box((1.95, 1.95, 0.2), loc=(0, 0, 4.4))
    lathe([(0.42, 0.0), (0.38, 0.1), (0.27, 0.35), (0.22, 0.7), (0.1, 0.82), (0.0, 0.84)], segs=24,
          loc=(0, 0, 4.72), name="bell")
    cone(r=1.25, h=2.4, loc=(0, 0, 5.95), segs=4, rot=(0, 0, 45))
    wire([(0, 0, 8.35), (0, 0, 9.0)])
    wire([(-0.22, 0, 8.78), (0.22, 0, 8.78)])
    c = Vector((0, -0.87, 3.5))
    wire([(c.x + 0.42 * math.cos(2 * math.pi * k / 40), c.y, c.z + 0.42 * math.sin(2 * math.pi * k / 40)) for k in range(41)])
    wire([tuple(c), (c.x, c.y, c.z + 0.3)])
    wire([tuple(c), (c.x + 0.22, c.y, c.z - 0.08)])
    arch_window(0.4, 0.8, (0, -0.87, 1.9), depth=0.04)


def stone_bridge(span=2.4, rise=0.68, length=5.0, width=1.3):
    L = length / 2
    deck = []
    for i in range(13):
        x = -L + 2 * L * i / 12
        deck.append((x, 0.45 + 0.5 * math.cos(math.pi * x / (2 * L)) ** 1.5))
    poly = [(-L, -0.2)] + deck + [(L, -0.2), (span / 2, -0.2)]
    for i in range(1, 12):
        t = math.pi * i / 12
        poly.append((span / 2 * math.cos(t), -0.2 + (rise + 0.2) * math.sin(t)))
    poly.append((-span / 2, -0.2))
    prism(poly, depth=width, name="bridge")
    for sy in (-1, 1):
        band = [(x, z) for (x, z) in deck] + [(x, z + 0.32) for (x, z) in reversed(deck)]
        prism(band, depth=0.14, loc=(0, sy * (width / 2 - 0.07), 0.0), name="parapet")
    # voussoir ring
    wire([(span / 2 * 1.28 * math.cos(math.pi * i / 16), -width / 2 - 0.01,
           -0.2 + (rise + 0.2) * 1.32 * math.sin(math.pi * i / 16)) for i in range(17)])


@scene("village", az=-8, el=17, ppu=36, crease=130)
def build_village():
    R = rng(21)
    base = blob_poly(11.2, 6.4, n=64, jag=0.03, seed=8)
    slab(base, z0=-0.3, z1=0.0, name="ground")
    # frozen stream, flowing towards the viewer, crossed by the bridge
    cl = [(-0.6, 6.6), (-0.2, 4.0), (0.6, 1.5), (0.7, -1.5), (1.4, -4.0), (2.2, -6.6)]
    for side in (-1, 1):
        pts = []
        for i in range(len(cl)):
            x, y = cl[i]
            w = 0.95 + 0.12 * math.sin(i * 1.7)
            pts.append((x + side * w, y, 0.02))
        sm = []
        for (a, b) in zip(pts[:-1], pts[1:]):
            for t in range(6):
                sm.append(Vector(a).lerp(Vector(b), t / 6))
        sm.append(Vector(pts[-1]))
        wire([p for p in sm if (-0.6 < p.y < 1.0) is False or True])
    zigzag((0.2, 3.2), (1.1, 2.2), n=4, amp=0.15, seed=3)
    zigzag((0.6, -3.0), (1.6, -4.4), n=4, amp=0.15, seed=4)
    with group(loc=(0.65, -1.4, 0.0)):
        stone_bridge()
    # cottages
    for i, (x, y, rz, kw) in enumerate([(-4.4, 1.6, 8, dict(w=2.3, d=1.7, h=1.4, roof=1.0, gable_front=False, smoke_puffs=True)),
                                        (-7.0, -1.4, -14, dict(w=1.8, d=1.6, h=1.2, roof=1.1, gable_front=True)),
                                        (-3.0, -3.4, 6, dict(w=1.6, d=1.3, h=1.0, roof=0.8, gable_front=True, chimney=False)),
                                        (3.7, 1.3, -8, dict(w=2.2, d=1.6, h=1.3, roof=0.95, gable_front=True, smoke_puffs=True)),
                                        (6.6, -2.3, 18, dict(w=2.0, d=1.5, h=1.2, roof=0.85, gable_front=False)),
                                        (3.6, -4.0, -4, dict(w=1.5, d=1.2, h=1.0, roof=0.8, gable_front=True, chimney=False))]):
        with group(loc=(x, y, 0.03), rot=(0, 0, rz)):
            house(seed=i, **kw)
    with group(loc=(-7.6, 3.6, 0.0)):
        lathe([(2.3, -0.3), (2.0, 0.1), (1.3, 0.45), (0.0, 0.55)], segs=48, scale=(1, 0.8, 1), name="hill")
        with group(loc=(0, 0, 0.5)):
            windmill()
    with group(loc=(6.4, 3.9, 0.03), rot=(0, 0, -6)):
        bell_tower()
        with group(loc=(-2.2, 0.35, 0)):
            box((2.6, 1.8, 2.0))
            gable_roof(1.8, 2.6, 1.2, loc=(0, 0, 2.0), rot_z=90, overhang=0.14)
            arch_window(0.36, 0.8, (-0.55, -0.92, 0.7), depth=0.04)
            arch_window(0.36, 0.8, (0.45, -0.92, 0.7), depth=0.04)
    for i, (x, y, s) in enumerate([(-9.8, 0.6, 1.0), (-9.4, -2.6, 0.85), (9.6, 0.8, 1.05), (8.8, -4.0, 0.8),
                                   (2.6, 4.9, 0.9), (-2.4, 4.8, 0.95), (9.8, 3.8, 0.8)]):
        pine(h=2.4 * s, r=0.72 * s, tiers=3, loc=(x, y, -0.02), seed=30 + i)
    # lamp post by the bridge
    with group(loc=(-1.0, -3.0, 0.0)):
        cyl(r=0.06, h=1.9, segs=8)
        cyl(r=0.22, r2=0.17, h=0.36, loc=(0, 0, 1.9), segs=6, smooth=False)
        cone(r=0.28, h=0.22, loc=(0, 0, 2.26), segs=6)



# =========================================================================== tree (W)
def _path(start, direction, length, n, R, bend=0.22, up=0.0, yk=0.35):
    pts = [Vector(start)]
    d = Vector(direction).normalized()
    step = length / n
    for i in range(n):
        d = (d + Vector((R.uniform(-bend, bend), R.uniform(-bend, bend) * yk, R.uniform(-bend, bend) + up))).normalized()
        d.y *= 0.8
        d.normalize()
        pts.append(pts[-1] + d * step)
    return pts


def _surface_line(pts, radii, theta, t0=0.0, t1=1.0, lift=0.02, wob=0.0, R=None):
    frames = G._frames(pts)
    out = []
    i0, i1 = int(t0 * (len(pts) - 1)), int(t1 * (len(pts) - 1))
    for i in range(i0, i1 + 1):
        t, n, b = frames[i]
        th = theta + (R.uniform(-wob, wob) if R else 0.0)
        out.append(pts[i] + (n * math.cos(th) + b * math.sin(th)) * (radii[i] + lift))
    return out


def lantern(top, string=0.9, seed=0, rays=True, size=1.5):
    """Hanging lantern; ``top`` is the attachment point on a branch."""
    x, y, z = top
    k = size
    wire([(x, y, z), (x, y, z - string)])
    with group(loc=(x, y, z - string - 0.6 * k), scale=k):
        wire_arc((0, -0.02, 0.6), 0.07, 0, 360, n=16)
        cyl(r=0.2, h=0.36, segs=6, smooth=False, rot=(0, 0, 30), loc=(0, 0, 0.0))
        cone(r=0.27, h=0.2, segs=6, rot=(0, 0, 30), loc=(0, 0, 0.36))
        cyl(r=0.15, h=0.06, segs=6, smooth=False, rot=(0, 0, 30), loc=(0, 0, -0.06))
        if rays:
            for j in range(6):
                a = math.radians(30 * (j % 3) - 30 + (180 if j >= 3 else 0))
                wire([(0.45 * math.cos(a), -0.3, 0.18 + 0.45 * math.sin(a)),
                      (0.68 * math.cos(a), -0.3, 0.18 + 0.68 * math.sin(a))])


@scene("tree", az=-6, el=11, ppu=33, crease=130)
def build_tree():
    R = rng(77)
    lathe([(8.6, -0.7), (7.8, -0.3), (5.5, 0.0), (0.0, 0.12)], segs=96, scale=(1, 0.6, 1), name="mound")
    # trunk: massive, flared, gnarled
    tp = [Vector((0.0, 0.0, -0.4)), Vector((0.1, 0.0, 0.8)), Vector((-0.15, 0.05, 2.0)),
          Vector((-0.05, 0.0, 3.2)), Vector((0.25, -0.05, 4.3)), Vector((0.35, 0.0, 5.0))]
    dense = []
    for a, b in zip(tp[:-1], tp[1:]):
        for k in range(5):
            dense.append(a.lerp(b, k / 5))
    dense.append(tp[-1])

    def trunk_r(z):
        return 1.2 + 1.0 * max(0.0, 1.0 - (z + 0.4) / 1.6) ** 2 - 0.15 * min(1.0, max(0.0, (z - 1.0) / 4.0))
    tr = [trunk_r(p.z) for p in dense]
    with G.soft():
        tube(dense, tr, segs=28, name="trunk")
    hang = []

    def grow(start, direction, length, r0, depth, n):
        pts = _path(start, direction, length, n, R, bend=0.16 + 0.06 * (3 - depth), up=0.04)
        r_end = 0.035 if depth == 0 else r0 * 0.45
        radii = [r0 + (r_end - r0) * (i / n) ** 0.9 for i in range(n + 1)]
        with G.soft():
            tube(pts, radii, segs=14 if depth >= 2 else 9, name="branch")
        if depth == 1:
            hang.append((pts, radii))
        if depth > 0:
            kids = {3: 3, 2: 3, 1: 2}[depth]
            for k in range(kids):
                t = 0.42 + 0.5 * k / max(1, kids - 1) + R.uniform(-0.05, 0.05)
                idx = min(n - 1, int(t * n))
                base = (pts[idx + 1] - pts[idx]).normalized()
                side = 1 if k % 2 == 0 else -1
                ang = math.radians(side * R.uniform(25, 45))
                c, s_ = math.cos(ang), math.sin(ang)
                d = Vector((base.x * c - base.z * s_, base.y * 0.4 + R.uniform(-0.15, 0.15), base.x * s_ + base.z * c))
                d.z = max(d.z, -0.1)
                grow(pts[idx], d, length * R.uniform(0.55, 0.68), radii[idx] * 0.72, depth - 1, max(5, n - 2))
        else:
            pass

    top = dense[-1]
    limbs = [(-1.0, 0.5, 6.4, 0.78), (-0.35, 1.0, 5.6, 0.72), (0.45, 1.0, 5.4, 0.72), (1.0, 0.42, 6.6, 0.78)]
    for (dx, dz, L, r) in limbs:
        grow(top + Vector((dx * 0.4, 0, -0.6)), (dx, R.uniform(-0.15, 0.15), dz), L, r, 3 if abs(dx) > 0.5 else 2, 10)
    # roots arching over the mound
    for k in range(10):
        a = math.radians(-180 + 360 * (k + 0.5) / 10 + R.uniform(-10, 10))
        if -125 < math.degrees(a) < -55:
            a = math.radians(-125 if math.degrees(a) < -90 else -55)
        d = Vector((math.cos(a), 0.6 * math.sin(a), 0)).normalized()
        L = R.uniform(3.4, 5.6)
        pts = []
        for i in range(13):
            t = i / 12
            p = d * (0.6 + L * t)
            p.z = 0.9 * (1 - t) ** 1.8 + 0.28 * math.sin(t * math.pi) + 0.05 - 0.45 * t ** 3
            p += Vector((-d.y, d.x, 0)) * 0.3 * math.sin(t * 4 + k)
            pts.append(p)
        with G.soft():
            tube(pts, [0.62 * (1 - 0.9 * i / 12) + 0.03 for i in range(13)], segs=10, flat=0.7, name="root")
    # door + round window in the trunk, little stone steps
    ry = -trunk_r(0.3) * 0.93
    with group(loc=(0.05, ry, 0.35)):
        prism(arch_poly(0.95, 1.55), depth=0.5, name="door")
        wire_arc((0.24, -0.27, 0.72), 0.06, 0, 360, n=12)
        prism(arch_poly(1.15, 1.72, n=14), depth=0.36, loc=(0, 0.02, -0.02), name="doorframe")
    for i in range(3):
        box((1.2 - 0.18 * i, 0.42, 0.16), loc=(0.05, ry - 0.55 - 0.42 * (2 - i) * 0.0 - 0.36 * (2 - i), 0.12 + 0.16 * i - 0.32))
    with group(loc=(0.45, -trunk_r(2.6) - 0.04, 2.55)):
        prism([(0.34 * math.cos(2 * math.pi * k / 24), 0.34 * math.sin(2 * math.pi * k / 24)) for k in range(24)],
              depth=0.12, name="porthole")
        wire([(-0.34, -0.08, 0), (0.34, -0.08, 0)])
        wire([(0, -0.08, -0.34), (0, -0.08, 0.34)])
    # bark grain
    for th in (-2.15, -1.75, -1.3, -0.85):
        wire(_surface_line(dense, tr, th + math.pi, 0.3, 0.97, wob=0.05, R=R))
    # lanterns hanging from the lower boughs
    cands = []
    for (pts, radii) in hang:
        for t in (0.35, 0.6, 0.8):
            i = int(t * (len(pts) - 1))
            p = pts[i]
            if 4.2 < p.z < 8.0 and abs(p.x) > 1.6:
                cands.append((p, radii[i]))
    cands.sort(key=lambda pr: pr[0].x)
    picked = []
    for p, r in cands:
        if all(abs(p.x - q.x) > 1.3 for q, _ in picked):
            picked.append((p, r))
    for k, (p, r) in enumerate(picked[:8]):
        lantern((p.x, p.y, p.z - r), string=0.7 + 0.5 * ((k * 7) % 3) / 2, seed=k)



# =========================================================================== observatory (NE)
def dome_shell(r=2.2, t=0.1, slit=0.7, slit_dir=0.0, segs=64):
    """Hemispherical dome shell with an observing slit (boolean difference)."""
    prof_o = [(r * math.cos(math.radians(a)), r * math.sin(math.radians(a))) for a in range(0, 91, 6)]
    outer = lathe(prof_o[:-1] + [(0.0, r)], segs=segs, name="dome", smooth=True)
    inner = lathe([(max(0.0, x - t), max(0.0, z - t) if z > 0 else -0.01) for x, z in prof_o[:-1]] + [(0.0, r - t)],
                  segs=segs, name="domein", smooth=True)
    cutter = box((slit, r * 2.4, r * 1.2), loc=(0, -r * 1.2, r * 0.32), rot=(0, 0, slit_dir), anchor="bottom")
    for o in (inner, cutter):
        m = outer.modifiers.new("d", 'BOOLEAN')
        m.operation = 'DIFFERENCE'
        m.solver = 'EXACT'
        m.object = o
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(outer.evaluated_get(dg))
    outer.modifiers.clear()
    outer.data = me
    for o in (inner, cutter):
        bpy.data.objects.remove(o, do_unlink=True)
    return outer


def star(loc, r=0.55, rot=90.0, inner=0.42):
    with group(loc=loc, rot=(90, 0, 0)):
        pass
    prism(star_poly(r, r * inner, 5, rot), depth=0.05, loc=loc, name="star")


@scene("observatory", az=-14, el=11, ppu=44, crease=130)
def build_observatory():
    R = rng(9)
    lathe([(6.2, -0.9), (5.4, -0.45), (3.6, 0.0), (0.0, 0.05)], segs=96, scale=(1, 0.62, 1), name="hill")
    with G.soft():
        for i, (x, y, sx) in enumerate([(-4.2, -1.6, 0.7), (4.6, -0.8, 0.55), (-3.2, -2.6, 0.45), (3.4, -2.4, 0.5)]):
            G.contact_line(G.rock((sx, sx * 0.8, sx * 0.7), loc=(x, y, -0.15), seed=90 + i, n=14, flat_bottom=-0.3, smooth=True), 0.0)
    with group(loc=(0, 0, 0.06)):
        cyl(r=2.25, h=0.35, segs=12, smooth=False)                  # plinth
        cyl(r=2.0, h=2.3, loc=(0, 0, 0.35), segs=64)                # drum
        cyl(r=2.18, h=0.22, loc=(0, 0, 2.65), segs=64)              # cornice
        for a in (-90, -125, -55):
            t = math.radians(a)
            if a == -90:
                continue
            arch_window(0.4, 0.85, (2.01 * math.cos(t), 2.01 * math.sin(t), 1.05), rot_z=a + 90, depth=0.06)
        prism(arch_poly(0.8, 1.45), depth=0.08, loc=(0.0, -2.02, 0.35), name="door")
        for i in range(3):
            box((1.3 - 0.16 * i, 0.35, 0.12), loc=(0.0, -2.35 - 0.3 * (2 - i) + 0.0, 0.0 + 0.12 * i - 0.06))
        dome_shell(r=1.95, t=0.1, slit=0.72, slit_dir=-35).location = (0, 0, 2.87)
        # telescope poking out of the slit
        d = Vector((math.sin(math.radians(35)) * 0.62, -math.cos(math.radians(35)) * 0.62, 0.78)).normalized()
        base = Vector((0, 0, 3.4))
        tp = [base + d * t for t in (0.0, 4.6)]
        with group():
            o = tube([base, base + d * 4.6], radius=[0.42, 0.34], segs=24, name="scope")
            tube([base + d * 3.9, base + d * 5.0], radius=0.42, segs=24, name="dewshield")
            for t in (1.9, 2.9):
                tube([base + d * t, base + d * (t + 0.18)], radius=[0.46, 0.43], segs=24, name="band")
            up = d.cross(Vector((1, 0, 0))).normalized()
            if up.z < 0:
                up = -up
            tube([base + d * 2.2 + up * 0.62, base + d * 3.4 + up * 0.62], radius=0.12, segs=12, name="finder")
            for t in (2.4, 3.2):
                wire([base + d * t + up * 0.38, base + d * t + up * 0.52])
        # catwalk railing around the cornice
        for k in range(24):
            a = 2 * math.pi * k / 24
            if math.sin(a) < 0.25:
                wire([(2.12 * math.cos(a), 2.12 * math.sin(a), 2.87), (2.12 * math.cos(a), 2.12 * math.sin(a), 3.3)])
        wire([(2.12 * math.cos(2 * math.pi * k / 96), 2.12 * math.sin(2 * math.pi * k / 96), 3.3) for k in range(97)])
    # little annex with a flat roof
    with group(loc=(-2.9, 0.6, 0.03), rot=(0, 0, 10)):
        box((2.0, 1.6, 1.6))
        box((2.3, 1.9, 0.18), loc=(0, 0, 1.6))
        window(0.5, 0.5, (-0.3, -0.82, 0.6))
        box((0.28, 0.28, 0.6), loc=(0.6, 0.3, 1.75))
    # night sky
    star((-3.4, 0.0, 9.4), 0.62, 90)
    star((-1.0, 0.0, 10.8), 0.48, 100)
    star((1.6, 0.0, 11.4), 0.4, 80)
    star((5.6, 0.0, 5.8), 0.45, 85)
    star((-5.2, 0.0, 11.0), 0.36, 88)
    # crescent moon and a ringed planet
    prism(G.crescent_poly(1.2, (-0.55, 0.25), 1.0), depth=0.05, loc=(4.9, 0.0, 10.6), rot=(0, -20, 0), name="moon")
    with group(loc=(-4.4, 0.0, 4.6), rot=(0, 0, 0)):
        sphere(0.62, segs=32, rings=16)
        with group(rot=(16, -22, 0)):
            lathe([(1.25, -0.01), (1.25, 0.01), (0.9, 0.01), (0.9, -0.01)], segs=48, smooth=False, name="ring")
    # shooting star
    with group(loc=(3.0, 0.0, 8.0)):
        prism(star_poly(0.34, 0.15, 5, 90), depth=0.05, name="comet")
        for k, off in enumerate((-0.18, 0.0, 0.18)):
            wire([(-0.42, -0.03, off * 0.7 - 0.2), (-2.3 + 0.4 * abs(k - 1), -0.03, off * 1.6 - 1.2)])



# =========================================================================== whale (SE)
def catmull(pts, n=10):
    pts = [Vector(p) for p in pts]
    out = []
    P = [pts[0]] + pts + [pts[-1]]
    for i in range(1, len(P) - 2):
        p0, p1, p2, p3 = P[i - 1], P[i], P[i + 1], P[i + 2]
        for k in range(n):
            t = k / n
            t2, t3 = t * t, t * t * t
            out.append(0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3))
    out.append(pts[-1])
    return out


def resample(pts, step):
    out = [pts[0]]
    acc = 0.0
    for a, b in zip(pts[:-1], pts[1:]):
        seg = (b - a).length
        while acc + seg >= step:
            t = (step - acc) / seg
            a = a.lerp(b, t)
            seg = (b - a).length
            out.append(a)
            acc = 0.0
        acc += seg
    return out


@scene("whale", az=-22, el=19, ppu=42, crease=130)
def build_whale():
    R = rng(31)
    slab(blob_poly(9.4, 4.1, n=60, jag=0.03, seed=12), z0=-0.3, z1=0.0, name="ice")
    spine = catmull([(-4.0, 0, 1.5), (-2.2, 0, 3.3), (0.6, 0, 4.4), (3.6, 0, 3.8), (6.0, 0, 2.2),
                     (7.7, 0, 0.8), (8.7, 0, -0.5)], n=14)
    verts = resample(spine, 0.56)
    n = len(verts)
    with G.soft():
        for i, p in enumerate(verts[:-1]):
            q = verts[i + 1]
            t = i / (n - 1)
            rv = 0.36 * (1 - t) + 0.09
            d = (q - p).normalized()
            tube([p + d * 0.06, p + d * 0.44], radius=rv, segs=16, name="vert")
            normal = Vector((-d.z, 0, d.x))
            if normal.z < 0:
                normal = -normal
            if t < 0.8:
                L = (0.6 + 0.55 * math.sin(min(1.0, t / 0.5) * math.pi * 0.85)) * (1 - 0.55 * t)
                a = p + d * 0.24 + normal * rv * 0.6
                b = a + (normal * 0.92 - d * 0.36).normalized() * L
                tube([a, b], radius=[0.11 * (1 - 0.4 * t), 0.05], segs=8, name="process")
        # skull: broad cranium, narrow arched rostrum, bowed jaws forming a U
        sphere(1.0, loc=(-4.0, 0, 1.45), scale=(1.0, 1.35, 0.68), segs=32, rings=16)
        secs = []
        for i in range(15):
            u = i / 14
            x = -4.4 - 3.9 * u
            w = 0.75 * (1 - u) ** 0.7 + 0.12
            h = 0.32 * (1 - u) + 0.08
            cz = 1.45 + 0.35 * math.sin(u * math.pi * 0.85) - 0.95 * u ** 1.5
            ring = []
            for j in range(18):
                a = 2 * math.pi * j / 18
                ring.append((x, w * math.cos(a), cz + h * math.sin(a)))
            secs.append(ring)
        loft(secs, name="rostrum")
        for side in (-1, 1):
            mand = catmull([(-3.7, side * 1.05, 0.75), (-5.0, side * 1.6, 0.5), (-6.8, side * 1.25, 0.35),
                            (-8.5, side * 0.2, 0.42)], n=12)
            tube(mand, [0.24 - 0.11 * i / (len(mand) - 1) for i in range(len(mand))], segs=12, name="jaw")
        # flipper bones spread on the ice like a hand
        with group(loc=(-1.6, -2.2, 0.0), rot=(0, 0, -8), scale=1.45):
            tube([(-0.9, 1.0, 0.16), (0, 0, 0.14)], radius=[0.2, 0.15], segs=12, name="humerus")
            for off in (-0.15, 0.15):
                tube([(off * 0.5, off * 0.8, 0.12), (0.95 + off * 0.6, -0.45 + off, 0.1)], radius=0.09, segs=10, name="ulna")
            for j in range(4):
                ang = math.radians(-58 + 24 * j)
                d = Vector((math.cos(ang), math.sin(ang) * 0.8, 0))
                c = Vector((1.05 + 0.08 * j, -0.5 + 0.2 * j - 0.25, 0.09))
                for k in range(3 if j in (0, 3) else 4):
                    a = c + d * (0.12 + 0.42 * k)
                    tube([a, a + d * 0.3], radius=[0.075 - 0.01 * k, 0.065 - 0.01 * k], segs=8, name="phalanx")
        # snow drifts where the tail dives into the ice
        for (x, y, rx, ry, h) in ((8.2, 0.3, 1.7, 1.3, 0.7), (-8.4, 1.6, 1.1, 0.8, 0.3), (2.6, 2.4, 1.8, 0.9, 0.35)):
            lathe([(1.0, -0.1), (0.85, 0.35), (0.5, 0.75), (0.0, 1.0)], segs=40, loc=(x, y, -0.05),
                  scale=(rx, ry, h), name="drift")
    # ribs: single-line arcs forming the cage
    for k in range(8):
        t = 0.1 + 0.32 * k / 7
        p = verts[int(t * (n - 1))]
        size = 1.0 - 0.3 * abs(k - 2.5) / 5.0
        drop = min(p.z - 0.15, 3.0 * size)
        for side in (-1, 1):
            ctrl = [p + Vector((0.0, side * 0.3, 0.0)),
                    p + Vector((0.15, side * 1.35 * size, -0.25 * drop)),
                    p + Vector((0.35, side * 1.9 * size, -0.65 * drop)),
                    p + Vector((0.55, side * 1.65 * size, -drop))]
            wire(catmull(ctrl, n=8))
    for (a, b) in [((-5.8, -2.4), (-7.4, -3.6)), ((2.4, -2.2), (3.2, -3.8)), ((5.8, -1.6), (7.4, -3.2))]:
        zigzag(a, b, n=6, amp=0.2, seed=int(b[0] * 7))



# =========================================================================== viaduct + train (SW)
def wheel(r, loc, spokes=0, width=0.12):
    x, y, z = loc
    cyl(r=r, h=width, loc=(x, y + width / 2, z), rot=(90, 0, 0), segs=28, anchor="center")
    cyl(r=r * 0.28, h=width + 0.06, loc=(x, y + width / 2 - 0.03, z), rot=(90, 0, 0), segs=12, anchor="center")


def locomotive():
    """Steam engine facing -X, rails at z = 0, centred on y = 0."""
    box((5.2, 1.1, 0.35), loc=(0.1, 0, 0.55))                       # frame
    cyl(r=0.6, h=3.0, loc=(-1.35, 0, 1.45), rot=(0, 90, 0), segs=32, anchor="center")   # boiler
    cyl(r=0.66, h=0.55, loc=(-2.6, 0, 1.45), rot=(0, 90, 0), segs=32, anchor="center")  # smokebox
    lathe([(0.2, 0.0), (0.18, 0.5), (0.24, 0.8), (0.36, 1.05), (0.36, 1.12), (0.0, 1.12)], segs=24,
          loc=(-2.6, 0, 1.95), name="chimney")
    lathe([(0.26, 0.0), (0.24, 0.22), (0.16, 0.38), (0.0, 0.42)], segs=20, loc=(-1.2, 0, 1.98), name="dome")
    lathe([(0.2, 0.0), (0.18, 0.16), (0.1, 0.27), (0.0, 0.3)], segs=20, loc=(-0.3, 0, 2.0), name="sand")
    box((1.5, 1.4, 1.55), loc=(0.85, 0, 0.9))                       # cab
    box((1.8, 1.6, 0.12), loc=(0.85, 0, 2.45))
    prism([(-0.28, 0), (0.28, 0), (0.28, 0.42), (0.0, 0.55), (-0.28, 0.42)], depth=0.04, loc=(0.85, -0.72, 1.6))
    prism([(-1.0, 0.0), (-0.3, 0.0), (0.0, 0.5), (-1.0, 0.5)], depth=1.0, loc=(-2.45, 0, 0.18), rot=(0, 0, 180),
          name="pilot")
    cyl(r=0.16, h=0.3, loc=(-2.95, 0, 1.95), rot=(0, 90, 0), segs=16, anchor="center")   # headlamp
    for x in (-1.6, -0.55, 0.5):
        wheel(0.52, (x, -0.62, 0.52))
    wheel(0.3, (-2.5, -0.62, 0.3))
    wire([(-1.6 + 0.3, -0.78, 0.45), (0.5 + 0.3, -0.78, 0.45)])
    wire([(-2.6, -0.67, 1.45), (-1.3, -0.67, 1.45)])


def tender():
    box((2.4, 1.3, 1.15), loc=(0, 0, 0.5))
    with G.soft():
        lathe([(1.0, 0.0), (0.7, 0.15), (0.0, 0.25)], segs=24, scale=(1.05, 0.55, 1.0), loc=(0, 0, 1.6), name="coal")
    for x in (-0.65, 0.65):
        wheel(0.32, (x, -0.66, 0.32))


def coach(length=3.4):
    box((length, 1.35, 1.25), loc=(0, 0, 0.5))
    roof = [(-0.75, 0.0)] + [(0.78 * math.cos(math.pi * (1 - i / 10)), 0.28 * math.sin(math.pi * (1 - i / 10)) + 0.02)
                             for i in range(11)] + [(0.75, 0.0)]
    prism(roof, depth=length + 0.12, loc=(0, 0, 1.75), rot=(0, 0, 90), name="roof")
    for i in range(4):
        x = -length / 2 + 0.55 + i * (length - 1.1) / 3
        prism([(-0.2, 0), (0.2, 0), (0.2, 0.42), (-0.2, 0.42)], depth=0.04, loc=(x, -0.69, 1.05))
    for x in (-length / 2 + 0.55, length / 2 - 0.55):
        for dx in (-0.3, 0.3):
            wheel(0.25, (x + dx, -0.66, 0.25))


def viaduct(n=5, span=2.7, pier=0.9, deck=6.0, spring=3.9, width=1.5):
    L = n * span + (n + 1) * pier
    x0 = -L / 2
    poly = [(x0, 0.0), (x0, deck), (-x0, deck), (-x0, 0.0)]
    for k in reversed(range(n)):
        a = x0 + pier + k * (span + pier)
        b = a + span
        poly.append((b, 0.0))
        poly.append((b, spring))
        for i in range(1, 12):
            t = math.pi * i / 12
            poly.append(((a + b) / 2 + span / 2 * math.cos(t), spring + span / 2 * math.sin(t)))
        poly.append((a, spring))
        poly.append((a, 0.0))
    prism(poly, depth=width, name="viaduct")
    box((L + 0.3, width + 0.3, 0.22), loc=(0, 0, deck))               # cornice
    for sy in (-1, 1):
        box((L + 0.3, 0.14, 0.3), loc=(0, sy * (width / 2 + 0.08), deck + 0.22))
    for k in range(n):
        a = x0 + pier + k * (span + pier)
        c = a + span / 2
        R = span / 2 + 0.32
        wire([(c + R * math.cos(math.pi * i / 20), -width / 2 - 0.02, spring + R * math.sin(math.pi * i / 20))
              for i in range(21)])
        wire([(a - 0.12, -width / 2 - 0.02, spring), (a + span + 0.12, -width / 2 - 0.02, spring)][0:1] +
             [(a - 0.12, -width / 2 - 0.02, spring)])
    for k in range(n + 1):
        a = x0 + k * (span + pier)
        box((pier + 0.24, width + 0.24, 0.3), loc=(a + pier / 2, 0, spring - 0.3))
    return L


@scene("viaduct", az=-16, el=9, ppu=34, crease=130)
def build_viaduct():
    R = rng(55)
    L = viaduct()

    def ground(x, y):
        t = min(1.0, max(0.0, (abs(x) - 6.6) / 3.6))
        h = 6.1 * (t * t * (3 - 2 * t))
        h += 0.35 * math.sin(x * 1.3 + y * 0.8) * t * (1 - t) * 4
        return h - 0.05 * y
    nx, ny = 88, 16
    vs, fs = [], []
    for j in range(ny + 1):
        for i in range(nx + 1):
            x = -11.2 + 22.4 * i / nx
            y = -3.6 + 7.2 * j / ny
            vs.append((x, y, ground(x, y)))
    for j in range(ny):
        for i in range(nx):
            a = j * (nx + 1) + i
            fs.append((a, a + 1, a + nx + 2, a + nx + 1))
    with G.soft():
        mesh_from(vs, fs, name="terrain", smooth=True)
    # cut-away front face so the diorama reads as a solid block
    front = [(x, ground(x, -3.6)) for x in [-11.2 + 22.4 * i / nx for i in range(nx + 1)]]
    prism([(-11.2, -0.6)] + front + [(11.2, -0.6)], depth=0.02, loc=(0, -3.61, 0), name="cut")
    # frozen river along the gorge floor
    for side in (-1, 1):
        wire([(x, side * 0.8 + 0.25 * math.sin(x * 0.5) - 1.0, 0.03) for x in [i * 0.25 - 6.4 for i in range(52)]])
    # the train crossing
    with group(loc=(-3.2, 0, 6.52)):
        locomotive()
        with group(loc=(3.1, 0, 0)):
            tender()
        with group(loc=(6.3, 0, 0)):
            coach()
        with group(loc=(10.0, 0, 0)):
            coach(3.0)
        with G.soft():
            p = Vector((-2.6, 0, 3.2))
            r = 0.35
            for i in range(7):
                sphere(r, loc=tuple(p), segs=24, rings=12)
                p += Vector((0.55 + 0.1 * i, 0.0, 0.18 + 0.05 * i))
                r *= 1.13
    for sy in (-0.42, 0.42):
        wire([(-L / 2 - 0.1, sy, 6.52), (L / 2 + 0.1, sy, 6.52)])
    for i, (x, y, s) in enumerate([(-5.4, -2.4, 0.9), (-4.2, -2.9, 0.7), (4.8, -2.6, 0.85), (5.9, -2.0, 0.7),
                                   (-10.3, 0.4, 0.95), (-9.6, -1.6, 0.75), (10.4, 0.6, 0.95), (9.8, -1.4, 0.8)]):
        pine(h=2.4 * s, r=0.75 * s, tiers=3, loc=(x, y, ground(x, y) - 0.05), seed=60 + i)



# =========================================================================== balloons (NW)
def peak(loc, h, r, n=6, seed=0, cap=0.38, lean=(0.0, 0.0)):
    """Faceted mountain with a zigzag snow cap."""
    R = rng(seed)
    x0, y0, z0 = loc
    apex = Vector((x0 + lean[0] * h, y0 + lean[1] * h, z0 + h))
    base = []
    for i in range(n):
        a = 2 * math.pi * (i + R.uniform(-0.25, 0.25)) / n
        rr = r * R.uniform(0.8, 1.15)
        base.append(Vector((x0 + rr * math.cos(a), y0 + rr * math.sin(a) * 0.8, z0)))
    verts = [tuple(apex)] + [tuple(b) for b in base]
    faces = [(0, 1 + i, 1 + (i + 1) % n) for i in range(n)] + [tuple(range(n, 0, -1))]
    mtn = mesh_from(verts, faces, name="peak")
    # snow cap: zigzag ring a little outside the surface
    ring = []
    for i in range(n):
        for half in (0, 1):
            if half == 0:
                b = base[i]
                f = cap * R.uniform(0.85, 1.15)
            else:
                b = base[i].lerp(base[(i + 1) % n], 0.5)
                f = cap * R.uniform(0.5, 0.7)
            p = apex.lerp(b, f)
            c = Vector((apex.x, apex.y, p.z))
            ring.append(c + (p - c) * 1.03)
    m = len(ring)
    cv = [tuple(apex + Vector((0, 0, 0.02)))] + [tuple(p) for p in ring]
    cf = [(0, 1 + i, 1 + (i + 1) % m) for i in range(m)]
    mesh_from(cv, cf, name="snowcap")
    return mtn


def balloon(loc, s=1.0, gores=12, seed=0, band=True):
    x, y, z = loc
    prof = [(0.32, 0.0), (0.42, 0.25), (0.7, 0.8), (1.05, 1.5), (1.22, 2.15), (1.18, 2.7),
            (0.95, 3.2), (0.55, 3.55), (0.0, 3.68)]
    with group(loc=(x, y, z), scale=s):
        lathe(prof, segs=48, meridians=gores, marks=(4,) if band else (), name="envelope")
        bz = -1.15
        box((0.62, 0.62, 0.5), loc=(0, 0, bz))
        cyl(r=0.1, h=0.22, loc=(0, 0, bz + 0.62), segs=10)
        for (cx, cy) in ((-0.28, -0.28), (0.28, -0.28), (-0.28, 0.28), (0.28, 0.28)):
            a = math.atan2(cy, cx)
            wire([(cx, cy, bz + 0.5), (0.33 * math.cos(a), 0.33 * math.sin(a), 0.02)])
        wire([(-0.31, -0.32, bz + 0.33), (0.31, -0.32, bz + 0.33)])


def cloud(loc, w=2.0, seed=0, puffs=5):
    R = rng(seed)
    x, y, z = loc
    with G.soft():
        for i in range(puffs):
            t = i / (puffs - 1) - 0.5
            r = (0.55 + 0.45 * math.cos(t * math.pi)) * w * 0.32 * R.uniform(0.85, 1.1)
            sphere(r, loc=(x + t * w * 1.1, y + R.uniform(-0.1, 0.1), z + r * 0.35), scale=(1.0, 0.6, 0.75),
                   segs=24, rings=12)


@scene("balloons", az=-4, el=8, ppu=36, crease=128)
def build_balloons():
    R = rng(77)
    slab(blob_poly(9.2, 3.6, n=56, jag=0.03, seed=33), z0=-0.3, z1=0.0, name="ground")
    peaks = [((-3.0, 2.0, -0.1), 7.4, 3.2, 7, 1), ((2.2, 2.4, -0.1), 8.4, 3.6, 7, 2), ((6.2, 1.2, -0.1), 5.6, 2.6, 6, 3),
             ((-6.6, 0.8, -0.1), 5.2, 2.5, 6, 4), ((-0.4, -0.6, -0.1), 4.4, 2.4, 6, 5), ((4.6, -1.4, -0.1), 3.6, 2.0, 5, 6),
             ((-4.6, -1.6, -0.1), 3.2, 1.9, 5, 7)]
    for (loc, h, r, n, seed) in peaks:
        G.contact_line(peak(loc, h, r, n=n, seed=seed, cap=0.36, lean=(R.uniform(-0.05, 0.05), 0.0)))
    for i, (x, y, s) in enumerate([(-7.8, -1.6, 0.8), (-7.0, -2.4, 0.6), (7.6, -1.8, 0.75), (8.2, -0.8, 0.6),
                                   (1.6, -2.6, 0.55)]):
        pine(h=2.2 * s, r=0.7 * s, tiers=3, loc=(x, y, -0.02), seed=90 + i)
    balloon((-3.6, -1.0, 9.0), 1.25, gores=12, seed=1)
    balloon((3.4, -0.6, 11.0), 1.0, gores=10, seed=2)
    balloon((7.0, 1.5, 8.4), 0.7, gores=10, seed=3, band=False)
    balloon((-7.4, 1.5, 12.0), 0.62, gores=10, seed=4, band=False)
    cloud((-0.4, -1.2, 6.2), 3.0, seed=1)
    cloud((6.4, -0.5, 4.6), 2.2, seed=2, puffs=4)
    cloud((-7.0, -0.2, 6.6), 2.0, seed=3, puffs=4)
    bird((0.2, -2.0, 13.4), 0.4)
    bird((1.4, -2.0, 14.0), 0.3)



# =========================================================================== inner ring extras
def crystal(loc, r=0.6, h=3.0, tip=0.9, rot=(0, 0, 0), seed=0):
    """Hexagonal ice crystal with a pointed tip (local Z up)."""
    R = rng(seed)
    with group(loc=loc, rot=rot):
        lathe([(r, -0.25), (r, h), (0.0, h + tip)], segs=6, smooth=False, phase=R.uniform(0, 1), name="crystal")


@scene("grotto", az=-12, el=12, ppu=38, crease=128)
def build_grotto():
    R = rng(5)
    slab(blob_poly(7.4, 3.6, n=48, jag=0.04, seed=41), z0=-0.3, z1=0.0, name="ice")
    with G.soft():
        G.contact_line(lathe([(4.4, -0.3), (4.0, 0.8), (3.0, 1.9), (1.6, 2.6), (0.0, 2.85)], segs=64,
                             scale=(1.0, 0.62, 1.0), name="mound"))
    with group(loc=(0.2, -2.35, 0.0)):
        prism(arch_poly(2.5, 2.4, n=16), depth=1.1, name="cavelip")
        prism(arch_poly(1.7, 1.95, n=16), depth=0.05, loc=(0, -0.58, 0), name="cave")
    # big crystals sprouting from the mound
    spec = [((0.3, 0.4, 1.4), 0.62, 4.4, 1.2, (0, 0, 0)), ((-1.5, 0.2, 1.1), 0.5, 3.3, 0.9, (0, -22, 0)),
            ((1.9, 0.1, 1.0), 0.48, 3.0, 0.85, (0, 24, 10)), ((-2.9, -0.3, 0.5), 0.38, 2.2, 0.7, (5, -40, 0)),
            ((3.2, -0.4, 0.4), 0.36, 2.0, 0.65, (0, 42, 0)), ((-0.6, 0.9, 1.6), 0.36, 2.6, 0.7, (12, -8, 0)),
            ((1.0, 1.0, 1.5), 0.32, 2.3, 0.6, (10, 14, 0))]
    for i, (loc, r, h, tip, rot) in enumerate(spec):
        crystal(loc, r, h, tip, rot, seed=i)
    # little crystal clusters on the ice
    for j, (x, y) in enumerate([(-5.0, -0.9), (4.9, -1.0), (-3.3, -2.3), (3.8, -2.3)]):
        for k in range(3):
            crystal((x + 0.35 * (k - 1), y + 0.1 * k, -0.1), 0.2 + 0.05 * (k == 1), 0.8 + 0.5 * (k == 1), 0.3,
                    rot=(0, (k - 1) * 28, 0), seed=10 + 3 * j + k)
    # glowing lantern at the cave mouth
    with group(loc=(1.95, -3.0, 0.0)):
        cyl(r=0.05, h=1.3, segs=8)
        wire([(0, 0, 1.3), (0.35, 0, 1.45), (0.5, 0, 1.3)])
        lantern((0.5, 0.0, 1.3), string=0.12, size=0.9, rays=True)
    for (a, b) in [((-1.5, -2.6), (-3.2, -3.4)), ((2.3, -2.6), (4.0, -3.2))]:
        zigzag(a, b, n=5, amp=0.18, seed=int(a[0] * 9))


def snowman(loc, s=1.0, hat="top", seed=0, arms=(1, 1), facing=0.0):
    R = rng(seed)
    with group(loc=loc, rot=(0, 0, facing), scale=s):
        with G.soft():
            sphere(1.0, loc=(0, 0, 0.85), segs=40, rings=20)
            sphere(0.74, loc=(0, 0, 2.15), segs=40, rings=20)
            sphere(0.54, loc=(0, 0, 3.15), segs=40, rings=20)
            G.torus(0.5, 0.13, loc=(0, 0, 2.72), segs=40, rsegs=10, scale=(1.05, 1.05, 1.0))
            box((0.24, 0.1, 0.7), loc=(0.28, -0.62, 1.95), rot=(8, 0, -12))
            for z in (1.82, 2.18, 2.52):
                y = -math.sqrt(max(0.0, 0.74 ** 2 - (z - 2.15) ** 2)) - 0.02
                sphere(0.075, loc=(0, y, z), segs=12, rings=6)
        for ex in (-0.18, 0.18):
            sphere(0.07, loc=(ex, -0.5, 3.28), segs=12, rings=6)
        cone(r=0.09, h=0.55, loc=(0.0, -0.5, 3.12), rot=(90, 0, 18), segs=12)
        wire([(-0.22 + 0.44 * i / 8, -0.53 + 0.02 * abs(i - 4) / 4, 2.98 - 0.08 * math.sin(math.pi * i / 8)) for i in range(9)])
        if hat == "top":
            cyl(r=0.62, h=0.06, loc=(0, 0, 3.56), segs=32)
            cyl(r=0.4, h=0.62, loc=(0, 0, 3.6), segs=32)
            cyl(r=0.41, h=0.12, loc=(0, 0, 3.66), segs=32)
        elif hat == "bobble":
            lathe([(0.52, 0.0), (0.52, 0.12), (0.46, 0.4), (0.3, 0.62), (0.0, 0.7)], segs=32, loc=(0, 0, 3.42))
            with G.soft():
                sphere(0.15, loc=(0, 0, 4.2), segs=16, rings=8)
        else:
            lathe([(0.6, 0.0), (0.6, 0.05), (0.32, 0.12), (0.3, 0.42), (0.0, 0.44)], segs=32, loc=(0, 0, 3.5))
        for side, on in zip((-1, 1), arms):
            if not on:
                continue
            a = Vector((side * 0.62, 0.0, 2.3))
            b = a + Vector((side * 1.1, 0.0, 0.55 + 0.2 * R.random()))
            wire([a, b])
            m = a.lerp(b, 0.7)
            wire([m, m + Vector((side * 0.22, 0, 0.32))])
            wire([b, b + Vector((side * 0.25, 0, 0.12))])
            wire([b, b + Vector((side * 0.1, 0, 0.3))])


@scene("snowfolk", az=-6, el=10, ppu=46, crease=128)
def build_snowfolk():
    R = rng(8)
    slab(blob_poly(6.0, 3.0, n=48, jag=0.035, seed=52), z0=-0.3, z1=0.0, name="snow")
    snowman((-2.3, 0.2, 0.0), 1.0, hat="top", seed=1)
    snowman((0.6, -0.4, 0.0), 0.82, hat="bobble", seed=2, arms=(1, 0))
    snowman((2.6, -1.0, 0.0), 0.6, hat="bowl", seed=3, arms=(1, 1))
    for i, (x, y, s) in enumerate([(-4.6, 1.2, 1.15), (-3.7, 1.9, 0.9), (4.3, 1.3, 1.1), (5.0, 0.4, 0.8)]):
        pine(h=2.8 * s, r=0.85 * s, tiers=3, loc=(x, y, -0.02), seed=110 + i)
    with G.soft():
        for (x, y, z, r) in ((4.2, -1.5, 0.28, 0.3), (4.75, -1.4, 0.28, 0.3), (4.48, -1.45, 0.72, 0.28)):
            sphere(r, loc=(x, y, z), segs=24, rings=12)
    # little sled
    with group(loc=(-4.2, -1.5, 0.0), rot=(0, 0, 12)):
        box((1.4, 0.7, 0.1), loc=(0, 0, 0.4))
        for sy in (-0.3, 0.3):
            pts = [(-0.75, sy, 0.15)] + [(0.6 + 0.25 * math.sin(math.pi * k / 8), sy, 0.35 - 0.25 * math.cos(math.pi * k / 8)) for k in range(9)]
            wire([(-0.75, sy, 0.1), (0.6, sy, 0.1)] + [(0.6 + 0.3 * math.sin(math.pi * k / 8), sy, 0.35 - 0.25 * math.cos(math.pi * k / 8)) for k in range(1, 9)])
            for x in (-0.45, 0.35):
                wire([(x, sy, 0.1), (x, sy, 0.35)])
        wire([(0.85, 0.0, 0.42), (1.5, 0.0, 0.2), (2.1, 0.2, 0.05)])


@scene("fountain", az=-10, el=18, ppu=44, crease=128)
def build_fountain():
    R = rng(4)
    lathe([(5.6, -0.3), (5.6, 0.0), (0.0, 0.0)], segs=96, scale=(1, 1, 1), marks=(), name="plaza", smooth=False)
    for rr in (4.0, 4.8):
        wire([(rr * math.cos(2 * math.pi * k / 120), rr * math.sin(2 * math.pi * k / 120), 0.02) for k in range(121)])
    lathe([(3.0, 0.0), (3.0, 0.75), (2.75, 0.75), (2.75, 0.5), (0.0, 0.5)], segs=64, name="pool")
    G.icicles(3.02, 0.72, n=30, length=(0.2, 0.45), seed=1)
    lathe([(0.75, 0.5), (0.55, 0.8), (0.45, 1.8), (0.6, 2.05), (0.0, 2.05)], segs=40, name="pedestal")
    lathe([(0.45, 1.9), (1.0, 2.0), (1.7, 2.3), (1.75, 2.5), (1.55, 2.5), (0.0, 2.35)], segs=48, name="basin2")
    G.icicles(1.74, 2.38, n=18, length=(0.22, 0.55), seed=2)
    lathe([(0.3, 2.4), (0.24, 3.3), (0.36, 3.5), (0.0, 3.5)], segs=32, name="stem")
    lathe([(0.24, 3.4), (0.6, 3.5), (0.95, 3.75), (0.98, 3.9), (0.85, 3.9), (0.0, 3.8)], segs=40, name="basin3")
    G.icicles(0.97, 3.82, n=11, length=(0.2, 0.42), seed=3)
    # frozen jet: an ice spire with splash crystals
    crystal((0.0, 0.0, 3.6), 0.18, 1.2, 0.5, seed=7)
    for k in range(5):
        a = 2 * math.pi * k / 5 + 0.3
        crystal((0.32 * math.cos(a), 0.32 * math.sin(a), 3.7), 0.09, 0.5, 0.3,
                rot=(math.degrees(0.6 * math.sin(a)), -math.degrees(0.6 * math.cos(a)), 0), seed=20 + k)
    # lamp posts and benches around the plaza
    for (x, y) in ((-4.4, 1.6), (4.4, 1.6)):
        with group(loc=(x, y, 0.0)):
            cyl(r=0.12, h=0.3, segs=8, smooth=False)
            cyl(r=0.05, h=2.8, segs=8)
            cyl(r=0.22, r2=0.16, h=0.4, loc=(0, 0, 2.8), segs=6, smooth=False)
            cone(r=0.3, h=0.24, loc=(0, 0, 3.2), segs=6)
    for (x, y, rz) in ((-3.6, -2.4, 30), (3.6, -2.4, -30)):
        with group(loc=(x, y, 0.0), rot=(0, 0, rz)):
            box((1.6, 0.5, 0.08), loc=(0, 0, 0.45))
            box((1.6, 0.06, 0.4), loc=(0, 0.25, 0.6))
            for bx in (-0.65, 0.65):
                box((0.08, 0.45, 0.45), loc=(bx, 0, 0.0))



# =========================================================================== hearth (centre)
@scene("hearth", az=0.7, el=0.7, ppu=40, crease=128, frame=(-23.0, 23.0, -23.0, 23.0), margin=0)
def build_hearth():
    """The Hearth: a sleeping sun, the first thing every player uncovers.
    1 unit = 10 px at the 0.25 compose scale.  Face radius 12 (120 px), eight wavy
    flame rays and eight short rays out to r = 21.8 (about 440 px across).

    Gameplay rules baked in: rime lines are indestructible and embers bounce off
    them, so the face rim is broken by eight 27 px openings (one under each short
    ray) and never encloses the start; every stroke is open (worldgen fills
    enclosed pockets under 70 cells); nothing within 3.4 units (34 px) of the
    centre, the start pocket.  Front view, XZ plane."""
    y = -0.4
    R_FACE, GAP = 12.0, 13.0                   # rim radius (units), opening width (degrees)
    for j in range(8):
        a0 = 90.0 - (22.5 + 45.0 * j) - GAP / 2       # clockwise from north, image angles
        a1 = a0 - 45.0 + GAP
        wire_arc((0.0, y, 0.0), R_FACE, a0, a1, n=24)
    for k in range(16):
        th = math.pi / 2 - 2 * math.pi * k / 16          # clockwise from north
        d = Vector((math.cos(th), 0.0, math.sin(th)))
        t = Vector((math.sin(th), 0.0, -math.cos(th)))    # clockwise tangent
        if k % 2 == 0:
            # long flame ray: tapered ribbon on one sine wave, open at the base
            r0, L, hw, amp = 13.7, 8.1, 1.85, 0.75
            left, right = [], []
            for i in range(33):
                u = i / 32
                c = amp * math.sin(2 * math.pi * u)
                w = hw * (1 - u) ** 1.15
                p = d * (r0 + L * u)
                left.append(p + t * (c - w))
                right.append(p + t * (c + w))
            pts = left + list(reversed(right[:-1]))
        else:
            # short ray: one straight stroke out of a rim opening
            pts = [d * 13.2, d * 17.6]
        wire([(q.x, y, q.z) for q in pts])
    # closed, sleeping eyes with three lashes each, relaxed brows above
    for sx in (-1, 1):
        cx, cz, hw, sag = 5.7 * sx, 1.9, 2.6, 1.2
        wire([(cx + hw * f, y, cz - sag * (1 - f * f)) for f in [i / 12 - 1 for i in range(25)]])
        for f in (-0.55, 0.0, 0.55):
            x0, z0 = cx + hw * f, cz - sag * (1 - f * f)
            dx, dz = 0.6 * f, -1.0
            ln = math.hypot(dx, dz)
            wire([(x0, y, z0), (x0 + dx / ln * 1.2, y, z0 + dz / ln * 1.2)])
        bx, bz = cx + 0.35 * sx, cz + 2.4
        wire([(bx + 2.2 * f, y, bz + 0.55 * (1 - f * f) - 0.25 * f * sx) for f in [i / 10 - 1 for i in range(21)]])
    # rosy cheeks: open crescents under the outer eye corners
    for sx in (-1, 1):
        cx, cz, r = 8.0 * sx, -2.0, 1.45
        wire([(cx + r * math.cos(math.radians(a)), y, cz + r * math.sin(math.radians(a)))
              for a in range(200, 341, 7)])
    # a soft, content smile
    wire([(3.4 * f, y, -4.6 - 1.6 * (1 - f * f)) for f in [i / 12 - 1 for i in range(25)]])


# =========================================================================== outer band pieces
@scene("pines_a", az=-8, el=12, ppu=30)
def build_pines_a():
    with G.soft():
        lathe([(3.0, -0.2), (2.4, 0.25), (1.2, 0.5), (0.0, 0.58)], segs=48, scale=(1, 0.6, 1), name="mound")
    for i, (x, y, s) in enumerate([(-1.4, 0.3, 1.0), (0.2, 0.6, 1.35), (1.6, 0.1, 0.9), (-0.5, -0.8, 0.75), (1.0, -0.9, 0.6)]):
        pine(h=3.0 * s, r=0.95 * s, tiers=3 + (s > 1.2), loc=(x, y, 0.42 - 0.1 * abs(x)), seed=200 + i)


@scene("pines_b", az=6, el=12, ppu=30)
def build_pines_b():
    with G.soft():
        lathe([(2.4, -0.2), (1.9, 0.2), (0.9, 0.42), (0.0, 0.5)], segs=48, scale=(1, 0.6, 1), name="mound")
    for i, (x, y, s) in enumerate([(-0.8, 0.2, 1.25), (0.8, 0.4, 1.0), (0.1, -0.7, 0.7)]):
        pine(h=3.0 * s, r=0.95 * s, tiers=3 + (s > 1.2), loc=(x, y, 0.38 - 0.1 * abs(x)), seed=210 + i)


@scene("pines_c", az=-4, el=12, ppu=30)
def build_pines_c():
    with G.soft():
        lathe([(3.6, -0.2), (2.9, 0.22), (1.5, 0.45), (0.0, 0.52)], segs=48, scale=(1, 0.55, 1), name="mound")
    for i, (x, y, s) in enumerate([(-2.2, 0.2, 0.85), (-0.9, 0.5, 1.15), (0.6, 0.3, 1.4), (2.1, 0.4, 0.95),
                                   (-0.1, -0.8, 0.7), (1.5, -0.7, 0.6)]):
        pine(h=3.0 * s, r=0.95 * s, tiers=3 + (s > 1.2), loc=(x, y, 0.38 - 0.08 * abs(x)), seed=220 + i)


@scene("mammoth", az=18, el=6, ppu=40, crease=128)
def build_mammoth():
    R = rng(3)
    with G.soft():
        sphere(1.0, loc=(0.0, 0, 2.35), scale=(2.0, 1.15, 1.35), segs=48, rings=24)
        sphere(1.0, loc=(0.9, 0, 3.05), scale=(1.15, 0.95, 1.0), segs=40, rings=20)
        sphere(1.0, loc=(2.05, 0, 3.0), scale=(0.85, 0.78, 0.95), segs=40, rings=20)
        sphere(0.62, loc=(2.0, 0, 3.75), scale=(1.0, 0.95, 1.0), segs=32, rings=16)
        trunk = catmull([(2.75, 0, 2.95), (3.15, 0, 2.2), (3.2, 0, 1.2), (3.05, 0, 0.55), (3.35, 0, 0.3), (3.55, 0, 0.55)], n=6)
        tube(trunk, [0.32 - 0.24 * i / (len(trunk) - 1) for i in range(len(trunk))], segs=16, name="trunk")
        for side in (-1, 1):
            tusk = catmull([(2.55, side * 0.38, 2.45), (3.3, side * 0.62, 1.55), (4.3, side * 0.62, 1.75),
                            (4.65, side * 0.3, 2.6)], n=8)
            tube(tusk, [0.16 - 0.12 * i / (len(tusk) - 1) for i in range(len(tusk))], segs=12, name="tusk")
        for (x, y) in ((1.3, -0.55), (1.3, 0.55), (-1.25, -0.55), (-1.25, 0.55)):
            tube([(x, y, 2.0), (x + 0.05, y, 0.9), (x, y, 0.08)], radius=[0.5, 0.44, 0.46], segs=20, name="leg")
        sphere(0.5, loc=(1.6, -0.62, 3.0), scale=(0.35, 0.25, 0.6), segs=20, rings=10)
        tube(catmull([(-1.95, 0, 2.7), (-2.3, 0, 2.2), (-2.35, 0, 1.6)], n=6), [0.1, 0.07, 0.05, 0.05, 0.05, 0.05, 0.05,
                                                                              0.05, 0.05, 0.05, 0.05, 0.05, 0.05], segs=8)
    wire_arc((2.45, -0.78, 3.2), 0.09, 0, 360, n=14)
    # shaggy fur: zig-zag fringe along the belly and the legs' tops, plus a few flowing hair lines
    fringe = []
    for i in range(29):
        x = -1.85 + 3.7 * i / 28
        z = 1.25 + 0.12 * math.cos(x * 0.8) - (0.32 if i % 2 else 0.0)
        y = -1.12 * math.sqrt(max(0.0, 1 - (x / 2.1) ** 2)) - 0.04
        fringe.append((x, y, z))
    wire(fringe)


def _snowflake(arms_fn, name="flake"):
    parts = []
    for k in range(6):
        with group(rot=(0, 60 * k, 0)):
            parts += arms_fn()
    hexr = 0.55
    parts.append(prism([(hexr * math.cos(math.pi / 3 * i + math.pi / 6), hexr * math.sin(math.pi / 3 * i + math.pi / 6))
                        for i in range(6)], depth=0.2, name="hub"))
    union(parts, name=name)


def _bar(x0, x1, w, ang=0.0, at=(0.0, 0.0)):
    with group(loc=(at[0], 0, at[1]), rot=(0, -ang, 0)):
        return prism([(x0, -w / 2), (x1, -w / 2), (x1, w / 2), (x0, w / 2)], depth=0.2, name="bar")


@scene("flake_a", az=0.7, el=0.7, ppu=30)
def build_flake_a():
    def arm():
        out = [_bar(0.0, 2.3, 0.32)]
        for (p, L) in ((0.9, 0.8), (1.55, 0.6)):
            for sgn in (1, -1):
                out.append(_bar(0.0, L, 0.26, ang=sgn * 60, at=(p, 0.0)))
        return out
    _snowflake(arm)


@scene("flake_b", az=0.7, el=0.7, ppu=30)
def build_flake_b():
    def arm():
        out = [_bar(0.0, 1.9, 0.3)]
        out.append(prism([(0.34 * math.cos(math.pi / 3 * i), 0.34 * math.sin(math.pi / 3 * i)) for i in range(6)],
                         depth=0.2, loc=(2.05, 0, 0), name="tip"))
        for sgn in (1, -1):
            out.append(_bar(0.0, 0.7, 0.26, ang=sgn * 50, at=(1.05, 0.0)))
        return out
    _snowflake(arm)


@scene("flake_c", az=0.7, el=0.7, ppu=30)
def build_flake_c():
    def arm():
        out = [_bar(0.0, 2.0, 0.3)]
        for sgn in (1, -1):
            out.append(_bar(0.0, 0.75, 0.24, ang=sgn * 35, at=(1.95, 0.0)))
            out.append(_bar(0.0, 0.5, 0.24, ang=sgn * 60, at=(1.1, 0.0)))
        return out
    _snowflake(arm)


def _aurora(seed, L=12.0, H=3.4, folds=2.2, rays=15):
    """Aurora curtain: a gently folded hanging sheet with tapered ends, a ragged
    top edge and irregularly spaced vertical light rays (edge marks)."""
    R = rng(seed)
    ph = [R.uniform(0, 6.28) for _ in range(6)]

    def fn(u, v):
        x = (u - 0.5) * L
        y = 0.8 * math.sin(2 * math.pi * folds * u + ph[0])
        base = 0.75 * math.sin(2 * math.pi * 0.65 * u + ph[1]) + 0.25 * math.sin(2 * math.pi * 1.7 * u + ph[2])
        taper = math.sin(math.pi * min(1.0, max(0.0, u))) ** 0.6
        rag = 0.82 + 0.1 * math.sin(2 * math.pi * 5.3 * u + ph[3]) + 0.08 * math.sin(2 * math.pi * 9.1 * u + ph[4])
        return (x, y, base + v * H * (0.15 + 0.85 * taper) * rag)
    nu = 160
    marks, u = [], 0.05
    while u < 0.95:
        marks.append(int(u * nu))
        u += R.uniform(0.55, 1.45) / rays
    sheet(fn, nu=nu, nv=4, name="aurora", marks_v=marks)


@scene("aurora_a", az=0, el=4, ppu=30)
def build_aurora_a():
    _aurora(1)


@scene("aurora_b", az=0, el=4, ppu=30)
def build_aurora_b():
    _aurora(7, L=10.0, H=3.0, folds=1.8, rays=12)


def _wave(seed, length=4.6):
    prof = [(0.0, 0.0), (1.2, 0.25), (2.2, 0.9), (2.9, 1.8), (3.2, 2.6), (3.5, 3.05), (3.95, 3.15), (4.35, 2.95),
            (4.5, 2.6), (4.35, 2.3), (4.12, 2.42), (3.88, 2.4), (3.72, 2.15), (3.78, 1.7), (4.02, 1.2), (4.5, 0.72),
            (5.2, 0.3), (6.0, 0.0)]
    with group(loc=(-3.0, 0, 0)):
        prism(prof, depth=length, name="wave")
        y = -length / 2 - 0.02
        wire([(0.9, y, 0.12), (1.9, y, 0.55), (2.6, y, 1.25), (3.0, y, 2.0), (3.35, y, 2.6), (3.8, y, 2.85)])
        wire([(2.6, y, 0.3), (3.1, y, 0.8), (3.35, y, 1.4), (3.4, y, 1.9)])
        with G.soft():
            R = rng(seed)
            for i in range(3):
                sphere(0.16 - 0.03 * i, loc=(4.9 + 0.5 * i, R.uniform(-1, 1), 3.2 - 0.45 * i), segs=16, rings=8)


@scene("wave_a", az=-38, el=12, ppu=34)
def build_wave_a():
    _wave(1)


@scene("wave_b", az=34, el=12, ppu=34)
def build_wave_b():
    _wave(2, length=3.6)


@scene("igloo", az=-14, el=14, ppu=34, crease=128)
def build_igloo():
    with G.soft():
        lathe([(3.2, -0.2), (2.6, 0.12), (1.4, 0.3), (0.0, 0.35)], segs=48, scale=(1, 0.6, 1), name="snow")
    prof = [(2.0 * math.cos(math.radians(a)), 2.0 * math.sin(math.radians(a))) for a in range(0, 90, 6)] + [(0.0, 2.0)]
    marks = [i for i, (r, z) in enumerate(prof) if i in (3, 6, 9, 12)]
    lathe(prof, segs=64, loc=(0, 0, 0.2), marks=marks, name="dome")
    with group(loc=(0.3, -1.6, 0.2)):
        prism(arch_poly(1.4, 1.25, n=14), depth=1.6, name="tunnel")
        prism(arch_poly(0.85, 0.95, n=14), depth=0.05, loc=(0, -0.82, 0.0), name="door")
    wire([(2.6 + 0.45 * math.cos(2 * math.pi * k / 24), -1.4 + 0.22 * math.sin(2 * math.pi * k / 24), 0.3) for k in range(25)])
    wire([(2.0, -1.2, 0.32), (2.8, -1.4, 1.6), (3.2, -1.5, 1.9)])
    wire([(3.2, -1.5, 1.9), (2.72, -1.4, 0.34)])


@scene("icebergs", az=-24, el=12, ppu=30, crease=132)
def build_icebergs():
    # pinnacle berg
    pin = [(-2.0, 0.0), (-1.7, 1.3), (-1.2, 1.9), (-0.9, 3.4), (-0.45, 2.6), (0.0, 4.2), (0.55, 2.9),
           (0.9, 3.3), (1.4, 1.6), (2.1, 0.0)]
    with group(loc=(-1.6, 0.6, 0.0)):
        prism(pin, depth=2.2, name="berg")
        y = -1.12
        for line in ([(-0.9, 3.4), (-0.7, 1.7), (-0.2, 0.4)], [(0.0, 4.2), (0.25, 2.2), (0.6, 0.6)],
                     [(0.9, 3.3), (1.15, 1.8)]):
            wire([(x, y, z) for x, z in line])
    # tabular berg
    tab = [(-1.5, 0.0), (-1.4, 1.5), (-0.6, 1.7), (0.4, 1.6), (1.3, 1.75), (1.6, 0.0)]
    with group(loc=(2.2, 1.4, 0.0), rot=(0, 0, 12)):
        prism(tab, depth=1.8, name="berg2")
        wire([(-0.3, -0.92, 1.62), (-0.1, -0.92, 0.7), (0.3, -0.92, 0.2)])
    with group(loc=(0.6, -1.0, 0.0), rot=(0, 0, -20)):
        prism([(-0.5, 0.0), (-0.3, 0.6), (0.1, 0.9), (0.5, 0.0)], depth=0.7, name="berg3")
    for (x, y) in ((-4.0, -0.8), (3.7, -0.5), (-1.0, -1.9), (2.3, -1.6), (4.4, 1.2)):
        wire([(x - 0.35 + 0.7 * k / 12, y, 0.02 + 0.08 * math.sin(2 * math.pi * k / 6)) for k in range(13)])


@scene("penguins", az=-28, el=8, ppu=40, crease=128)
def build_penguins():
    def penguin(loc, s=1.0, turn=0.0, chick=False, look=0.0):
        with group(loc=loc, rot=(0, 0, turn), scale=s):
            with G.soft():
                sphere(1.0, loc=(0, 0, 0.95), scale=(0.6, 0.52, 0.95), segs=40, rings=20)
                sphere(0.4, loc=(0, -0.04, 1.95), segs=32, rings=16)
                for side in (-1, 1):
                    sphere(1.0, loc=(side * 0.58, 0.05, 1.05), scale=(0.12, 0.22, 0.55), rot=(0, side * 18, 0),
                           segs=20, rings=10)
                    sphere(1.0, loc=(side * 0.2, -0.22, 0.05), scale=(0.2, 0.28, 0.07), segs=16, rings=8)
            with group(loc=(0, -0.04, 1.95), rot=(0, 0, look)):
                cone(r=0.1, h=0.36, loc=(0.0, -0.32, -0.04), rot=(96, 0, 0), segs=12)
                sphere(0.065, loc=(-0.16, -0.3, 0.1), segs=12, rings=6)
                sphere(0.065, loc=(0.16, -0.3, 0.1), segs=12, rings=6)
            if not chick:
                pts = []
                for k in range(33):
                    a = 2 * math.pi * k / 32
                    x = 0.34 * math.cos(a)
                    z = 0.95 + 0.62 * math.sin(a) - 0.05
                    yy = -0.52 * math.sqrt(max(0.0, 1 - (x / 0.6) ** 2 - ((z - 0.95) / 0.95) ** 2)) - 0.03
                    pts.append((x, yy, z))
                wire(pts)
    with G.soft():
        lathe([(2.6, -0.2), (2.1, 0.12), (1.0, 0.25), (0.0, 0.28)], segs=48, scale=(1, 0.6, 1), name="floe")
    penguin((-0.9, 0.1, 0.22), 1.0, turn=10, look=-62)
    penguin((0.75, 0.3, 0.22), 0.9, turn=-15, look=55)
    penguin((0.0, -0.75, 0.24), 0.5, turn=0, chick=True, look=-40)


@scene("stars", az=0.7, el=0.7, ppu=30)
def build_stars():
    for (x, z, r, rot) in ((0.0, 0.0, 0.75, 90), (2.0, 1.1, 0.48, 100), (-1.9, 1.3, 0.42, 80), (1.1, -1.4, 0.36, 95)):
        prism(star_poly(r, r * 0.42, 5, rot), depth=0.05, loc=(x, 0, z), name="star")
    for (x, z) in ((-1.2, -1.3), (2.6, -0.3)):
        wire([(x - 0.28, -0.1, z), (x + 0.28, -0.1, z)])
        wire([(x, -0.1, z - 0.28), (x, -0.1, z + 0.28)])


# =========================================================================== main
def main(argv):
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument("--work", required=True)
    ap.add_argument("--only", default="")
    ap.add_argument("--png", action="store_true")
    a = ap.parse_args(argv)
    names = [n for n in a.only.split(",") if n] or list(SCENES)
    sdir = os.path.join(a.work, "strokes")
    rdir = os.path.join(a.work, "renders")
    os.makedirs(sdir, exist_ok=True)
    os.makedirs(rdir, exist_ok=True)
    for name in names:
        spec = SCENES[name]
        t0 = time.time()
        G.reset()
        spec["fn"]()
        data = G.render_lines(os.path.join(sdir, name + ".json"), az=spec["az"], el=spec["el"],
                              ppu=spec["ppu"], margin=spec["margin"], crease=spec["crease"],
                              png=os.path.join(rdir, name + ".png") if a.png else None,
                              frame=spec["frame"])
        print(f"[mural] {name}: {data['width']}x{data['height']} px, {len(data['strokes'])} strokes, "
              f"{len(data['wires'])} wires, {time.time() - t0:.1f}s", flush=True)


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    main(argv)
