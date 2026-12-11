"""Compose the Thawline mural from the line-art strokes captured by mural_scenes.py.

Pure numpy (runs in Blender's bundled Python or any Python with numpy):
    python compose_mural.py --work DIR [--repo REPO]
    blender -b --factory-startup -P art/blender/compose_mural.py -- --work DIR

Writes
    game/Assets/Thawline/Resources/World/Mural.png   3904x3904 8-bit gray, lines 255 on 0
    art/mural/layout.json                            vignette regions
    art/mural/preview.png                            1024x1024 marketing preview
"""

import argparse
import json
import math
import os
import sys

import numpy as np

sys.dont_write_bytecode = True     # keep art/blender free of __pycache__
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mural_raster as MR  # noqa: E402

SIZE = 3904
CX = CY = 1952.0
R_DISC = 1890.0
R_CLEAR = 30.0          # start pocket: no lines this close to the centre
# keep-out margins used while drawing (so the 4-connectivity fix can never
# push a pixel across the hard limits)
R_DRAW_MAX = R_DISC - 3.0
R_DRAW_MIN = R_CLEAR + 2.0

# ----------------------------------------------------------------------------- layout
# Vignettes: (id, display name, scene, angle in degrees clockwise from north,
#             distance from centre in px, scale).  The content bbox centre of the
# scene's strokes is placed at that polar position.  The hearth (the sleeping sun,
# about 440 px across) is placed by its frame centre: it is modelled around the
# world origin, so the start pocket stays exactly at the mural centre.
VIGNETTES = [
    ("hearth", "The Sleeping Sun", "hearth", 0, 0, 0.25),
    ("harbor", "The Frozen Harbor", "harbor", 0, 1090, 1.0),
    ("observatory", "The Stargazer's Dome", "observatory", 43, 1150, 1.2),
    ("castle", "Rimeholt Castle", "castle", 89, 1110, 1.04),
    ("whale", "The Whale's Rest", "whale", 134, 1130, 1.0),
    ("village", "Hollowfrost Village", "village", 180, 1095, 0.98),
    ("viaduct", "The Frostline Viaduct", "viaduct", 228, 1120, 0.98),
    ("tree", "The Lantern Tree", "tree", 271, 1100, 1.02),
    ("balloons", "The Balloon Peaks", "balloons", 317, 1135, 1.12),
    ("grotto", "The Crystal Grotto", "grotto", 62, 560, 0.92),
    ("snowfolk", "The Snowfolk Glade", "snowfolk", 200, 545, 0.95),
    ("fountain", "The Frozen Fountain", "fountain", 318, 565, 0.95),
]

# Decorations: (scene, angle, distance, scale, mirror).  Outer-band pieces are
# pulled inwards automatically if they would cross the disc edge.
DECOR = [
    # north: frozen sea
    ("wave_a", 343, 1690, 1.4, False),
    ("icebergs", 8, 1700, 1.35, False),
    ("wave_b", 27, 1660, 1.4, True),
    # north-east: night sky
    ("aurora_a", 40, 1720, 1.22, False),
    ("stars", 57, 1650, 1.3, False),
    ("flake_a", 67, 1760, 1.4, False),
    # east
    ("pines_a", 77, 1690, 1.5, False),
    ("mammoth", 104, 1650, 1.35, True),
    ("flake_b", 117, 1750, 1.3, False),
    # south-east: the whale coast
    ("penguins", 126, 1670, 1.5, False),
    ("icebergs", 146, 1700, 1.2, True),
    ("wave_a", 158, 1705, 1.2, True),
    # south
    ("pines_c", 169, 1670, 1.45, False),
    ("igloo", 187, 1700, 1.5, False),
    ("flake_c", 199, 1760, 1.3, False),
    # south-west: mammoth steppe
    ("pines_b", 208, 1690, 1.5, True),
    ("mammoth", 237, 1650, 1.4, False),
    ("mammoth", 249, 1700, 0.95, False),
    # west
    ("flake_a", 259, 1760, 1.25, False),
    ("pines_a", 285, 1700, 1.45, True),
    ("igloo", 297, 1705, 1.3, True),
    # north-west: sky
    ("stars", 305, 1660, 1.2, False),
    ("aurora_b", 323, 1690, 1.4, False),
    ("flake_b", 333, 1760, 1.2, False),
    # extra band pieces in the wider gaps
    ("flake_c", 90, 1760, 1.2, False),
    ("pines_c", 222, 1690, 1.35, True),
    ("flake_b", 272, 1760, 1.2, False),
    # mid-ring pockets between the vignettes
    ("penguins", 152, 720, 1.25, True),
    ("mammoth", 243, 850, 0.95, False),
    ("flake_b", 2, 690, 0.95, False),
    # little finds close to the hearth
    ("stars", 8, 440, 0.85, False),
    ("pines_b", 128, 430, 0.95, False),
    ("flake_c", 160, 400, 0.8, False),
    ("pines_c", 258, 440, 0.8, True),
    ("flake_a", 285, 420, 0.75, False),
]

