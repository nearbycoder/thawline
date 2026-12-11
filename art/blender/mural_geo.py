"""Procedural modelling + line-art capture helpers for the Thawline mural.

Runs inside Blender (5.x).  Everything is built from bmesh primitives; objects get
their final world matrix from a Python-side transform stack (``group``), so no
parenting is needed.  Two kinds of lines come out of a scene:

* Freestyle strokes (silhouettes, borders, creases, edge marks) captured as vector
  polylines from the Freestyle parameter editor via ``callbacks_modifiers_post``.
* "wires": thin features (ropes, rigging, poles, decorative strokes) declared as
  world-space polylines.  They are projected through the camera and hidden-line
  tested with ray casts against the scene geometry.

Both are written to one JSON file per scene, in render-pixel coordinates
(x right, y down).
"""

import json
import math
import os
import random

import bmesh
import bpy
from mathutils import Matrix, Vector

# --------------------------------------------------------------------------- state
_mstack = [Matrix.Identity(4)]
_wires = []          # list of lists of world-space Vectors
_count = [0]
_soft = [0]          # >0: new objects draw silhouettes/borders/marks only (no creases)


class soft:
    """Objects created inside this block skip crease lines (rounded rocks, snow...)."""

    def __enter__(self):
        _soft[0] += 1

    def __exit__(self, *exc):
        _soft[0] -= 1


def _soft_collection():
    c = bpy.data.collections.get("SOFT")
    if c is None:
        c = bpy.data.collections.new("SOFT")
        bpy.context.scene.collection.children.link(c)
    return c


def reset():
    """Empty the current scene and all orphan data blocks."""
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    for coll in (bpy.data.meshes, bpy.data.curves, bpy.data.cameras,
                 bpy.data.materials):
        for block in list(coll):
            if block.users == 0:
                coll.remove(block)
    del _mstack[1:]
    _wires.clear()
    _count[0] = 0
    _soft[0] = 0


def _rot(rot):
    """Rotation matrix from Euler degrees (XYZ)."""
    from mathutils import Euler
    return Euler([math.radians(a) for a in rot], 'XYZ').to_matrix().to_4x4()


def _scale(s):
    if isinstance(s, (int, float)):
        s = (s, s, s)
    m = Matrix.Identity(4)
    m[0][0], m[1][1], m[2][2] = s
    return m


def xform(loc=(0, 0, 0), rot=(0, 0, 0), scale=1.0):
    return Matrix.Translation(Vector(loc)) @ _rot(rot) @ _scale(scale)


class group:
    """Context manager pushing a transform onto the stack."""

    def __init__(self, loc=(0, 0, 0), rot=(0, 0, 0), scale=1.0):
        self.m = xform(loc, rot, scale)

    def __enter__(self):
        _mstack.append(_mstack[-1] @ self.m)
        return self

    def __exit__(self, *exc):
        _mstack.pop()


def current_matrix():
    return _mstack[-1].copy()


def to_world(p):
    return _mstack[-1] @ Vector(p)


# --------------------------------------------------------------------------- objects
def _mark_layer(bm):
    lay = bm.edges.layers.bool.get("freestyle_edge")
    if lay is None:
        lay = bm.edges.layers.bool.new("freestyle_edge")
    return lay


def finish(bm, name="obj", loc=(0, 0, 0), rot=(0, 0, 0), scale=1.0,
           smooth=False, sharp_angle=None):
    """Turn a bmesh into a scene object placed with the current transform."""
    _count[0] += 1
    if smooth:
        for f in bm.faces:
            f.smooth = True
    me = bpy.data.meshes.new(f"{name}{_count[0]}")
    bm.to_mesh(me)
    bm.free()
    if smooth and sharp_angle is not None:
        me.set_sharp_from_angle(angle=math.radians(sharp_angle))
    ob = bpy.data.objects.new(f"{name}{_count[0]}", me)
    if _soft[0]:
        _soft_collection().objects.link(ob)
    else:
        bpy.context.scene.collection.objects.link(ob)
    ob.matrix_world = _mstack[-1] @ xform(loc, rot, scale)
    return ob


