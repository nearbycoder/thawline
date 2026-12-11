"""Raster helpers for the Thawline mural (numpy only, no Pillow/scipy needed so
it runs inside Blender's bundled Python as well as any plain Python+numpy)."""

import json
import struct
import zlib

import numpy as np


# --------------------------------------------------------------------------- PNG io
def write_png(path, arr):
    """Write uint8 array (H, W) grayscale or (H, W, 3) RGB as a PNG."""
    arr = np.ascontiguousarray(arr, dtype=np.uint8)
    if arr.ndim == 2:
        h, w = arr.shape
        ctype, rows = 0, arr
    else:
        h, w, _ = arr.shape
        ctype, rows = 2, arr.reshape(h, w * 3)
    raw = np.empty((h, rows.shape[1] + 1), dtype=np.uint8)
    raw[:, 0] = 0
    raw[:, 1:] = rows

    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    with open(path, "wb") as fh:
        fh.write(b"\x89PNG\r\n\x1a\n")
        fh.write(chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, ctype, 0, 0, 0)))
        fh.write(chunk(b"IDAT", zlib.compress(raw.tobytes(), 9)))
        fh.write(chunk(b"IEND", b""))


def read_png(path):
    """Minimal PNG reader for 8-bit, non-interlaced gray/RGB/RGBA files.
    Returns (array, color_type, bit_depth)."""
    with open(path, "rb") as fh:
        data = fh.read()
    assert data[:8] == b"\x89PNG\r\n\x1a\n", "not a PNG"
    pos, idat, ihdr = 8, [], None
    while pos < len(data):
        n = struct.unpack(">I", data[pos:pos + 4])[0]
        tag = data[pos + 4:pos + 8]
        body = data[pos + 8:pos + 8 + n]
        if tag == b"IHDR":
            ihdr = struct.unpack(">IIBBBBB", body)
        elif tag == b"IDAT":
            idat.append(body)
        pos += 12 + n
    w, h, depth, ctype, _, _, interlace = ihdr
    assert depth == 8 and interlace == 0, "only 8-bit non-interlaced PNGs"
    ch = {0: 1, 2: 3, 4: 2, 6: 4}[ctype]
    raw = np.frombuffer(zlib.decompress(b"".join(idat)), dtype=np.uint8)
    stride = w * ch
    raw = raw.reshape(h, stride + 1)
    out = np.zeros((h, stride), dtype=np.int32)
    prev = np.zeros(stride, dtype=np.int32)
    for y in range(h):
        f, line = raw[y, 0], raw[y, 1:].astype(np.int32)
        if f == 0:
            cur = line
        elif f == 2:
            cur = (line + prev) & 255
        else:  # filters 1, 3, 4 need sequential decoding
            cur = np.zeros(stride, dtype=np.int32)
            for x in range(stride):
                a = cur[x - ch] if x >= ch else 0
                b = prev[x]
                c = prev[x - ch] if x >= ch else 0
                if f == 1:
                    p = a
                elif f == 3:
                    p = (a + b) // 2
                else:
                    pa, pb, pc = abs(b - c), abs(a - c), abs(a + b - 2 * c)
                    p = a if (pa <= pb and pa <= pc) else (b if pb <= pc else c)
                cur[x] = (line[x] + p) & 255
        out[y] = cur
        prev = cur
    out = out.astype(np.uint8)
    if ch > 1:
        out = out.reshape(h, w, ch)
    return out, ctype, depth


# --------------------------------------------------------------------------- strokes
def load_strokes(path):
    with open(path) as fh:
        d = json.load(fh)
    polys = [np.array(s, dtype=np.float64).reshape(-1, 2) for s in d["strokes"]]
    wires = [np.array(s, dtype=np.float64).reshape(-1, 2) for s in d.get("wires", [])]
    return d, polys, wires


def poly_length(p):
    return float(np.hypot(*np.diff(p, axis=0).T).sum()) if len(p) > 1 else 0.0


def rasterize(polys, shape, step=0.45):
    """1-px skeleton of polylines (list of (N, 2) arrays in pixel coords)."""
    h, w = shape
    sk = np.zeros(shape, dtype=bool)
    segs_a, segs_b = [], []
    for p in polys:
        if len(p) >= 2:
            segs_a.append(p[:-1])
            segs_b.append(p[1:])
        elif len(p) == 1:
            segs_a.append(p)
            segs_b.append(p)
    if not segs_a:
        return sk
    A = np.concatenate(segs_a)
    B = np.concatenate(segs_b)
    L = np.hypot(*(B - A).T)
    n = np.maximum(1, np.ceil(L / step).astype(np.int64)) + 1
    seg = np.repeat(np.arange(len(A)), n)
    start = np.cumsum(n) - n
    t = (np.arange(n.sum()) - start[seg]) / np.maximum(n[seg] - 1, 1)
    P = A[seg] + (B - A)[seg] * t[:, None]
    x = np.floor(P[:, 0]).astype(np.int64)
    y = np.floor(P[:, 1]).astype(np.int64)
    ok = (x >= 0) & (x < w) & (y >= 0) & (y < h)
    sk[y[ok], x[ok]] = True
    return sk


def dilate2(sk):
    """2x2 dilation: turns an 8-connected skeleton into a ~2 px 4-connected line."""
    out = sk.copy()
    out[1:, :] |= sk[:-1, :]
    out[:, 1:] |= sk[:, :-1]
    out[1:, 1:] |= sk[:-1, :-1]
    return out