R_FIT = 1872.0          # decorations are pulled in so no line passes this radius
BAND_SCALE = 1.08       # global size tweak for the outer band

MIN_STROKE_PX = 2.5     # drop Freestyle fragments shorter than this (final px)
MIN_WIRE_PX = 5.0       # drop wire fragments shorter than this (final px)


def polar(angle, dist):
    a = math.radians(angle)
    return CX + dist * math.sin(a), CY - dist * math.cos(a)


def load_scene(work, scene):
    d, polys, wires = MR.load_strokes(os.path.join(work, "strokes", scene + ".json"))
    return d, polys, wires


def place(d, polys, wires, cx, cy, scale, mirror=False, anchor="bbox"):
    """Transform scene strokes (render px) into canvas px."""
    allp = [p for p in polys + wires if len(p)]
    pts = np.concatenate(allp)
    if anchor == "frame":
        ox, oy = d["width"] / 2.0, d["height"] / 2.0
    else:
        ox = (pts[:, 0].min() + pts[:, 0].max()) / 2.0
        oy = (pts[:, 1].min() + pts[:, 1].max()) / 2.0

    def tf(p):
        q = (p - (ox, oy)) * scale
        if mirror:
            q[:, 0] = -q[:, 0]
        return q + (cx, cy)
    out = [tf(p) for p in polys if MR.poly_length(p) * scale >= MIN_STROKE_PX]
    out += [tf(p) for p in wires if MR.poly_length(p) * scale >= MIN_WIRE_PX]
    return out


def item_mask(polys):
    """Rasterise one item into a cropped mask; returns (mask, x0, y0)."""
    pts = np.concatenate(polys)
    x0 = int(math.floor(pts[:, 0].min())) - 3
    y0 = int(math.floor(pts[:, 1].min())) - 3
    x1 = int(math.ceil(pts[:, 0].max())) + 4
    y1 = int(math.ceil(pts[:, 1].max())) + 4
    loc = [p - (x0, y0) for p in polys]
    m = MR.dilate2(MR.rasterize(loc, (y1 - y0, x1 - x0)))
    return m, x0, y0


