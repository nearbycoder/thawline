"""Shared helpers for the Thawline brand-art scripts (icons, logo, app icon, key art).

Runs inside Blender 5.3 and uses only bpy + Blender's bundled numpy, so every
asset can be regenerated with nothing but `blender` on PATH.

Contents
  * paths / argv helpers
  * scene reset + render setup helpers (EEVEE / Cycles, EXR round-trip)
  * a tiny 2D signed-distance-field (SDF) toolkit used to design glyph outlines
  * marching squares + Douglas-Peucker -> Blender 2D curve (extruded, bevelled)
  * image post-processing in linear premultiplied float (resample, blur, bloom)
  * colour-managed saving through Image.save_render (Standard / AgX ...)
"""
import math
import os
import sys
import tempfile
from collections import defaultdict

import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
TMP = os.environ.get("THAWLINE_ART_TMP") or os.path.join(tempfile.gettempdir(), "thawline-art")
os.makedirs(TMP, exist_ok=True)


def repo_path(*parts):
    p = os.path.join(REPO, *parts)
    os.makedirs(os.path.dirname(p), exist_ok=True)
    return p


def tmp_path(*parts):
    p = os.path.join(TMP, *parts)
    os.makedirs(os.path.dirname(p), exist_ok=True)
    return p


def script_args():
    """Arguments after `--` on the blender command line."""
    if "--" in sys.argv:
        return sys.argv[sys.argv.index("--") + 1:]
    return []


def hex_rgb(h):
    """'#070b18' -> linear float RGB (for shader / world colours)."""
    h = h.lstrip("#")
    c = [int(h[i:i + 2], 16) / 255.0 for i in (0, 2, 4)]
    return tuple(srgb_to_linear(np.array(c)).tolist())


def srgb_to_linear(c):
    c = np.asarray(c, dtype=np.float64)
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def linear_to_srgb(c):
    c = np.clip(np.asarray(c, dtype=np.float64), 0.0, None)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(c, 1 / 2.4) - 0.055)


# ----------------------------------------------------------------------------
# Scene helpers
# ----------------------------------------------------------------------------

def reset_scene():
    """Delete every object and orphan datablock so a script starts from scratch."""
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for coll in (bpy.data.meshes, bpy.data.curves, bpy.data.materials, bpy.data.cameras,
                 bpy.data.lights, bpy.data.images, bpy.data.node_groups, bpy.data.worlds):
        for d in list(coll):
            try:
                coll.remove(d)
            except Exception:
                pass
    for c in list(bpy.data.collections):
        bpy.data.collections.remove(c)
    return bpy.context.scene


def setup_render(width, height, engine="BLENDER_EEVEE", transparent=True, samples=32,
                 view="Standard", look="None", exposure=0.0):
    s = bpy.context.scene
    s.render.engine = engine
    s.render.resolution_x = int(width)
    s.render.resolution_y = int(height)
    s.render.resolution_percentage = 100
    s.render.film_transparent = transparent
    s.render.dither_intensity = 0.0
    s.render.use_compositing = False
    s.render.use_sequencer = False
    s.view_settings.view_transform = view
    s.view_settings.look = look
    s.view_settings.exposure = exposure
    s.view_settings.gamma = 1.0
    if engine == "BLENDER_EEVEE":
        s.eevee.taa_render_samples = samples
    elif engine == "CYCLES":
        enable_gpu()
        s.cycles.samples = samples
        s.cycles.use_denoising = True
    return s


def enable_gpu():
    """Use Metal/CUDA/OptiX for Cycles when available (falls back to CPU)."""
    s = bpy.context.scene
    try:
        prefs = bpy.context.preferences.addons["cycles"].preferences
        for dev_type in ("METAL", "OPTIX", "CUDA", "HIP", "ONEAPI"):
            try:
                prefs.compute_device_type = dev_type
            except TypeError:
                continue
            prefs.get_devices()
            gpus = [d for d in prefs.devices if d.type == dev_type]
            if gpus:
                for d in prefs.devices:
                    d.use = d.type == dev_type
                s.cycles.device = "GPU"
                return dev_type
    except Exception as e:  # pragma: no cover - depends on machine
        print("GPU setup failed:", e)
    s.cycles.device = "CPU"
    return "CPU"