def box(size=(1, 1, 1), loc=(0, 0, 0), rot=(0, 0, 0), anchor="bottom",
        name="box", bevel=0.0):
    """Axis aligned box; anchor 'bottom' puts its base at loc.z."""
    sx, sy, sz = size
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    off = 0.5 if anchor == "bottom" else 0.0
    for v in bm.verts:
        v.co = Vector((v.co.x * sx, v.co.y * sy, (v.co.z + off) * sz))
    if bevel > 0:
        bmesh.ops.bevel(bm, geom=list(bm.edges), offset=bevel, segments=1,
                        affect='EDGES', profile=0.5)
    return finish(bm, name, loc, rot)


def cyl(r=1.0, h=1.0, loc=(0, 0, 0), rot=(0, 0, 0), segs=32, r2=None,
        smooth=True, cap=True, anchor="bottom", name="cyl"):
    """Cylinder / frustum / cone (r2=0) along local Z."""
    bm = bmesh.new()
    r2 = r if r2 is None else r2
    bmesh.ops.create_cone(bm, cap_ends=cap, cap_tris=False, segments=segs,
                          radius1=r, radius2=max(r2, 1e-5), depth=h)
    if anchor == "bottom":
        for v in bm.verts:
            v.co.z += h / 2
    if r2 <= 1e-5:  # collapse apex ring
        top = [v for v in bm.verts if v.co.z > (h if anchor == "bottom" else h / 2) - 1e-6]
        if top:
            bmesh.ops.pointmerge(bm, verts=top, merge_co=top[0].co.copy())
    if r2 <= 1e-5:
        smooth = False  # smooth normals round off the apex in Freestyle silhouettes
    return finish(bm, name, loc, rot, smooth=smooth, sharp_angle=50 if smooth else None)


def cone(r=1.0, h=1.0, **kw):
    return cyl(r=r, h=h, r2=0.0, **kw)


def icicles(r, z, n=18, length=(0.18, 0.42), seed=0, a0=0.0, a1=360.0, name="ice"):
    """Fringe of hanging triangular icicles around a circle (local coords)."""
    R = random.Random(seed)
    verts, faces = [], []
    for i in range(n):
        t0 = math.radians(a0 + (a1 - a0) * i / n)
        t1 = math.radians(a0 + (a1 - a0) * (i + 1) / n)
        tm = (t0 + t1) / 2
        L = R.uniform(*length)
        k = len(verts)
        verts += [(r * math.cos(t0), r * math.sin(t0), z), (r * math.cos(t1), r * math.sin(t1), z),
                  (r * math.cos(tm), r * math.sin(tm), z - L)]
        faces.append((k, k + 1, k + 2))
    return mesh_from(verts, faces, name=name)


def sphere(r=1.0, loc=(0, 0, 0), rot=(0, 0, 0), scale=(1, 1, 1), segs=32,
           rings=16, name="sph"):
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=segs, v_segments=rings, radius=r)
    for v in bm.verts:
        v.co = Vector((v.co.x * scale[0], v.co.y * scale[1], v.co.z * scale[2]))
    return finish(bm, name, loc, rot, smooth=True)