def build(work, verbose=True):
    cache = {}
    items = []          # (kind, id, name, mask, x0, y0, cx, cy)
    for (vid, name, scene, ang, dist, scale) in VIGNETTES:
        if scene not in cache:
            cache[scene] = load_scene(work, scene)
        d, polys, wires = cache[scene]
        cx, cy = polar(ang, dist)
        anchor = "frame" if vid == "hearth" else "bbox"
        P = place(d, polys, wires, cx, cy, scale, anchor=anchor)
        m, x0, y0 = item_mask(P)
        items.append(("vignette", vid, name, m, x0, y0, cx, cy))
    for k, (scene, ang, dist, scale, mirror) in enumerate(DECOR):
        if scene not in cache:
            cache[scene] = load_scene(work, scene)
        d, polys, wires = cache[scene]
        if dist > 1400:
            scale *= BAND_SCALE
        for _ in range(4):          # pull inwards until it fits inside the disc
            cx, cy = polar(ang, dist)
            P = place(d, polys, wires, cx, cy, scale, mirror=mirror)
            pts = np.concatenate(P)
            rmax = float(np.hypot(pts[:, 0] - CX, pts[:, 1] - CY).max()) + 2.5
            if rmax <= R_FIT:
                break
            dist -= (rmax - R_FIT) + 1.0
        m, x0, y0 = item_mask(P)
        items.append(("decor", f"{scene}#{k}", scene, m, x0, y0, cx, cy))

    canvas = np.zeros((SIZE, SIZE), dtype=bool)
    for (_, _, _, m, x0, y0, _, _) in items:
        h, w = m.shape
        ys0, xs0 = max(0, y0), max(0, x0)
        ys1, xs1 = min(SIZE, y0 + h), min(SIZE, x0 + w)
        if ys1 > ys0 and xs1 > xs0:
            canvas[ys0:ys1, xs0:xs1] |= m[ys0 - y0:ys1 - y0, xs0 - x0:xs1 - x0]

    yy, xx = np.mgrid[0:SIZE, 0:SIZE]
    # distance measured from the pixel index and from the pixel centre; both must pass
    d_idx = np.hypot(xx - CX, yy - CY)
    d_ctr = np.hypot(xx + 0.5 - CX, yy + 0.5 - CY)
    dmax = np.maximum(d_idx, d_ctr)
    dmin = np.minimum(d_idx, d_ctr)
    del yy, xx, d_idx, d_ctr
    allowed = (dmax <= R_DRAW_MAX) & (dmin >= R_DRAW_MIN)
    hard_forbid = (dmax > R_DISC - 0.5) | (dmin < R_CLEAR + 0.5)
    clipped = int(np.count_nonzero(canvas & ~allowed))
    canvas &= allowed
    canvas, nspeck = MR.remove_small(canvas, min_pixels=18, min_extent=7)
    canvas = MR.fix_diagonals(canvas, forbid=hard_forbid)
    canvas, nspeck2 = MR.remove_small(canvas, min_pixels=18, min_extent=7)
    canvas = MR.fix_diagonals(canvas, forbid=hard_forbid)
    # close pinholes (< 12 px pockets where lines run together); filling a
    # fully enclosed pocket cannot create a diagonal-only join
    npock, pockets = MR.small_pockets(canvas, max_px=12)
    canvas |= pockets & ~hard_forbid
    disc = dmax <= R_DISC
    stats = dict(clipped=clipped, speckles=nspeck + nspeck2, pinholes=npock,
                 coverage=float(np.count_nonzero(canvas & disc)) / float(np.count_nonzero(disc)) * 100.0)
    if verbose:
        report_overlaps(items)
    return canvas, items, stats