def add_camera(name="Camera", ortho_scale=None, lens=50.0, location=(0, 0, 10), rotation=(0, 0, 0),
               clip_end=1000.0):
    cam = bpy.data.cameras.new(name)
    if ortho_scale is not None:
        cam.type = "ORTHO"
        cam.ortho_scale = ortho_scale
    else:
        cam.lens = lens
    cam.clip_start = 0.01
    cam.clip_end = clip_end
    ob = bpy.data.objects.new(name, cam)
    bpy.context.scene.collection.objects.link(ob)
    ob.location = location
    ob.rotation_euler = rotation
    bpy.context.scene.camera = ob
    return ob


def look_at(obj, target, up=(0.0, 0.0, 1.0), roll=0.0):
    """Point an object's -Z axis at `target` keeping its local +Y towards `up`
    (cameras / lights).  Pass up=(0, 1, 0) for Y-up layouts."""
    from mathutils import Matrix, Vector
    fwd = (Vector(target) - obj.location).normalized()
    z = -fwd
    x = Vector(up).cross(z)
    if x.length < 1e-6:
        x = Vector((1.0, 0.0, 0.0))
    x.normalize()
    y = z.cross(x)
    m = Matrix((x, y, z)).transposed()
    obj.rotation_euler = m.to_euler()
    if roll:
        obj.rotation_euler.rotate_axis("Z", roll)


def render_to_array(path=None):
    """Render the current scene to a float EXR and return it as linear premultiplied
    RGBA numpy array, row 0 = top of image."""
    s = bpy.context.scene
    if path is None:
        path = tmp_path("render_%d.exr" % os.getpid())
    s.render.image_settings.file_format = "OPEN_EXR"
    s.render.image_settings.color_mode = "RGBA"
    s.render.image_settings.color_depth = "32"
    s.render.image_settings.exr_codec = "ZIP"
    s.render.filepath = path
    bpy.ops.render.render(write_still=True)
    return load_image(path)


def load_image(path):
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size
    a = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    bpy.data.images.remove(img)
    return a.reshape(h, w, 4)[::-1].copy()


def save_image(arr, path, fmt="PNG", view="Standard", look="None", exposure=0.0, depth="8",
               quality=93, dither=0.0, rgb_only=False):
    """Save a linear, premultiplied float RGBA array (row 0 = top) through Blender's
    colour management (view transform + look) to PNG / JPEG."""
    s = bpy.context.scene
    h, w = arr.shape[:2]
    os.makedirs(os.path.dirname(path), exist_ok=True)
    img = bpy.data.images.new("save_tmp", w, h, alpha=True, float_buffer=True)
    img.pixels.foreach_set(np.ascontiguousarray(arr[::-1], dtype=np.float32).ravel())
    saved = (s.view_settings.view_transform, s.view_settings.look, s.view_settings.exposure,
             s.render.dither_intensity)
    s.view_settings.view_transform = view
    s.view_settings.look = look
    s.view_settings.exposure = exposure
    s.render.dither_intensity = dither
    st = s.render.image_settings
    st.file_format = fmt
    if fmt == "JPEG":
        st.color_mode = "RGB"
        st.quality = quality
    else:
        st.color_mode = "RGB" if rgb_only else "RGBA"
        st.color_depth = depth
        st.compression = 90
    img.save_render(path, scene=s)
    bpy.data.images.remove(img)
    (s.view_settings.view_transform, s.view_settings.look, s.view_settings.exposure,
     s.render.dither_intensity) = saved
    print("saved", path, "%dx%d" % (w, h))


# ----------------------------------------------------------------------------
# 2D SDF toolkit (negative inside).  Coordinates: x right, y up.
# ----------------------------------------------------------------------------

class Grid:
    """Sampling grid for SDF design.  X, Y are 2D arrays (row index = y)."""

    def __init__(self, n=1024, extent=1.3, cx=0.0, cy=0.0, ny=None, extent_y=None):
        self.n = n
        self.ny = ny or n
        ey = extent_y if extent_y is not None else extent * self.ny / n
        self.x0, self.y0 = cx - extent, cy - ey
        self.step = 2.0 * extent / (n - 1)
        xs = self.x0 + np.arange(n) * self.step
        ys = self.y0 + np.arange(self.ny) * self.step
        self.X, self.Y = np.meshgrid(xs, ys)


def _rot(X, Y, cx, cy, ang):
    if not ang:
        return X - cx, Y - cy
    c, s = math.cos(-ang), math.sin(-ang)
    dx, dy = X - cx, Y - cy
    return c * dx - s * dy, s * dx + c * dy