def lathe(profile, segs=48, loc=(0, 0, 0), rot=(0, 0, 0), smooth=True,
          marks=(), sharp=None, name="lathe", scale=(1, 1, 1), phase=0.0, meridians=0,
          meridian_range=None):
    """Surface of revolution around local Z from [(r, z), ...] (bottom to top).

    ``marks``: profile indices whose rings get a Freestyle edge mark.
    ``sharp``: profile indices whose rings are shading-sharp (default: corners).
    Rings with r == 0 collapse to a single pole vertex.
    """
    bm = bmesh.new()
    lay = _mark_layer(bm)
    rings = []
    for (r, z) in profile:
        if r <= 1e-6:
            rings.append([bm.verts.new((0, 0, z))])
        else:
            ring = []
            for i in range(segs):
                a = 2 * math.pi * i / segs + phase
                ring.append(bm.verts.new((r * math.cos(a) * scale[0],
                                          r * math.sin(a) * scale[1], z * scale[2])))
            rings.append(ring)
    for k in range(len(rings) - 1):
        A, B = rings[k], rings[k + 1]
        if len(A) == 1 and len(B) == 1:
            continue
        for i in range(segs):
            j = (i + 1) % segs
            if len(A) == 1:
                bm.faces.new((A[0], B[i], B[j]))
            elif len(B) == 1:
                bm.faces.new((A[i], B[0], A[j])[::-1])
            else:
                bm.faces.new((A[i], A[j], B[j], B[i]))
    if len(rings[0]) > 1:
        bm.faces.new(list(reversed(rings[0])))
    if len(rings[-1]) > 1:
        bm.faces.new(rings[-1])
    bm.edges.ensure_lookup_table()
    for k in marks:
        ring = rings[k]
        if len(ring) > 1:
            for i in range(segs):
                e = bm.edges.get((ring[i], ring[(i + 1) % segs]))
                if e:
                    e[lay] = True
    if meridians:
        step = max(1, segs // meridians)
        k0, k1 = meridian_range or (0, len(rings) - 1)
        for i in range(0, segs, step):
            for k in range(k0, k1):
                A, B = rings[k], rings[k + 1]
                a = A[0] if len(A) == 1 else A[i]
                b = B[0] if len(B) == 1 else B[i]
                e = bm.edges.get((a, b))
                if e:
                    e[lay] = True
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return finish(bm, name, loc, rot, smooth=smooth, sharp_angle=40 if smooth else None)


def prism(poly, depth=0.1, loc=(0, 0, 0), rot=(0, 0, 0), name="prism",
          smooth=False, marks=False):
    """Polygon [(u, v), ...] in the local XZ plane extruded along local Y
    (centred on y = 0).  ``marks`` edge-marks the front outline."""
    bm = bmesh.new()
    lay = _mark_layer(bm)
    n = len(poly)
    f = [bm.verts.new((u, -depth / 2, v)) for (u, v) in poly]
    b = [bm.verts.new((u, depth / 2, v)) for (u, v) in poly]
    bm.faces.new(f)
    bm.faces.new(list(reversed(b)))
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((f[j], f[i], b[i], b[j]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    if marks:
        for i in range(n):
            e = bm.edges.get((f[i], f[(i + 1) % n]))
            if e:
                e[lay] = True
    return finish(bm, name, loc, rot, smooth=smooth)


def _frames(pts):
    """Parallel-transport frames along a polyline."""
    tans = []
    for i in range(len(pts)):
        a = pts[max(i - 1, 0)]
        b = pts[min(i + 1, len(pts) - 1)]
        t = (b - a)
        tans.append(t.normalized() if t.length > 1e-9 else Vector((0, 0, 1)))
    up = Vector((0, 0, 1)) if abs(tans[0].z) < 0.9 else Vector((1, 0, 0))
    n = tans[0].cross(up).normalized()
    frames = []
    for i, t in enumerate(tans):
        if i > 0:
            prev = tans[i - 1]
            axis = prev.cross(t)
            if axis.length > 1e-9:
                ang = prev.angle(t)
                n = Matrix.Rotation(ang, 3, axis.normalized()) @ n
        n = (n - t * n.dot(t)).normalized()
        frames.append((t, n, t.cross(n)))
    return frames


def tube(pts, radius=0.1, segs=12, cap=True, smooth=True, name="tube",
         flat=1.0):
    """Sweep a circle along a polyline. ``radius`` may be a list per point.
    ``flat`` squashes the cross-section along the binormal."""
    pts = [Vector(p) for p in pts]
    if not isinstance(radius, (list, tuple)):
        radius = [radius] * len(pts)
    bm = bmesh.new()
    rings = []
    for p, r, (t, n, b) in zip(pts, radius, _frames(pts)):
        ring = []
        for i in range(segs):
            a = 2 * math.pi * i / segs
            ring.append(bm.verts.new(p + (n * math.cos(a) + b * math.sin(a) * flat) * r))
        rings.append(ring)
    for k in range(len(rings) - 1):
        for i in range(segs):
            j = (i + 1) % segs
            bm.faces.new((rings[k][i], rings[k][j], rings[k + 1][j], rings[k + 1][i]))
    if cap:
        bm.faces.new(list(reversed(rings[0])))
        bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return finish(bm, name, smooth=smooth, sharp_angle=55 if smooth else None)


def loft(sections, cap=True, smooth=True, name="loft", sharp_angle=None,
         closed=True):
    """Skin a list of rings (lists of 3D points, equal counts)."""
    bm = bmesh.new()
    rings = [[bm.verts.new(Vector(p)) for p in sec] for sec in sections]
    n = len(rings[0])
    for k in range(len(rings) - 1):
        for i in range(n if closed else n - 1):
            j = (i + 1) % n
            bm.faces.new((rings[k][i], rings[k][j], rings[k + 1][j], rings[k + 1][i]))
    if cap and closed:
        bm.faces.new(list(reversed(rings[0])))
        bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return finish(bm, name, smooth=smooth, sharp_angle=sharp_angle)


def sheet(fn, nu=8, nv=4, name="sheet", smooth=True, marks_v=()):
    """Parametric open surface: fn(u, v) -> (x, y, z) with u, v in [0, 1].
    Its border edges become Freestyle borders.  ``marks_v`` lists u-indices
    whose iso-lines (constant u) get edge marks."""
    bm = bmesh.new()
    lay = _mark_layer(bm)
    grid = [[bm.verts.new(fn(i / nu, j / nv)) for j in range(nv + 1)] for i in range(nu + 1)]
    for i in range(nu):
        for j in range(nv):
            bm.faces.new((grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1]))
    for i in marks_v:
        for j in range(nv):
            e = bm.edges.get((grid[i][j], grid[i][j + 1]))
            if e:
                e[lay] = True
    return finish(bm, name, smooth=smooth)


def mesh_from(verts, faces, name="mesh", smooth=False, marks=(), sharp_angle=None,
              loc=(0, 0, 0), rot=(0, 0, 0)):
    """Generic mesh from vertex / face index lists.  ``marks`` = [(i, j), ...]."""
    bm = bmesh.new()
    lay = _mark_layer(bm)
    vv = [bm.verts.new(Vector(v)) for v in verts]
    for f in faces:
        try:
            bm.faces.new([vv[i] for i in f])
        except ValueError:
            pass
    bm.edges.ensure_lookup_table()
    for (i, j) in marks:
        e = bm.edges.get((vv[i], vv[j]))
        if e:
            e[lay] = True
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return finish(bm, name, loc, rot, smooth=smooth, sharp_angle=sharp_angle)


def union(objs, name="union", solver="EXACT"):
    """Boolean-union several mesh objects into one (so intersections become
    real edges that Freestyle can see as creases)."""
    objs = [o for o in objs if o is not None]
    if len(objs) == 1:
        return objs[0]
    bpy.context.view_layer.update()
    base = objs[0]
    coll = bpy.data.collections.new(name + "_ops")
    for o in objs[1:]:
        coll.objects.link(o)
    mod = base.modifiers.new("u", 'BOOLEAN')
    mod.operation = 'UNION'
    mod.solver = solver
    mod.operand_type = 'COLLECTION'
    mod.collection = coll
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(base.evaluated_get(dg))
    base.modifiers.remove(mod)
    old = base.data
    base.data = me
    if old.users == 0:
        bpy.data.meshes.remove(old)
    for o in objs[1:]:
        bpy.data.objects.remove(o, do_unlink=True)
    bpy.data.collections.remove(coll)
    return base


# --------------------------------------------------------------------------- wires
def wire(pts, closed=False):
    """Declare a thin line (local coords of the current group)."""
    w = [to_world(p) for p in pts]
    if closed:
        w.append(w[0])
    _wires.append(w)


def wire_arc(center, radius, a0, a1, n=24, plane="XZ"):
    cx, cy, cz = center
    pts = []
    for i in range(n + 1):
        a = math.radians(a0 + (a1 - a0) * i / n)
        if plane == "XZ":
            pts.append((cx + radius * math.cos(a), cy, cz + radius * math.sin(a)))
        elif plane == "XY":
            pts.append((cx + radius * math.cos(a), cy + radius * math.sin(a), cz))
        else:
            pts.append((cx, cy + radius * math.cos(a), cz + radius * math.sin(a)))
    wire(pts)


def catenary(a, b, sag=0.2, n=16):
    a, b = Vector(a), Vector(b)
    pts = []
    for i in range(n + 1):
        t = i / n
        p = a.lerp(b, t)
        p.z -= sag * 4 * t * (1 - t)
        pts.append(p)
    return pts


# --------------------------------------------------------------------------- utils
def bezier(p0, p1, p2, p3, n=16):
    p0, p1, p2, p3 = map(Vector, (p0, p1, p2, p3))
    out = []
    for i in range(n + 1):
        t = i / n
        u = 1 - t
        out.append(p0 * u * u * u + p1 * 3 * u * u * t + p2 * 3 * u * t * t + p3 * t * t * t)
    return out


def arch_poly(w, h, n=12, y0=0.0):
    """Round-topped doorway outline: width w, total height h (h >= w/2)."""
    r = w / 2
    pts = [(-r, y0), (r, y0), (r, y0 + h - r)]
    for i in range(1, n):
        a = math.pi * i / n
        pts.append((r * math.cos(a), y0 + h - r + r * math.sin(a)))
    pts.append((-r, y0 + h - r))
    return pts


def star_poly(r_out, r_in, n=5, rot=90.0):
    pts = []
    for i in range(2 * n):
        r = r_out if i % 2 == 0 else r_in
        a = math.radians(rot + 180.0 * i / n)
        pts.append((r * math.cos(a), r * math.sin(a)))
    return pts


def rng(seed):
    return random.Random(seed)


# --------------------------------------------------------------------------- render
_STROKES = []
_HOOKED = [False]


def _install_capture():
    if _HOOKED[0]:
        return
    import parameter_editor
    from freestyle.functions import GetShapeF1D
    from freestyle.types import StrokeShader

    shape_of = GetShapeF1D()

    class _Capture(StrokeShader):
        def shade(self, stroke):
            try:
                names = sorted({s.name for s in shape_of(stroke)})
            except Exception:  # pragma: no cover - debug info only
                names = []
            _STROKES.append(([(v.point.x, v.point.y) for v in stroke], names))

    def _post(scene, layer, lineset):
        return [_Capture()]

    parameter_editor.callbacks_modifiers_post.append(_post)
    _HOOKED[0] = True


def _camera_axes(az, el):
    """Unit vector from target towards the camera, and camera rotation."""
    a, e = math.radians(az), math.radians(el)
    p = Vector((math.sin(a) * math.cos(e), -math.cos(a) * math.cos(e), math.sin(e)))
    q = (-p).to_track_quat('-Z', 'Y')
    return p, q


def _all_points():
    import numpy as np
    chunks = []
    for ob in bpy.context.scene.objects:
        if ob.type != 'MESH' or len(ob.data.vertices) == 0:
            continue
        co = np.empty(len(ob.data.vertices) * 3, dtype=np.float64)
        ob.data.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3)
        m = np.array(ob.matrix_world)
        chunks.append(co @ m[:3, :3].T + m[:3, 3])
    for w in _wires:
        chunks.append(np.array([tuple(p) for p in w]))
    return np.concatenate(chunks, axis=0)


def render_lines(out_json, az=0.0, el=10.0, ppu=40.0, margin=10, crease=125.0,
                 png=None, sampling=1.5, frame=None):
    """Frame an orthographic camera around the scene, render Freestyle lines,
    capture the strokes + wires and write them to ``out_json``.

    ``ppu``  pixels per world unit (sets the final pixel scale of the art).
    ``frame`` optional (umin, umax, vmin, vmax) in camera units to override auto framing.
    """
    import numpy as np
    scn = bpy.context.scene
    bpy.context.view_layer.update()
    p, q = _camera_axes(az, el)
    R = q.to_matrix()
    xa, ya = R.col[0], R.col[1]
    pts = _all_points()
    u = pts @ np.array(xa)
    v = pts @ np.array(ya)
    if frame is None:
        umin, umax, vmin, vmax = u.min(), u.max(), v.min(), v.max()
    else:
        umin, umax, vmin, vmax = frame
    W = int(math.ceil((umax - umin) * ppu)) + 2 * margin
    H = int(math.ceil((vmax - vmin) * ppu)) + 2 * margin
    uc = (umin + umax) / 2
    vc = (vmin + vmax) / 2
    dist = float(np.abs(pts).max()) * 4 + 50
    centre = xa * uc + ya * vc

    cam_data = bpy.data.cameras.new("cam")
    cam_data.type = 'ORTHO'
    cam_data.ortho_scale = max(W, H) / ppu
    cam_data.clip_start = 0.01
    cam_data.clip_end = dist * 2
    cam = bpy.data.objects.new("cam", cam_data)
    scn.collection.objects.link(cam)
    cam.location = centre + p * dist
    cam.rotation_mode = 'QUATERNION'
    cam.rotation_quaternion = q
    scn.camera = cam

    scn.render.engine = 'BLENDER_EEVEE'
    scn.eevee.taa_render_samples = 1
    scn.render.resolution_x = W
    scn.render.resolution_y = H
    scn.render.resolution_percentage = 100
    scn.render.film_transparent = True
    scn.render.use_freestyle = True
    scn.render.line_thickness_mode = 'ABSOLUTE'
    scn.render.line_thickness = 1.0
    vl = scn.view_layers[0]
    fs = vl.freestyle_settings
    fs.mode = 'EDITOR'
    fs.crease_angle = math.radians(crease)
    fs.use_smoothness = True
    fs.use_culling = True
    softc = _soft_collection()
    while len(fs.linesets) < 2:
        fs.linesets.new("soft")
    for i, ls in enumerate(fs.linesets[:2]):
        ls.show_render = True
        ls.select_by_visibility = True
        ls.visibility = 'VISIBLE'
        ls.select_by_edge_types = True
        ls.select_silhouette = True
        ls.select_border = True
        ls.select_crease = (i == 0)
        ls.select_edge_mark = True
        ls.select_contour = False
        ls.select_external_contour = False
        ls.select_material_boundary = False
        ls.select_by_collection = True
        ls.collection = softc
        ls.collection_negation = 'EXCLUSIVE' if i == 0 else 'INCLUSIVE'
        sty = ls.linestyle
        if i == 1 and sty is fs.linesets[0].linestyle:
            sty = ls.linestyle = bpy.data.linestyles.new("soft")
        sty.color = (0, 0, 0)
        sty.thickness = 1.0
        sty.chaining = 'PLAIN'
        if not any(gm.type == 'SAMPLING' for gm in sty.geometry_modifiers):
            sty.geometry_modifiers.new("Sampling", 'SAMPLING')
        for gm in sty.geometry_modifiers:
            if gm.type == 'SAMPLING':
                gm.sampling = sampling

    _install_capture()
    _STROKES.clear()
    scn.render.filepath = png or os.path.join(os.path.dirname(out_json), "_last.png")
    bpy.ops.render.render(write_still=bool(png))

    strokes, owners = [], []
    for s, names in _STROKES:
        if len(s) < 2:
            continue
        flat = []
        for (x, y) in s:
            flat += [round(x, 2), round(H - y, 2)]
        strokes.append(flat)
        owners.append(",".join(names))

    wires = _project_wires(scn, cam, p, W, H)
    data = {"width": W, "height": H, "ppu": ppu, "az": az, "el": el,
            "strokes": strokes, "owners": owners, "wires": wires}
    with open(out_json, "w") as fh:
        json.dump(data, fh, separators=(",", ":"))
    return data


def _project_wires(scn, cam, p, W, H, eps=0.03):
    from bpy_extras.object_utils import world_to_camera_view
    dg = bpy.context.evaluated_depsgraph_get()
    d = -p
    out = []
    scale_px = max(W, H) / cam.data.ortho_scale
    for w in _wires:
        # densify to ~0.7 px spacing
        dense = []
        for a, b in zip(w[:-1], w[1:]):
            n = max(1, int(math.ceil((b - a).length * scale_px / 0.7)))
            for i in range(n):
                dense.append(a.lerp(b, i / n))
        dense.append(w[-1])
        run = []
        for pt in dense:
            origin = pt - d * 1000.0
            hit = scn.ray_cast(dg, origin, d, distance=1000.0 - eps)[0]
            if not hit:
                c = world_to_camera_view(scn, cam, pt)
                run += [round(c.x * W, 2), round((1 - c.y) * H, 2)]
            else:
                if len(run) >= 4:
                    out.append(run)
                run = []
        if len(run) >= 4:
            out.append(run)
    return out


# --------------------------------------------------------------------------- organic
def rock(size=(1, 1, 1), loc=(0, 0, 0), rot=(0, 0, 0), seed=0, n=11,
         flat_bottom=-0.25, jitter=0.22, name="rock", smooth=False, cut=None):
    """Faceted boulder: convex hull of jittered points on an ellipsoid."""
    R = random.Random(seed)
    bm = bmesh.new()
    for i in range(n):
        v = Vector((R.gauss(0, 1), R.gauss(0, 1), R.gauss(0, 1))).normalized()
        k = 1 + R.uniform(-jitter, jitter)
        bm.verts.new((v.x * size[0] * k, v.y * size[1] * k,
                      max(v.z, flat_bottom) * size[2] * k))
    res = bmesh.ops.convex_hull(bm, input=list(bm.verts))
    junk = list(dict.fromkeys(g for g in res.get("geom_interior", []) + res.get("geom_unused", [])
                              if isinstance(g, bmesh.types.BMVert) and g.is_valid))
    if junk:
        bmesh.ops.delete(bm, geom=junk, context='VERTS')
    bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(4), verts=list(bm.verts),
                             edges=list(bm.edges))
    if cut is not None:   # slice off everything below world height ``cut`` (open waterline)
        bmesh.ops.bisect_plane(bm, geom=list(bm.verts) + list(bm.edges) + list(bm.faces),
                               plane_co=(0, 0, cut - loc[2]), plane_no=(0, 0, 1), clear_inner=True)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return finish(bm, name, loc, rot, smooth=smooth)