def report_overlaps(items, gap=14):
    """Print pairs of items whose line pixels come closer than ``gap`` px, and
    items that poke outside the drawable annulus."""
    boxes = [(it[4], it[5], it[4] + it[3].shape[1], it[5] + it[3].shape[0]) for it in items]
    for i in range(len(items)):
        for j in range(i + 1, len(items)):
            a, b = boxes[i], boxes[j]
            if a[0] - gap > b[2] or b[0] - gap > a[2] or a[1] - gap > b[3] or b[1] - gap > a[3]:
                continue
            # dilate item i by gap and test against item j in the shared window
            x0, y0 = min(a[0], b[0]) - gap, min(a[1], b[1]) - gap
            x1, y1 = max(a[2], b[2]) + gap, max(a[3], b[3]) + gap
            A = np.zeros((y1 - y0, x1 - x0), bool)
            B = np.zeros_like(A)
            mi, mj = items[i][3], items[j][3]
            A[a[1] - y0:a[1] - y0 + mi.shape[0], a[0] - x0:a[0] - x0 + mi.shape[1]] = mi
            B[b[1] - y0:b[1] - y0 + mj.shape[0], b[0] - x0:b[0] - x0 + mj.shape[1]] = mj
            Ad = A.copy()
            for _ in range(gap // 2):
                Ad[1:, :] |= Ad[:-1, :]
                Ad[:-1, :] |= Ad[1:, :]
                Ad[:, 1:] |= Ad[:, :-1]
                Ad[:, :-1] |= Ad[:, 1:]
            hits = np.count_nonzero(Ad & B)
            if hits:
                print(f"  [overlap] {items[i][1]} ~ {items[j][1]}: {hits} px within {gap} px")
    for it in items:
        m, x0, y0 = it[3], it[4], it[5]
        ys, xs = np.nonzero(m)
        r = np.hypot(xs + x0 - CX, ys + y0 - CY)
        if r.max() > R_DRAW_MAX or (it[1] != "hearth" and r.min() < 250):
            print(f"  [extent] {it[1]}: r in [{r.min():.0f}, {r.max():.0f}]")


def layout_entries(items):
    out = []
    for (kind, vid, name, m, x0, y0, cx, cy) in items:
        if kind != "vignette":
            continue
        ys, xs = np.nonzero(m)
        xs = xs + x0
        ys = ys + y0
        if vid == "hearth":
            ccx, ccy = CX, CY
        else:
            ccx = (xs.min() + xs.max() + 1) / 2.0
            ccy = (ys.min() + ys.max() + 1) / 2.0
        rad = float(np.hypot(xs + 0.5 - ccx, ys + 0.5 - ccy).max())
        out.append({"id": vid, "name": name, "cx": int(round(ccx)), "cy": int(round(ccy)),
                    "radius": int(math.ceil(rad + 4))})
    return out


def area_downsample(img, n):
    """Exact area-weighted resample of a square float image to n x n."""
    N = img.shape[0]
    f = N / n
    W = np.zeros((n, N), dtype=np.float32)
    for i in range(n):
        a, b = i * f, (i + 1) * f
        j0, j1 = int(math.floor(a)), int(math.ceil(b))
        for j in range(j0, min(j1, N)):
            W[i, j] = max(0.0, min(b, j + 1) - max(a, j))
    W /= f
    return W @ img @ W.T


def make_preview(canvas, n=1024):
    cov = area_downsample(canvas.astype(np.float32), n)
    alpha = np.clip(1.0 - (1.0 - cov) ** 3.2, 0.0, 1.0)
    bg = np.array([0x07, 0x0B, 0x18], np.float32)
    fg = np.array([0xCF, 0xEF, 0xFF], np.float32)
    s = n / SIZE
    yy, xx = np.mgrid[0:n, 0:n]
    d = np.hypot(xx + 0.5 - CX * s, yy + 0.5 - CY * s)
    ring = 0.28 * np.clip(1.0 - np.abs(d - (R_DISC + 6) * s) / 0.9, 0.0, 1.0)
    a = np.maximum(alpha, ring)[..., None]
    img = bg * (1 - a) + fg * a
    return np.clip(np.round(img), 0, 255).astype(np.uint8)


def main(argv):
    ap = argparse.ArgumentParser()
    here = os.path.dirname(os.path.abspath(__file__))
    ap.add_argument("--work", required=True)
    ap.add_argument("--repo", default=os.path.abspath(os.path.join(here, "..", "..")))
    ap.add_argument("--debug", action="store_true", help="also write a colour-coded debug PNG to --work")
    a = ap.parse_args(argv)
    canvas, items, stats = build(a.work)
    mural = canvas.astype(np.uint8) * 255
    out_png = os.path.join(a.repo, "game", "Assets", "Thawline", "Resources", "World", "Mural.png")
    os.makedirs(os.path.dirname(out_png), exist_ok=True)
    MR.write_png(out_png, mural)
    lay = layout_entries(items)
    out_json = os.path.join(a.repo, "art", "mural", "layout.json")
    os.makedirs(os.path.dirname(out_json), exist_ok=True)
    with open(out_json, "w") as fh:
        json.dump(lay, fh, indent=2)
        fh.write("\n")
    MR.write_png(os.path.join(a.repo, "art", "mural", "preview.png"), make_preview(canvas))
    if a.debug:
        dbg = np.zeros((SIZE, SIZE, 3), np.uint8)
        dbg[canvas] = 255
        MR.write_png(os.path.join(a.work, "mural_debug.png"), dbg)
    print(f"[compose] coverage {stats['coverage']:.2f}% of disc, clipped {stats['clipped']} px, "
          f"removed {stats['speckles']} speckles, closed {stats['pinholes']} pinholes -> {out_png}")
    return stats


if __name__ == "__main__":
    if "--" in sys.argv:                 # blender ... -P script.py -- args
        argv = sys.argv[sys.argv.index("--") + 1:]
    elif "bpy" in sys.modules:           # inside Blender without "--"
        argv = []
    else:
        argv = sys.argv[1:]
    main(argv)