def sd_circle(g, cx, cy, r):
    return np.hypot(g.X - cx, g.Y - cy) - r


def sd_ellipse(g, cx, cy, rx, ry, ang=0.0):
    """Exact zero-set, approximate distance (fine for contouring/union)."""
    x, y = _rot(g.X, g.Y, cx, cy, ang)
    k = np.hypot(x / rx, y / ry)
    return (k - 1.0) * min(rx, ry)


def sd_box(g, cx, cy, hw, hh, r=0.0, ang=0.0):
    x, y = _rot(g.X, g.Y, cx, cy, ang)
    qx = np.abs(x) - (hw - r)
    qy = np.abs(y) - (hh - r)
    outside = np.hypot(np.maximum(qx, 0), np.maximum(qy, 0))
    inside = np.minimum(np.maximum(qx, qy), 0)
    return outside + inside - r


def sd_segment(g, ax, ay, bx, by, r):
    """Capsule (round-capped stroke) of radius r from a to b."""
    px, py = g.X - ax, g.Y - ay
    vx, vy = bx - ax, by - ay
    L2 = vx * vx + vy * vy
    h = np.clip((px * vx + py * vy) / L2, 0.0, 1.0) if L2 > 0 else 0.0
    return np.hypot(px - vx * h, py - vy * h) - r


def sd_bar(g, ax, ay, bx, by, r):
    """Flat-capped stroke (rectangle) of half-width r from a to b."""
    cx, cy = (ax + bx) / 2, (ay + by) / 2
    L = math.hypot(bx - ax, by - ay)
    ang = math.atan2(by - ay, bx - ax)
    return sd_box(g, cx, cy, L / 2, r, 0.0, ang)


def sd_polyline(g, pts, r, closed=False):
    d = None
    n = len(pts)
    segs = n if closed else n - 1
    for i in range(segs):
        a, b = pts[i], pts[(i + 1) % n]
        s = sd_segment(g, a[0], a[1], b[0], b[1], r)
        d = s if d is None else np.minimum(d, s)
    return d


def sd_polygon(g, pts):
    """Exact SDF of a simple polygon (list of (x, y))."""
    P = np.asarray(pts, dtype=np.float64)
    X, Y = g.X, g.Y
    d2 = np.full(X.shape, np.inf)
    sign = np.ones(X.shape)
    n = len(P)
    for i in range(n):
        vix, viy = P[i]
        vjx, vjy = P[i - 1]
        ex, ey = vjx - vix, vjy - viy
        wx, wy = X - vix, Y - viy
        L2 = ex * ex + ey * ey
        h = np.clip((wx * ex + wy * ey) / L2, 0, 1)
        dx, dy = wx - ex * h, wy - ey * h
        d2 = np.minimum(d2, dx * dx + dy * dy)
        c1 = Y >= viy
        c2 = Y < vjy
        c3 = ex * wy > ey * wx
        flip = (c1 & c2 & c3) | (~c1 & ~c2 & ~c3)
        sign = np.where(flip, -sign, sign)
    return sign * np.sqrt(d2)


def sd_arc(g, cx, cy, R, r, a0, a1, caps="round"):
    """Stroke of half-width r along a circular arc of radius R from angle a0 to a1
    (radians, counter-clockwise)."""
    dx, dy = g.X - cx, g.Y - cy
    ang = np.arctan2(dy, dx)
    span = (a1 - a0) % (2 * math.pi) or 2 * math.pi
    rel = (ang - a0) % (2 * math.pi)
    on = rel <= span
    ring = np.abs(np.hypot(dx, dy) - R) - r
    if caps == "round":
        p0 = (cx + R * math.cos(a0), cy + R * math.sin(a0))
        p1 = (cx + R * math.cos(a0 + span), cy + R * math.sin(a0 + span))
        e0 = np.hypot(g.X - p0[0], g.Y - p0[1]) - r
        e1 = np.hypot(g.X - p1[0], g.Y - p1[1]) - r
        return np.where(on, ring, np.minimum(e0, e1))
    # flat caps: intersect ring with the angular wedge
    mid = a0 + span / 2
    wedge = sd_wedge(g, cx, cy, mid, span / 2)
    return np.maximum(ring, wedge)