def ship_hull(length=10.0, beam=1.6, depth=1.4, sheer=0.35, stations=16, pts=9,
              name="hull", marks_k=()):
    """Open-topped hull surface along local X (bow at +X), deck edge at z~0.
    Returns the object; its open top border draws the gunwales."""
    secs = []
    for i in range(stations + 1):
        t = i / stations                      # 0 stern .. 1 bow
        x = -length / 2 + t * length
        b = beam * (0.78 + 0.22 * math.sin(t * math.pi * 0.9)) if t < 0.62 else \
            beam * max(0.04, math.cos((t - 0.62) / 0.38 * math.pi / 2)) ** 0.8
        d = depth * (0.85 + 0.15 * math.sin(t * math.pi))
        zt = sheer * ((2 * t - 1) ** 2) + (0.25 if t < 0.12 else 0.0)
        sec = []
        for k in range(pts):
            th = -math.pi / 2 + math.pi * k / (pts - 1)
            s, c = math.sin(th), math.cos(th)
            y = b * (abs(s) ** 0.75) * (1 if s >= 0 else -1)
            z = zt - d * (abs(c) ** 1.3)
            sec.append((x, y, z))
        secs.append(sec)
    bm = bmesh.new()
    rings = [[bm.verts.new(Vector(p)) for p in sec] for sec in secs]
    for k in range(len(rings) - 1):
        for i in range(pts - 1):
            bm.faces.new((rings[k][i], rings[k][i + 1], rings[k + 1][i + 1], rings[k + 1][i]))
    bm.faces.new(rings[0])               # transom
    lay = _mark_layer(bm)
    for k in marks_k:
        for i in range(len(rings) - 1):
            e = bm.edges.get((rings[i][k], rings[i + 1][k]))
            if e:
                e[lay] = True
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return finish(bm, name, smooth=True, sharp_angle=60)


