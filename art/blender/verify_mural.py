"""Check the Thawline mural deliverables against the spec.

    python verify_mural.py [--repo REPO]
    (also called by build_mural.py; numpy only, so Blender's Python works too)

Checks Mural.png: 3904x3904 8-bit grayscale (PNG colour type 0), values in
{0, 255}, no diagonal-only joins (4- and 8-connected components agree), nothing
outside r = 1890 or inside r = 30 around (1952, 1952), coverage of the disc,
no speckles or pinholes.  Checks layout.json and preview.png shapes.
Exit status 1 if a hard requirement fails.
"""

import argparse
import json
import os
import struct
import sys

import numpy as np

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mural_raster as MR  # noqa: E402

SIZE = 3904
CX = CY = 1952.0
R_DISC = 1890.0
R_CLEAR = 30.0
COVERAGE_RANGE = (3.0, 6.0)


def png_header(path):
    with open(path, "rb") as fh:
        head = fh.read(33)
    assert head[:8] == b"\x89PNG\r\n\x1a\n" and head[12:16] == b"IHDR"
    w, h, depth, ctype, comp, filt, inter = struct.unpack(">IIBBBBB", head[16:29])
    return dict(width=w, height=h, depth=depth, ctype=ctype, interlace=inter)


def main(argv):
    here = os.path.dirname(os.path.abspath(__file__))
    ap = argparse.ArgumentParser()
    ap.add_argument("--repo", default=os.path.abspath(os.path.join(here, "..", "..")))
    a = ap.parse_args(argv)
    png = os.path.join(a.repo, "game", "Assets", "Thawline", "Resources", "World", "Mural.png")
    lay_path = os.path.join(a.repo, "art", "mural", "layout.json")
    prev_path = os.path.join(a.repo, "art", "mural", "preview.png")
    fails = []

    def check(ok, msg):
        print(("  ok    " if ok else "  FAIL  ") + msg)
        if not ok:
            fails.append(msg)

    print(f"[verify] {png}")
    hd = png_header(png)
    check(hd["width"] == SIZE and hd["height"] == SIZE, f"size {hd['width']}x{hd['height']}")
    check(hd["depth"] == 8 and hd["ctype"] == 0 and hd["interlace"] == 0,
          f"8-bit grayscale, single channel (bit depth {hd['depth']}, colour type {hd['ctype']})")
    arr, _, _ = MR.read_png(png)
    vals = np.unique(arr)
    check(set(vals.tolist()) <= {0, 255}, f"values {vals.tolist()[:6]} in {{0, 255}}")
    img = arr == 255

    # 4-connectivity: no 2x2 window with only a diagonal pair lit
    a00, a01, a10, a11 = img[:-1, :-1], img[:-1, 1:], img[1:, :-1], img[1:, 1:]
    ndiag = int(np.count_nonzero((a00 & a11 & ~a01 & ~a10) | (a01 & a10 & ~a00 & ~a11)))
    check(ndiag == 0, f"diagonal-only joins: {ndiag}")
    idx4, lab4 = MR.components(img, 4)
    idx8, lab8 = MR.components(img, 8)
    n4 = int(np.count_nonzero(np.bincount(lab4)))
    n8 = int(np.count_nonzero(np.bincount(lab8)))
    check(n4 == n8, f"4-connected components {n4} == 8-connected components {n8}")

    ys, xs = np.nonzero(img)
    d_idx = np.hypot(xs - CX, ys - CY)
    d_ctr = np.hypot(xs + 0.5 - CX, ys + 0.5 - CY)
    rmax = float(np.maximum(d_idx, d_ctr).max())
    rmin = float(np.minimum(d_idx, d_ctr).min())
    check(rmax <= R_DISC, f"outermost line pixel at r = {rmax:.1f} (limit {R_DISC:.0f})")
    check(rmin >= R_CLEAR, f"innermost line pixel at r = {rmin:.1f} (clear radius {R_CLEAR:.0f})")

    yy, xx = np.mgrid[0:SIZE, 0:SIZE]
    disc = np.hypot(xx + 0.5 - CX, yy + 0.5 - CY) <= R_DISC
    del yy, xx
    cov = 100.0 * np.count_nonzero(img & disc) / np.count_nonzero(disc)
    lo, hi = COVERAGE_RANGE
    check(lo <= cov <= hi, f"coverage {cov:.2f}% of the disc (target {lo:.0f}-{hi:.0f}%)")

    counts = np.bincount(lab4)
    counts = counts[counts > 0]
    w = SIZE
    cy_, cx_ = idx4 // w, idx4 % w
    big = np.iinfo(np.int64).max
    x0 = np.full(len(idx4), big); np.minimum.at(x0, lab4, cx_)
    x1 = np.full(len(idx4), -1); np.maximum.at(x1, lab4, cx_)
    y0 = np.full(len(idx4), big); np.minimum.at(y0, lab4, cy_)
    y1 = np.full(len(idx4), -1); np.maximum.at(y1, lab4, cy_)
    live = x1 >= 0
    ext = (np.maximum(x1 - x0, y1 - y0) + 1)[live]
    nspeck = int(np.count_nonzero((counts < 18) | (ext < 7)))
    check(nspeck == 0, f"speckles (components < 18 px or < 7 px across): {nspeck}")
    holes, _ = MR.small_pockets(img, max_px=12)
    check(holes == 0, f"pinholes (enclosed background pockets < 12 px): {holes}")
    print(f"  info  {n4} line components, smallest {counts.min()} px / {ext.min()} px across")

    # layout.json
    with open(lay_path) as fh:
        lay = json.load(fh)
    keys_ok = all(isinstance(e, dict) and set(e) == {"id", "name", "cx", "cy", "radius"} and
                  all(isinstance(e[k], int) for k in ("cx", "cy", "radius")) for e in lay)
    check(keys_ok, f"layout.json: {len(lay)} entries of {{id, name, cx, cy, radius}}")
    ring = [e for e in lay if e["id"] != "hearth"]
    check(9 <= len(ring) <= 11, f"{len(ring)} ring vignettes + hearth")
    for e in lay:
        r = float(np.hypot(e["cx"] - CX, e["cy"] - CY))
        print(f"  info  {e['id']:12s} ({e['cx']:4d}, {e['cy']:4d}) r_vignette {e['radius']:3d}  "
              f"{r:6.0f} px from centre")

    ph = png_header(prev_path)
    check(ph["width"] == 1024 and ph["height"] == 1024 and ph["ctype"] == 2,
          f"preview.png {ph['width']}x{ph['height']} RGB")

    print("[verify] " + ("all checks passed" if not fails else f"{len(fails)} check(s) FAILED"))
    return not fails, dict(coverage=cov, components=n4, holes=holes)


if __name__ == "__main__":
    if "--" in sys.argv:                 # blender ... -P script.py -- args
        argv = sys.argv[sys.argv.index("--") + 1:]
    elif "bpy" in sys.modules:           # inside Blender without "--"
        argv = []
    else:
        argv = sys.argv[1:]
    ok, _ = main(argv)
    sys.exit(0 if ok else 1)