def sd_wedge(g, cx, cy, mid, half):
    """Infinite angular wedge centred on angle `mid` with half-angle `half`."""
    dx, dy = g.X - cx, g.Y - cy
    ang = np.arctan2(dy, dx) - mid
    ang = (ang + math.pi) % (2 * math.pi) - math.pi
    rr = np.hypot(dx, dy)
    # distance to the wedge boundary rays (approximate but sign-exact)
    return rr * np.sin(np.clip(np.abs(ang) - half, -math.pi / 2, math.pi / 2))


def star_points(cx, cy, n, r_out, r_in, rot=math.pi / 2):
    pts = []
    for i in range(2 * n):
        r = r_out if i % 2 == 0 else r_in
        a = rot + i * math.pi / n
        pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return pts


def regular_points(cx, cy, n, r, rot=math.pi / 2):
    return [(cx + r * math.cos(rot + i * 2 * math.pi / n), cy + r * math.sin(rot + i * 2 * math.pi / n))
            for i in range(n)]


def U(*ds):
    out = ds[0]
    for d in ds[1:]:
        out = np.minimum(out, d)
    return out


def I(*ds):
    out = ds[0]
    for d in ds[1:]:
        out = np.maximum(out, d)
    return out


def S(a, *bs, gap=0.0):
    """a minus each b (optionally widening the cut by `gap`)."""
    out = a
    for b in bs:
        out = np.maximum(out, -(b - gap))
    return out


def smooth_union(a, b, k):
    h = np.clip(0.5 + 0.5 * (b - a) / k, 0, 1)
    return b * (1 - h) + a * h - k * h * (1 - h)


def xform_points(pts, dx=0.0, dy=0.0, ang=0.0, sx=1.0, sy=None, cx=0.0, cy=0.0):
    sy = sx if sy is None else sy
    c, s = math.cos(ang), math.sin(ang)
    out = []
    for x, y in pts:
        x, y = (x - cx) * sx, (y - cy) * sy
        out.append((c * x - s * y + cx + dx, s * x + c * y + cy + dy))
    return out


# ----------------------------------------------------------------------------
# Marching squares -> loops -> Blender curve
# ----------------------------------------------------------------------------

_MS_TABLE = {
    1: [("b", "l")], 2: [("b", "r")], 3: [("l", "r")], 4: [("r", "t")],
    6: [("b", "t")], 7: [("l", "t")], 8: [("l", "t")], 9: [("b", "t")],
    11: [("r", "t")], 12: [("l", "r")], 13: [("b", "r")], 14: [("b", "l")],
}