def contact_line(ob, z=0.0, lift=0.02, min_len=0.1):
    """Intersection of an object with the horizontal plane at world height z,
    added as wires (Freestyle has no intersection lines)."""
    bpy.context.view_layer.update()
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.transform(ob.matrix_world)
    res = bmesh.ops.bisect_plane(bm, geom=list(bm.verts) + list(bm.edges) + list(bm.faces),
                                 plane_co=(0, 0, z), plane_no=(0, 0, 1), dist=1e-5)
    cut = [e for e in res["geom_cut"] if isinstance(e, bmesh.types.BMEdge)]
    adj = {}
    for e in cut:
        a, b = e.verts
        adj.setdefault(a, []).append(b)
        adj.setdefault(b, []).append(a)
    seen = set()
    for start in list(adj):
        if start in seen:
            continue
        # walk from an endpoint if there is one
        ends = [v for v in adj if len(adj[v]) == 1 and v not in seen]
        cur = start if not ends else ends[0]
        if cur in seen:
            continue
        line = [cur]
        seen.add(cur)
        prev = None
        while True:
            nxt = [v for v in adj[cur] if v is not prev and v not in seen]
            if not nxt:
                # close loops
                if prev is not None and line[0] in adj[cur] and len(line) > 2:
                    line.append(line[0])
                break
            prev, cur = cur, nxt[0]
            seen.add(cur)
            line.append(cur)
        pts = [Vector((v.co.x, v.co.y, z + lift)) for v in line]
        L = sum((b - a).length for a, b in zip(pts[:-1], pts[1:]))
        if L >= min_len:
            _wires.append(pts)
    bm.free()