def fix_diagonals(img, forbid=None, max_iter=50):
    """Fill one orthogonal corner wherever two pixels touch only diagonally."""
    img = img.copy()
    for _ in range(max_iter):
        a = img[:-1, :-1]
        b = img[:-1, 1:]
        c = img[1:, :-1]
        d = img[1:, 1:]
        diag = a & d & ~b & ~c
        anti = b & c & ~a & ~d
        if not diag.any() and not anti.any():
            return img
        ys, xs = np.nonzero(diag)
        _fill(img, forbid, ys, xs + 1, ys + 1, xs)
        ys, xs = np.nonzero(anti)
        _fill(img, forbid, ys, xs, ys + 1, xs + 1)
    return img


def _fill(img, forbid, y1, x1, y2, x2):
    if len(y1) == 0:
        return
    if forbid is None:
        img[y1, x1] = True
        return
    ok1 = ~forbid[y1, x1]
    img[y1[ok1], x1[ok1]] = True
    rest = ~ok1
    ok2 = rest & ~forbid[y2, x2]
    img[y2[ok2], x2[ok2]] = True
    # both corners forbidden: drop the pixels instead of bridging
    bad = rest & ~ok2
    if bad.any():
        img[y1[bad], x2[bad]] = False
        img[y2[bad], x1[bad]] = False


def components(img, conn=4):
    """4- (or 8-) connected component labelling via vectorised union-find.
    Returns (flat_indices_of_white_pixels, label_per_pixel)."""
    h, w = img.shape
    flat = img.ravel()
    idx = np.flatnonzero(flat)
    n = len(idx)
    if n == 0:
        return idx, np.zeros(0, dtype=np.int64)
    pos = np.full(flat.size, -1, dtype=np.int64)
    pos[idx] = np.arange(n)
    col = idx % w
    ar = np.arange(n)
    ea, eb = [], []
    # neighbour offsets: right, down (+ down-right, down-left for 8-connectivity)
    steps = [(1, col != w - 1), (w, None)]
    if conn == 8:
        steps += [(w + 1, col != w - 1), (w - 1, col != 0)]
    for off, colok in steps:
        nb = idx + off
        ok = nb < flat.size
        if colok is not None:
            ok &= colok
        ok[ok] = flat[nb[ok]]
        ea.append(ar[ok])
        eb.append(pos[nb[ok]])
    ea = np.concatenate(ea)
    eb = np.concatenate(eb)
    lab = np.arange(n)
    while True:
        la, lb = lab[ea], lab[eb]
        m = np.minimum(la, lb)
        new = lab.copy()
        np.minimum.at(new, la, m)
        np.minimum.at(new, lb, m)
        for _ in range(4):
            new = new[new]
        if np.array_equal(new, lab):
            break
        lab = new
    return idx, lab


def remove_small(img, min_pixels=24, min_extent=7):
    """Drop connected blobs that would read as speckle."""
    h, w = img.shape
    idx, lab = components(img)
    if len(idx) == 0:
        return img, 0
    counts = np.bincount(lab, minlength=len(idx))
    ys, xs = idx // w, idx % w
    big = np.iinfo(np.int64).max
    xmin = np.full(len(idx), big); np.minimum.at(xmin, lab, xs)
    xmax = np.full(len(idx), -1); np.maximum.at(xmax, lab, xs)
    ymin = np.full(len(idx), big); np.minimum.at(ymin, lab, ys)
    ymax = np.full(len(idx), -1); np.maximum.at(ymax, lab, ys)
    ext = np.maximum(xmax - xmin, ymax - ymin) + 1
    small = (counts < min_pixels) | (ext < min_extent)
    kill = small[lab] & (counts[lab] > 0)
    out = img.copy()
    out.ravel()[idx[kill]] = False
    nrem = int(np.count_nonzero(small & (counts > 0)))
    return out, nrem


def small_pockets(img, max_px=12, step=464, margin=24):
    """Enclosed background pockets of fewer than ``max_px`` pixels (pinholes
    where lines run together; they read as noise, not as shapes).
    Returns (count, mask).  Tiled so the huge background is never labelled in
    one go; each pocket is taken from the tile whose core holds its first pixel
    (component labels are the smallest member index, i.e. that pixel)."""
    assert max_px <= margin
    h, w = img.shape
    mask = np.zeros_like(img, dtype=bool)
    found = 0
    for cy0 in range(0, h, step):
        for cx0 in range(0, w, step):
            ty0, tx0 = max(0, cy0 - margin), max(0, cx0 - margin)
            ty1, tx1 = min(h, cy0 + step + margin), min(w, cx0 + step + margin)
            sub = img[ty0:ty1, tx0:tx1]
            if not sub.any():
                continue
            idx, lab = components(~sub)
            sh, sw = sub.shape
            ys, xs = idx // sw, idx % sw
            counts = np.bincount(lab, minlength=len(idx))
            edge = (ys == 0) | (xs == 0) | (ys == sh - 1) | (xs == sw - 1)
            touches = np.zeros(len(idx), dtype=bool)
            touches[lab[edge]] = True
            roots = np.flatnonzero((counts > 0) & (counts < max_px) & ~touches)
            gy, gx = ys[roots] + ty0, xs[roots] + tx0
            core = (gy >= cy0) & (gy < cy0 + step) & (gx >= cx0) & (gx < cx0 + step)
            roots = roots[core]
            found += len(roots)
            if len(roots):
                sel = np.zeros(len(idx), dtype=bool)
                sel[roots] = True
                pix = sel[lab]
                mask[ys[pix] + ty0, xs[pix] + tx0] = True
    return found, mask


def line_image(polys, shape):
    """Polylines -> final 2 px, 4-connected boolean line image."""
    return fix_diagonals(dilate2(rasterize(polys, shape)))