def contours(F, g, level=0.0):
    """Closed iso-contours (inside = F < level) as a list of (N, 2) world-space arrays."""
    P = np.pad(np.asarray(F, dtype=np.float64) - level, 1, mode="constant", constant_values=1.0)
    ny, nx = P.shape
    ins = P < 0
    a, b, c, d = ins[:-1, :-1], ins[:-1, 1:], ins[1:, 1:], ins[1:, :-1]
    case = a * 1 + b * 2 + c * 4 + d * 8
    H = ny * nx
    J, Ii = np.nonzero((case != 0) & (case != 15))
    cs = case[J, Ii]
    centre = (P[:-1, :-1] + P[:-1, 1:] + P[1:, 1:] + P[1:, :-1])[J, Ii] * 0.25
    e_b = J * nx + Ii
    e_t = (J + 1) * nx + Ii
    e_l = H + J * nx + Ii
    e_r = H + J * nx + Ii + 1
    E = {"b": e_b, "t": e_t, "l": e_l, "r": e_r}
    s1, s2 = [], []
    for k, pairs in _MS_TABLE.items():
        m = cs == k
        if not m.any():
            continue
        for p, q in pairs:
            s1.append(E[p][m])
            s2.append(E[q][m])
    for k in (5, 10):
        m = cs == k
        if not m.any():
            continue
        cin = centre[m] < 0
        # centre inside: for case 5 (a,c in) cut off b and d; for 10 (b,d in) cut off a and c
        if k == 5:
            A = [("b", "r"), ("l", "t")]
            B = [("b", "l"), ("r", "t")]
        else:
            A = [("b", "l"), ("r", "t")]
            B = [("b", "r"), ("l", "t")]
        for (p, q), (p2, q2) in zip(A, B):
            s1.append(np.where(cin, E[p][m], E[p2][m]))
            s2.append(np.where(cin, E[q][m], E[q2][m]))
    if not s1:
        return []
    s1 = np.concatenate(s1)
    s2 = np.concatenate(s2)
    adj = defaultdict(list)
    for k in range(len(s1)):
        adj[int(s1[k])].append(k)
        adj[int(s2[k])].append(k)
    used = np.zeros(len(s1), dtype=bool)
    loops = []
    for k in range(len(s1)):
        if used[k]:
            continue
        used[k] = True
        start = int(s1[k])
        cur = int(s2[k])
        seg = k
        loop = [start]
        guard = 0
        while cur != start and guard < 10_000_000:
            guard += 1
            loop.append(cur)
            cand = adj[cur]
            nxt = cand[0] if cand[0] != seg else cand[1]
            used[nxt] = True
            cur = int(s2[nxt]) if int(s1[nxt]) == cur else int(s1[nxt])
            seg = nxt
        loops.append(np.array(loop, dtype=np.int64))
    out = []
    for L in loops:
        hmask = L < H
        e = np.where(hmask, L, L - H)
        j, i = e // nx, e % nx
        pts = np.zeros((len(L), 2))
        # horizontal edges: between (j,i) and (j,i+1)
        jh, ih = j[hmask], i[hmask]
        v0, v1 = P[jh, ih], P[jh, ih + 1]
        t = v0 / (v0 - v1)
        pts[hmask, 0] = ih + t
        pts[hmask, 1] = jh
        jv, iv = j[~hmask], i[~hmask]
        v0, v1 = P[jv, iv], P[jv + 1, iv]
        t = v0 / (v0 - v1)
        pts[~hmask, 0] = iv
        pts[~hmask, 1] = jv + t
        pts[:, 0] = g.x0 + (pts[:, 0] - 1) * g.step
        pts[:, 1] = g.y0 + (pts[:, 1] - 1) * g.step
        if len(pts) >= 3:
            out.append(pts)
    return out


def _rdp(pts, tol):
    """Douglas-Peucker for an open polyline (iterative)."""
    n = len(pts)
    keep = np.zeros(n, dtype=bool)
    keep[0] = keep[-1] = True
    stack = [(0, n - 1)]
    while stack:
        i0, i1 = stack.pop()
        if i1 <= i0 + 1:
            continue
        a, b = pts[i0], pts[i1]
        seg = pts[i0 + 1:i1]
        ab = b - a
        L = math.hypot(ab[0], ab[1])
        if L < 1e-12:
            dist = np.hypot(seg[:, 0] - a[0], seg[:, 1] - a[1])
        else:
            dist = np.abs(ab[0] * (seg[:, 1] - a[1]) - ab[1] * (seg[:, 0] - a[0])) / L
        k = int(np.argmax(dist))
        if dist[k] > tol:
            m = i0 + 1 + k
            keep[m] = True
            stack.append((i0, m))
            stack.append((m, i1))
    return pts[keep]


def simplify_loop(pts, tol):
    if len(pts) < 8:
        return pts
    d = np.hypot(pts[:, 0] - pts[0, 0], pts[:, 1] - pts[0, 1])
    far = int(np.argmax(d))
    a = _rdp(pts[:far + 1], tol)
    b = _rdp(np.vstack([pts[far:], pts[:1]]), tol)
    return np.vstack([a[:-1], b[:-1]])


def signed_area(p):
    x, y = p[:, 0], p[:, 1]
    return 0.5 * float(np.sum(x * np.roll(y, -1) - np.roll(x, -1) * y))


def point_in_poly(pt, poly):
    x, y = pt
    px, py = poly[:, 0], poly[:, 1]
    qx, qy = np.roll(px, -1), np.roll(py, -1)
    cond = (py > y) != (qy > y)
    xin = px + (y - py) * (qx - px) / np.where(qy - py == 0, 1e-12, qy - py)
    return bool(np.sum(cond & (x < xin)) % 2)


def orient_loops(loops):
    """Outer boundaries counter-clockwise, holes clockwise (by nesting depth)."""
    out = []
    for i, L in enumerate(loops):
        depth = sum(1 for j, M in enumerate(loops) if j != i and point_in_poly(L[0], M))
        ccw = signed_area(L) > 0
        want_ccw = depth % 2 == 0
        out.append(L if ccw == want_ccw else L[::-1].copy())
    return out