def crescent_poly(r1=1.0, c2=(-0.45, 0.2), r2=0.9, n=60):
    """Outline of disc(0, r1) minus disc(c2, r2), as a list of (u, v)."""
    cx, cy = c2
    outer = []
    for i in range(n * 2):
        a = 2 * math.pi * i / (n * 2)
        x, y = r1 * math.cos(a), r1 * math.sin(a)
        outer.append(((x - cx) ** 2 + (y - cy) ** 2 > r2 * r2, (x, y)))
    # rotate list so it starts at the first outside point after an inside point
    k = next(i for i in range(len(outer)) if outer[i][0] and not outer[i - 1][0])
    outer = outer[k:] + outer[:k]
    arc_o = [p for ok, p in outer if ok]
    inner = []
    for i in range(n * 2):
        a = 2 * math.pi * i / (n * 2)
        x, y = cx + r2 * math.cos(a), cy + r2 * math.sin(a)
        inner.append((x * x + y * y < r1 * r1, (x, y)))
    k = next(i for i in range(len(inner)) if inner[i][0] and not inner[i - 1][0])
    inner = inner[k:] + inner[:k]
    arc_i = [p for ok, p in inner if ok]
    return arc_o + list(reversed(arc_i))


def torus(R=1.0, r=0.2, loc=(0, 0, 0), rot=(0, 0, 0), segs=40, rsegs=12, name="torus",
          scale=(1, 1, 1)):
    verts, faces = [], []
    for i in range(segs):
        a = 2 * math.pi * i / segs
        for j in range(rsegs):
            b = 2 * math.pi * j / rsegs
            rr = R + r * math.cos(b)
            verts.append((rr * math.cos(a) * scale[0], rr * math.sin(a) * scale[1], r * math.sin(b) * scale[2]))
    for i in range(segs):
        for j in range(rsegs):
            a = i * rsegs + j
            b = ((i + 1) % segs) * rsegs + j
            c = ((i + 1) % segs) * rsegs + (j + 1) % rsegs
            d = i * rsegs + (j + 1) % rsegs
            faces.append((a, b, c, d))
    return mesh_from(verts, faces, name=name, smooth=True, loc=loc, rot=rot)