def sdf_to_loops(F, g, tol_px=0.25, min_area_px=4.0):
    loops = contours(F, g)
    res = []
    for L in loops:
        if abs(signed_area(L)) < min_area_px * g.step * g.step:
            continue
        res.append(simplify_loop(L, tol_px * g.step))
    return orient_loops(res)


def curve_from_loops(name, loops, extrude=0.06, bevel=0.03, bevel_res=4, offset=None,
                     material=None, link=True, z=0.0):
    cu = bpy.data.curves.new(name, "CURVE")
    cu.dimensions = "2D"
    cu.fill_mode = "BOTH"
    cu.extrude = extrude
    cu.bevel_depth = bevel
    cu.bevel_resolution = bevel_res
    cu.offset = -bevel if offset is None else offset
    cu.resolution_u = 1
    for L in loops:
        sp = cu.splines.new("POLY")
        sp.points.add(len(L) - 1)
        co = np.zeros((len(L), 4))
        co[:, :2] = L
        co[:, 2] = 0.0
        co[:, 3] = 1.0
        sp.points.foreach_set("co", co.ravel())
        sp.use_cyclic_u = True
    ob = bpy.data.objects.new(name, cu)
    ob.location.z = z
    if material is not None:
        cu.materials.append(material)
    if link:
        bpy.context.scene.collection.objects.link(ob)
    return ob


def loops_bbox(loops):
    allp = np.vstack(loops)
    return allp[:, 0].min(), allp[:, 1].min(), allp[:, 0].max(), allp[:, 1].max()


# ----------------------------------------------------------------------------
# Image post-processing (linear premultiplied float, row 0 = top)
# ----------------------------------------------------------------------------

def downsample(arr, f):
    h, w = arr.shape[:2]
    return arr[:h - h % f, :w - w % f].reshape(h // f, f, w // f, f, -1).mean(axis=(1, 3))


def _area_matrix(n_in, n_out):
    """(n_out, n_in) matrix doing exact area-average resampling."""
    scale = n_in / n_out
    M = np.zeros((n_out, n_in), dtype=np.float32)
    for o in range(n_out):
        a, b = o * scale, (o + 1) * scale
        i0, i1 = int(math.floor(a)), int(math.ceil(b))
        for i in range(i0, min(i1, n_in)):
            cov = min(b, i + 1) - max(a, i)
            if cov > 0:
                M[o, i] = cov / scale
    return M


def resize_area(arr, out_w, out_h):
    """High-quality downscale (box/area filter) of an HxWxC float image."""
    h, w = arr.shape[:2]
    My = _area_matrix(h, out_h)
    Mx = _area_matrix(w, out_w)
    out = np.einsum("oh,hwc->owc", My, arr.astype(np.float32))
    out = np.einsum("pw,owc->opc", Mx, out)
    return out


def _box_axis(a, r, axis):
    if r < 1:
        return a
    n = a.shape[axis]
    pad = [(0, 0)] * a.ndim
    pad[axis] = (r + 1, r)
    p = np.pad(a, pad, mode="constant")
    c = np.cumsum(p, axis=axis, dtype=np.float64)
    hi = np.take(c, np.arange(2 * r + 1, 2 * r + 1 + n), axis=axis)
    lo = np.take(c, np.arange(0, n), axis=axis)
    return ((hi - lo) / (2 * r + 1)).astype(np.float32)


def gaussian_blur(a, sigma):
    """Approximate gaussian blur (3 box passes) with zero (transparent) borders."""
    if sigma <= 0.3:
        return a.copy()
    r = max(1, int(round(math.sqrt(12 * sigma * sigma / 3 + 1) / 2 - 0.5)))
    out = a.astype(np.float32)
    for _ in range(3):
        out = _box_axis(out, r, 0)
        out = _box_axis(out, r, 1)
    return out


def luminance(rgb):
    return rgb[..., 0] * 0.2126 + rgb[..., 1] * 0.7152 + rgb[..., 2] * 0.0722


def bloom(rgb, threshold=1.0, knee=0.5, sigmas=(4, 12, 32, 80), weights=(0.5, 0.3, 0.2, 0.12), tints=None):
    """Multi-scale bloom of the bright parts of a linear RGB image. Returns the glow only.
    `tints` optionally colours each scale (e.g. warmer for the wide halo)."""
    L = luminance(rgb)
    soft = np.clip(L - threshold + knee, 0, 2 * knee)
    soft = soft * soft / (4 * knee + 1e-6)
    contrib = np.maximum(soft, L - threshold) / np.maximum(L, 1e-6)
    bright = rgb * contrib[..., None]
    glow = np.zeros_like(rgb, dtype=np.float32)
    for i, (s, w) in enumerate(zip(sigmas, weights)):
        b = gaussian_blur(bright, s)
        if tints is not None:
            t = np.asarray(tints[i], dtype=np.float32)
            lum_b = luminance(b)
            b = lum_b[..., None] * t / max(float(luminance(t)), 1e-6) * 0.5 + b * 0.5
        glow += w * b
    return glow


def add_glow_to_rgba(img, glow, alpha_gain=1.0):
    """Composite an additive glow into a transparent premultiplied image so it
    survives as RGBA: colour is added, alpha grows with glow brightness."""
    out = img.copy()
    out[..., :3] += glow
    ga = np.clip(np.max(glow, axis=-1) * alpha_gain, 0, 1)
    out[..., 3] = np.clip(out[..., 3] + ga * (1 - out[..., 3]), 0, 1)
    return out


def alpha_bbox(arr, thresh=1.0 / 255):
    a = arr[..., 3]
    ys, xs = np.nonzero(a > thresh)
    if len(xs) == 0:
        return 0, 0, arr.shape[1], arr.shape[0]
    return xs.min(), ys.min(), xs.max() + 1, ys.max() + 1


def over(fg, bg):
    """Premultiplied fg over premultiplied bg."""
    return fg + bg * (1 - fg[..., 3:4])


# ----------------------------------------------------------------------------
# Shader helpers
# ----------------------------------------------------------------------------

def new_material(name):
    m = bpy.data.materials.new(name)
    nt = m.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    out.location = (600, 0)
    return m, nt, out


def math_node(nt, op, a=None, b=None, c=None, clamp=False):
    """Math node with inputs given as numbers or sockets; returns the output socket."""
    n = nt.nodes.new("ShaderNodeMath")
    n.operation = op
    n.use_clamp = clamp
    for idx, v in enumerate((a, b, c)):
        if v is None:
            continue
        if isinstance(v, (int, float)):
            n.inputs[idx].default_value = v
        else:
            nt.links.new(v, n.inputs[idx])
    return n.outputs[0]


def emission_world(color=(0, 0, 0), strength=1.0):
    w = bpy.data.worlds.new("World")
    bpy.context.scene.world = w
    nt = w.node_tree
    bg = nt.nodes.get("Background") or nt.nodes.new("ShaderNodeBackground")
    bg.inputs[0].default_value = (*color, 1)
    bg.inputs[1].default_value = strength
    return w


# ----------------------------------------------------------------------------
# Extra SDF helpers (paths, rotated views, tapered strokes, arrowheads)
# ----------------------------------------------------------------------------

class View:
    """A rotated / translated view of a Grid: shapes built from a View in local
    coordinates appear rotated by `ang` (radians) and moved by (dx, dy) in the world."""

    def __init__(self, g, ang=0.0, dx=0.0, dy=0.0):
        c, s = math.cos(ang), math.sin(ang)
        X, Y = g.X - dx, g.Y - dy
        self.X = c * X + s * Y
        self.Y = -s * X + c * Y
        self.step = g.step


class Path:
    """Minimal SVG-like path builder that flattens to a dense polygon."""

    def __init__(self, x, y):
        self.p = [(x, y)]

    def L(self, x, y):
        self.p.append((x, y))
        return self

    def C(self, x1, y1, x2, y2, x, y, n=18):
        x0, y0 = self.p[-1]
        for i in range(1, n + 1):
            t = i / n
            m = 1 - t
            self.p.append((m ** 3 * x0 + 3 * m * m * t * x1 + 3 * m * t * t * x2 + t ** 3 * x,
                           m ** 3 * y0 + 3 * m * m * t * y1 + 3 * m * t * t * y2 + t ** 3 * y))
        return self

    def Q(self, x1, y1, x, y, n=14):
        x0, y0 = self.p[-1]
        for i in range(1, n + 1):
            t = i / n
            m = 1 - t
            self.p.append((m * m * x0 + 2 * m * t * x1 + t * t * x, m * m * y0 + 2 * m * t * y1 + t * t * y))
        return self

    def A(self, cx, cy, r, a0, a1, n=None):
        """Arc around (cx, cy) from a0 to a1 degrees (sign gives direction)."""
        n = n or max(6, int(abs(a1 - a0) / 6))
        for i in range(1, n + 1):
            a = math.radians(a0 + (a1 - a0) * i / n)
            self.p.append((cx + r * math.cos(a), cy + r * math.sin(a)))
        return self

    def pts(self):
        p = list(self.p)
        if len(p) > 2 and math.hypot(p[0][0] - p[-1][0], p[0][1] - p[-1][1]) < 1e-9:
            p.pop()
        return p


def sd_taper(g, ax, ay, bx, by, ra, rb):
    """Uneven capsule: radius ra at a, rb at b (Inigo Quilez)."""
    px, py = g.X - ax, g.Y - ay
    vx, vy = bx - ax, by - ay
    h = vx * vx + vy * vy
    qx = np.abs((px * vy - py * vx) / h)
    qy = (px * vx + py * vy) / h
    b = ra - rb
    cx, cy = math.sqrt(max(h - b * b, 1e-12)), b
    k = cx * qy - cy * qx
    m = cx * qx + cy * qy
    n = qx * qx + qy * qy
    d1 = np.sqrt(h * n) - ra
    d2 = np.sqrt(np.maximum(h * (n + 1.0 - 2.0 * qy), 0)) - rb
    return np.where(k < 0, d1, np.where(k > cx, d2, m - ra))


def inset_polygon(pts, r):
    """Move every edge of a simple polygon inwards by r (miter joins)."""
    P = np.asarray(pts, dtype=np.float64)
    if signed_area(P) < 0:
        P = P[::-1]
        flip = True
    else:
        flip = False
    n = len(P)
    out = []
    for i in range(n):
        p0, p1, p2 = P[i - 1], P[i], P[(i + 1) % n]
        e1 = p1 - p0
        e2 = p2 - p1
        n1 = np.array([-e1[1], e1[0]]) / (np.hypot(*e1) + 1e-12)
        n2 = np.array([-e2[1], e2[0]]) / (np.hypot(*e2) + 1e-12)
        k = 1.0 + float(np.dot(n1, n2))
        out.append(p1 + r * (n1 + n2) / max(k, 1e-6))
    out = np.array(out)
    return out[::-1] if flip else out


def sd_rpoly(g, pts, r):
    """Polygon with convex corners rounded by radius r."""
    if r <= 0:
        return sd_polygon(g, pts)
    return sd_polygon(g, inset_polygon(pts, r)) - r


def sd_ring(g, cx, cy, R, t):
    return np.abs(sd_circle(g, cx, cy, R)) - t


def sd_teardrop(g, cx, cy, r, tx, ty):
    """Circle of radius r at (cx, cy) with tangent lines meeting at the tip (tx, ty)."""
    D = math.hypot(tx - cx, ty - cy)
    ang = math.atan2(ty - cy, tx - cx)
    phi = math.acos(min(r / D, 0.999))
    p1 = (cx + r * math.cos(ang + phi), cy + r * math.sin(ang + phi))
    p2 = (cx + r * math.cos(ang - phi), cy + r * math.sin(ang - phi))
    return U(sd_circle(g, cx, cy, r), sd_polygon(g, [(tx, ty), p1, (cx, cy), p2]))


def sd_arrowhead(g, tx, ty, ang, length, half_w, r=0.0):
    """Triangle with its tip at (tx, ty) pointing along `ang` (radians)."""
    ca, sa = math.cos(ang), math.sin(ang)
    bx, by = tx - length * ca, ty - length * sa
    px, py = -sa, ca
    pts = [(tx, ty), (bx + px * half_w, by + py * half_w), (bx - px * half_w, by - py * half_w)]
    return sd_rpoly(g, pts, r)


def sd_halfplane(g, px, py, nx, ny):
    """Negative on the side the normal (nx, ny) points away from: {dot(p - p0, n) < 0}."""
    L = math.hypot(nx, ny)
    return ((g.X - px) * nx + (g.Y - py) * ny) / L


def load_png_premul(path):
    """Load an 8-bit PNG (sRGB, straight alpha) as linear premultiplied float."""
    a = load_image(path)
    a[..., :3] = srgb_to_linear(a[..., :3]).astype(np.float32) * a[..., 3:4]
    return a
