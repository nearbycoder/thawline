"""Thawline hero key art: a vast dark disc of ice voxels, tiered white -> cyan -> blue ->
indigo -> violet -> rose toward its heart (each tier one block higher, like terraces),
with a canyon melted into it.  Dozens of embers with light trails bounce around
inside the melt and light the ice warm, while a faint aurora hangs over the far rim.

Everything is procedural: the voxel field is a numpy occupancy grid (only blocks that
can be seen are instanced, via Geometry Nodes, each with its own colour attribute),
the cavern is an implicit blob carve, and the ember trails come from a small bounce
simulation on the same grid.  Rendered with Cycles at modest samples +
OpenImageDenoise; bloom, vignette and the og:image crop are done in numpy.

Usage (from the repo root):
    blender -b --factory-startup -P art/blender/keyart.py              # final
    blender -b --factory-startup -P art/blender/keyart.py -- preview   # 800x400 quick look
    blender -b --factory-startup -P art/blender/keyart.py -- mid       # 1200x600 check

Outputs:
    site/assets/hero.jpg   2400x1200
    site/assets/og.jpg     1200x630, with a darker, clean left third for a title
"""
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bpy  # noqa: E402
import numpy as np  # noqa: E402
from mathutils import Vector  # noqa: E402

from brandkit import (  # noqa: E402
    add_camera, bloom, hex_rgb, look_at, math_node, new_material, render_to_array, repo_path,
    reset_scene, resize_area, save_image, script_args, setup_render, tmp_path,
)

OUT_HERO = os.path.join("site", "assets", "hero.jpg")
OUT_OG = os.path.join("site", "assets", "og.jpg")
HERO_W, HERO_H = 2400, 1200
OG_W, OG_H = 1200, 630
VIEW, LOOK, EXPOSURE = "Khronos PBR Neutral", "None", -0.3   # keeps the embers orange (AgX turns them white)

SEED = 7
R = 160              # disc radius in voxels (1 voxel = 1 unit)
DEPTH = 14           # slab thickness below the local surface
ZTOP = 5             # embers stay within this many blocks above the surface
VOX = 0.94           # block edge: the gap shows as dark seams between the pixels
CHAMFER = 0.07

# tiers from the heart of the disc outwards: (radius fraction where the tier starts, colour);
# every tier inward sits one block higher than the one around it
TIERS = [
    (0.00, "#e0609e"),   # rose heart
    (0.10, "#8f52ea"),   # violet
    (0.22, "#4f4ade"),   # indigo
    (0.36, "#2f7fff"),   # blue
    (0.51, "#35a8ec"),   # cyan (azure-leaning: a green-leaning cyan reads teal in the dark)
    (0.67, "#a2d6ff"),   # pale cyan
    (0.83, "#dcecff"),   # white rim
]

# the melt: ellipsoid blobs (x, y, depth below the local surface, r_xy, r_z)
CRATER = [(30, -80, 3.5, 18.0, 10.5), (18, -72, 2.0, 10.5, 7.5), (43, -69, 2.5, 10.5, 7.5),
          (29, -95, 1.5, 10.5, 6.0)]
CANYON = ((26, -60), (30, -36), (7, -20))   # quadratic Bezier the melt canyon follows toward the heart
PITS = [(-50, -118, 1.0, 4.0, 3.5), (66, -40, 1.0, 4.5, 4.0), (-14, -62, 1.0, 3.5, 3.5)]

N_EMBERS = 42
WARM = (1.0, 0.45, 0.1)
AURORA = 0.32        # brightness of the aurora curtain
BLOCK_ALBEDO = 0.22
# faint self-glow per tier (heart -> rim): the deeper tiers glow a little more, so the
# field stays dark near the camera but its rings of colour still read
TIER_EMIT = [0.11, 0.09, 0.075, 0.06, 0.042, 0.026, 0.016]

CAM_LOC = (12.0, -152.0, 34.0)
CAM_PITCH = math.radians(19.0)
LENS = 24.0
FOG_START, FOG_LEN = 70.0, 230.0
FOG_COLOR = "#0d1835"


# ----------------------------------------------------------------------------
# Voxel field
# ----------------------------------------------------------------------------

def wave_noise(rng, X, Y, Z, n=6, scale=0.12):
    """Cheap smooth 3D noise in about [-1, 1]: a sum of random plane waves."""
    out = np.zeros(np.broadcast(X, Y, Z).shape, np.float32)
    for _ in range(n):
        k = rng.normal(size=3)
        k = k / np.linalg.norm(k) * scale * rng.uniform(0.6, 1.6)
        out += np.sin(k[0] * X + k[1] * Y + k[2] * Z + rng.uniform(0, 2 * np.pi))
    return out / math.sqrt(n / 2.0)


def melt_blobs():
    out = list(CRATER) + list(PITS)
    (x0, y0), (x1, y1), (x2, y2) = CANYON
    for t in np.linspace(0, 1, 22):
        x = (1 - t) ** 2 * x0 + 2 * (1 - t) * t * x1 + t * t * x2
        y = (1 - t) ** 2 * y0 + 2 * (1 - t) * t * y1 + t * t * y2
        out.append((x, y, 2.5 - 0.6 * t, 8.0 - 3.5 * t, 6.5 - 2.5 * t))
    return out


def dilate(mask, steps=1):
    """6-neighbourhood binary dilation."""
    m = mask.copy()
    for _ in range(steps):
        d = m.copy()
        d[1:] |= m[:-1]
        d[:-1] |= m[1:]
        d[:, 1:] |= m[:, :-1]
        d[:, :-1] |= m[:, 1:]
        d[:, :, 1:] |= m[:, :, :-1]
        d[:, :, :-1] |= m[:, :, 1:]
        m = d
    return m


class Field:
    def __init__(self, seed=SEED):
        rng = np.random.default_rng(seed)
        self.rng = rng
        n_t = len(TIERS)
        self.xs = np.arange(-R - 2, R + 3)
        self.zs = np.arange(-DEPTH, (n_t - 1) + ZTOP + 1)
        self.off = R + 2
        X2, Y2 = np.meshgrid(self.xs, self.xs, indexing="ij")
        rim = R + 2.0 * wave_noise(rng, X2, Y2, 0.0, scale=0.06)
        self.disc = (X2 ** 2 + Y2 ** 2) <= rim ** 2
        # tier per column: radius fraction with a wobbly boundary
        rfrac = np.sqrt(X2 ** 2 + Y2 ** 2) / R + 0.018 * wave_noise(rng, X2, Y2, 0.0, scale=0.09)
        starts = np.array([t[0] for t in TIERS])
        self.tier = np.clip(np.searchsorted(starts, rfrac, side="right") - 1, 0, n_t - 1)
        self.H = (n_t - 1) - self.tier                       # surface height: one block per tier
        X, Y, Z = np.meshgrid(self.xs, self.xs, self.zs, indexing="ij")
        depth = self.H[..., None] - Z                        # layers below the local surface
        # carve the melt (only evaluated near it)
        self.carved = np.zeros(X.shape, bool)
        bl = np.array(melt_blobs(), dtype=np.float32)
        x0, x1 = int(bl[:, 0].min() - bl[:, 3].max() - 3), int(bl[:, 0].max() + bl[:, 3].max() + 3)
        y0, y1 = int(bl[:, 1].min() - bl[:, 3].max() - 3), int(bl[:, 1].max() + bl[:, 3].max() + 3)
        sx = slice(x0 + self.off, x1 + self.off + 1)
        sy = slice(y0 + self.off, y1 + self.off + 1)
        Xs, Ys, Ds = X[sx, sy], Y[sx, sy], depth[sx, sy].astype(np.float32)
        f = np.full(Xs.shape, np.inf, np.float32)
        for (cx, cy, cd, rxy, rz) in bl:
            d = np.sqrt(((Xs - cx) ** 2 + (Ys - cy) ** 2) / rxy ** 2 + ((Ds - cd) / rz) ** 2)
            f = np.minimum(f, d)
        f += 0.16 * wave_noise(rng, Xs, Ys, Ds, scale=0.35)
        self.carved[sx, sy] = (f < 1.0) & (Ds >= 0) & (Ds < DEPTH - 2)   # never melt through the slab
        inside = self.disc[..., None] & (depth >= 0)
        self.solid = inside & ~self.carved & (depth < DEPTH)
        self.floor = inside & (depth >= DEPTH)
        self.X, self.Y, self.Z, self.depth = X, Y, Z, depth
        # where embers may fly: the melt and the air right above it
        foot = dilate(self.carved.any(axis=2)[..., None], 1)[..., 0]
        self.sim_solid = self.solid | self.floor | ~(foot[..., None] | self.carved) | (depth < -ZTOP)

    def visible_blocks(self, trails):
        """Blocks that can be seen: the surface (with the terrace risers), plus two shells
        around the melt (the inner one shrunk so it looks melted, the outer one fills in
        behind it).  Returns positions, scales and linear colours."""
        rng = self.rng
        open_air = ~(self.solid | self.floor) & (self.carved | (self.depth < 0)) & self.disc[..., None]
        exposed = self.solid & dilate(open_air, 1)
        near = dilate(self.carved, 2)
        keep = exposed | (self.solid & near)
        melt = self.solid & dilate(self.carved, 1)
        idx = np.nonzero(keep)
        pts = np.stack([self.X[idx], self.Y[idx], self.Z[idx]], axis=-1).astype(np.float32)
        n = len(pts)
        scale = np.ones(n, np.float32)
        m = melt[idx]
        scale[m] = rng.uniform(0.5, 0.88, m.sum())
        surface = self.depth[idx] == 0
        jit = surface & ~m & (rng.random(n) < 0.012)
        scale[jit] = rng.uniform(0.72, 0.9, jit.sum())
        gone = surface & ~near[idx] & (rng.random(n) < 0.006)      # a few pixels already missing
        scale[gone] = 0.0
        # colour: tier colour, darker with depth, per-block variation.  The surface colour
        # (albedo) is a pale version of the tier so warm ember light reads warm on it (a
        # saturated cyan lit orange turns green); the tier hue comes from a faint glow.
        tiers = self.tier[idx[0], idx[1]]
        pal = np.array([hex_rgb(c) for _, c in TIERS], np.float32)
        tint = pal[tiers]
        d = self.depth[idx].astype(np.float32)
        k = np.clip(1.0 - 0.07 * d, 0.3, 1.0) * rng.uniform(0.6, 1.25, n)
        col = (tint * 0.35 + 0.65 * np.array([0.76, 0.88, 1.0], np.float32)) * k[:, None]
        glow = tint * (np.array(TIER_EMIT, np.float32)[tiers] * np.clip(1.0 - 0.1 * d, 0.2, 1.0) * k)[:, None]
        # thawing: blocks near the embers' paths glow molten, a little all along the melt
        heat = np.zeros(n, np.float32)
        nearm = near[idx]
        if trails:
            from mathutils.kdtree import KDTree
            tp = np.concatenate([t[::2] for t in trails] + [np.array([t[-1] for t in trails])])
            kd = KDTree(len(tp))
            for i, q in enumerate(tp):
                kd.insert(tuple(q), i)
            kd.balance()
            for i in np.nonzero(nearm)[0]:
                _, _, dist = kd.find(tuple(pts[i]))
                heat[i] = math.exp(-dist / 2.2)
        heat = heat * rng.uniform(0.5, 1.0, n) * 0.55 + m * rng.uniform(0.0, 0.05, n)
        glow += np.array(WARM, np.float32)[None, :] * heat[:, None]
        # the surface is not a perfect floor: blocks sit a touch higher or lower
        pts[surface, 2] += rng.uniform(-0.07, 0.07, surface.sum()).astype(np.float32)
        one = np.ones((n, 1), np.float32)
        return pts, scale, np.concatenate([col, one], 1), np.concatenate([glow, one], 1)

    def solid_at(self, P):
        ix = np.rint(P[:, 0]).astype(int) + self.off
        iy = np.rint(P[:, 1]).astype(int) + self.off
        iz = np.rint(P[:, 2]).astype(int) - self.zs[0]
        n = len(self.xs)
        oob = (ix < 0) | (ix >= n) | (iy < 0) | (iy >= n) | (iz < 0) | (iz >= len(self.zs))
        res = np.ones(len(P), bool)
        ok = ~oob
        res[ok] = self.sim_solid[ix[ok], iy[ok], iz[ok]]
        return res


def simulate_embers(field, n=N_EMBERS, steps=360):
    """Bounce embers around the melt (axis-separated moves = clean voxel reflections,
    light gravity so they arc like the in-game embers).  Returns per-ember trails."""
    rng = field.rng
    cells = np.argwhere(field.carved & (field.depth >= 2))
    # most embers in the big crater, the rest strung along the canyon toward the heart
    cx, cy = CRATER[0][0], CRATER[0][1]
    cxs, cys = field.xs[cells[:, 0]], field.xs[cells[:, 1]]
    dist = np.hypot(cxs - cx, cys - cy)
    crater = np.nonzero(dist < 20)[0]
    canyon = np.nonzero((dist >= 24) & (cys > cy) & (np.abs(cxs - CANYON[1][0]) < 30))[0]
    n_canyon = n // 3
    pick = np.concatenate([cells[rng.choice(crater, n - n_canyon, replace=False)],
                           cells[rng.choice(canyon, n_canyon, replace=False)]])
    P = np.stack([field.xs[pick[:, 0]], field.xs[pick[:, 1]], field.zs[pick[:, 2]]], -1).astype(np.float64)
    d = rng.normal(size=(n, 3))
    d[:, 2] = np.abs(d[:, 2]) + 0.4
    d /= np.linalg.norm(d, axis=1, keepdims=True)
    V = d * rng.uniform(0.35, 0.65, (n, 1))
    g = 0.02
    hist = [P.copy()]
    for _ in range(steps):
        V[:, 2] -= g
        for a in range(3):
            Q = P.copy()
            Q[:, a] += V[:, a]
            hit = field.solid_at(Q)
            V[hit, a] *= -1.0
            P[~hit, a] = Q[~hit, a]
        hist.append(P.copy())
    H = np.stack(hist, 1)
    return [H[i, -int(rng.integers(12, 34)):] for i in range(n)]


# ----------------------------------------------------------------------------
# Materials
# ----------------------------------------------------------------------------

def voxel_material():
    m, nt, out = new_material("IceVoxel")
    links = nt.links
    at = nt.nodes.new("ShaderNodeAttribute")
    at.attribute_type = "INSTANCER"
    at.attribute_name = "vcol"
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    nsep = nt.nodes.new("ShaderNodeSeparateXYZ")
    links.new(geo.outputs["Normal"], nsep.inputs[0])
    topf = math_node(nt, "MULTIPLY_ADD", math_node(nt, "GREATER_THAN", nsep.outputs["Z"], 0.7), 0.35, 1.0)
    base = nt.nodes.new("ShaderNodeVectorMath")
    base.operation = "SCALE"
    links.new(at.outputs["Color"], base.inputs[0])
    links.new(topf, base.inputs["Scale"])
    dim = nt.nodes.new("ShaderNodeVectorMath")
    dim.operation = "SCALE"
    links.new(base.outputs[0], dim.inputs[0])
    dim.inputs["Scale"].default_value = BLOCK_ALBEDO
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    links.new(dim.outputs[0], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.3
    bsdf.inputs["IOR"].default_value = 1.31
    bsdf.inputs["Coat Weight"].default_value = 0.3
    bsdf.inputs["Coat Roughness"].default_value = 0.14
    ae = nt.nodes.new("ShaderNodeAttribute")
    ae.attribute_type = "INSTANCER"
    ae.attribute_name = "vglow"
    links.new(ae.outputs["Color"], bsdf.inputs["Emission Color"])
    bsdf.inputs["Emission Strength"].default_value = 1.0
    # distance fog toward the far rim
    cam = nt.nodes.new("ShaderNodeCameraData")
    fd = math_node(nt, "DIVIDE", math_node(nt, "MAXIMUM", math_node(nt, "SUBTRACT", cam.outputs["View Distance"],
                                                                       FOG_START), 0.0), -FOG_LEN)
    fog = math_node(nt, "SUBTRACT", 1.0, math_node(nt, "EXPONENT", fd))
    fe = nt.nodes.new("ShaderNodeEmission")
    fe.inputs["Color"].default_value = (*hex_rgb(FOG_COLOR), 1)
    mix = nt.nodes.new("ShaderNodeMixShader")
    links.new(fog, mix.inputs["Fac"])
    links.new(bsdf.outputs[0], mix.inputs[1])
    links.new(fe.outputs[0], mix.inputs[2])
    links.new(mix.outputs[0], out.inputs["Surface"])
    return m


def ember_material():
    m, nt, out = new_material("Ember")
    links = nt.links
    lw = nt.nodes.new("ShaderNodeLayerWeight")
    lw.inputs["Blend"].default_value = 0.45
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].color = (1.0, 0.86, 0.6, 1)
    ramp.color_ramp.elements[1].color = (1.0, 0.32, 0.04, 1)
    links.new(lw.outputs["Facing"], ramp.inputs["Fac"])
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Strength"].default_value = 14.0
    links.new(ramp.outputs["Color"], em.inputs["Color"])
    links.new(em.outputs[0], out.inputs["Surface"])
    m.cycles.emission_sampling = "NONE"          # the point lights do the lighting
    return m


def trail_material():
    """Glowing streak: hot amber at the ember, cooling to deep orange and fading out."""
    m, nt, out = new_material("Trail")
    links = nt.links
    at = nt.nodes.new("ShaderNodeAttribute")
    at.attribute_type = "GEOMETRY"
    at.attribute_name = "fade"
    f = at.outputs["Fac"]
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].color = (1.0, 0.3, 0.035, 1)
    ramp.color_ramp.elements[1].color = (1.0, 0.6, 0.2, 1)
    links.new(f, ramp.inputs["Fac"])
    em = nt.nodes.new("ShaderNodeEmission")
    links.new(ramp.outputs["Color"], em.inputs["Color"])
    links.new(math_node(nt, "MULTIPLY", math_node(nt, "POWER", f, 1.6), 14.0), em.inputs["Strength"])
    tr = nt.nodes.new("ShaderNodeBsdfTransparent")
    mix = nt.nodes.new("ShaderNodeMixShader")
    links.new(math_node(nt, "MULTIPLY", f, 1.6, clamp=True), mix.inputs["Fac"])
    links.new(tr.outputs[0], mix.inputs[1])
    links.new(em.outputs[0], mix.inputs[2])
    links.new(mix.outputs[0], out.inputs["Surface"])
    m.cycles.emission_sampling = "NONE"
    return m


def sky_world():
    """Near-black navy sky with a lighter horizon, a faint teal-to-violet aurora curtain
    over the far rim, and sparse stars."""
    w = bpy.data.worlds.new("Sky")
    bpy.context.scene.world = w
    nt = w.node_tree
    links = nt.links
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputWorld")
    bg = nt.nodes.new("ShaderNodeBackground")
    tc = nt.nodes.new("ShaderNodeTexCoord")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    links.new(tc.outputs["Generated"], sep.inputs[0])
    el = sep.outputs["Z"]
    gr = nt.nodes.new("ShaderNodeMapRange")
    gr.inputs["From Min"].default_value = -0.05
    gr.inputs["From Max"].default_value = 0.6
    links.new(el, gr.inputs["Value"])
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    cr = ramp.color_ramp
    cr.elements[0].color = (*hex_rgb("#1a2c5c"), 1)
    cr.elements[1].color = (*hex_rgb("#03050c"), 1)
    e = cr.elements.new(0.2)
    e.color = (*hex_rgb("#0b1532"), 1)
    links.new(gr.outputs["Result"], ramp.inputs["Fac"])
    # aurora: a wavy lower edge in azimuth, vertical rays, fading upward
    az = math_node(nt, "ARCTAN2", sep.outputs["X"], sep.outputs["Y"])
    wave = math_node(nt, "MULTIPLY_ADD", math_node(nt, "SINE", math_node(nt, "MULTIPLY_ADD", az, 2.6, 0.9)), 0.018, -0.05)
    n1 = nt.nodes.new("ShaderNodeTexNoise")
    n1.noise_dimensions = "1D"
    n1.inputs["Scale"].default_value = 2.5
    n1.inputs["Detail"].default_value = 3.0
    links.new(az, n1.inputs["W"])
    lower = math_node(nt, "ADD", wave, math_node(nt, "MULTIPLY", math_node(nt, "SUBTRACT", n1.outputs["Fac"], 0.5), 0.05))
    h = math_node(nt, "SUBTRACT", el, lower)
    edge = nt.nodes.new("ShaderNodeMapRange")
    edge.interpolation_type = "SMOOTHSTEP"
    edge.inputs["From Min"].default_value = -0.015
    edge.inputs["From Max"].default_value = 0.012
    links.new(h, edge.inputs["Value"])
    fade = math_node(nt, "EXPONENT", math_node(nt, "DIVIDE", math_node(nt, "MAXIMUM", h, 0.0), -0.07))
    rays = nt.nodes.new("ShaderNodeTexNoise")
    rays.noise_dimensions = "1D"
    rays.inputs["Scale"].default_value = 38.0
    rays.inputs["Detail"].default_value = 2.0
    links.new(az, rays.inputs["W"])
    rayk = math_node(nt, "MULTIPLY_ADD", rays.outputs["Fac"], 1.5, -0.2, clamp=True)
    span = nt.nodes.new("ShaderNodeMapRange")           # fade the curtain out toward the frame edges
    span.interpolation_type = "SMOOTHSTEP"
    span.inputs["From Min"].default_value = 0.7
    span.inputs["From Max"].default_value = 0.2
    links.new(math_node(nt, "ABSOLUTE", math_node(nt, "SUBTRACT", az, 0.32)), span.inputs["Value"])
    folds = nt.nodes.new("ShaderNodeTexNoise")          # brighter and dimmer folds along the ribbon
    folds.noise_dimensions = "1D"
    folds.inputs["Scale"].default_value = 3.5
    folds.inputs["Detail"].default_value = 1.0
    links.new(math_node(nt, "ADD", az, 7.0), folds.inputs["W"])
    foldk = math_node(nt, "MULTIPLY_ADD", folds.outputs["Fac"], 2.4, -0.7, clamp=True)
    curtain = math_node(nt, "MULTIPLY", math_node(nt, "MULTIPLY", edge.outputs["Result"], fade),
                        math_node(nt, "MULTIPLY", math_node(nt, "MULTIPLY", rayk, foldk), span.outputs["Result"]))
    cmix = nt.nodes.new("ShaderNodeMix")
    cmix.data_type = "RGBA"
    links.new(math_node(nt, "DIVIDE", math_node(nt, "MAXIMUM", h, 0.0), 0.11, clamp=True), cmix.inputs["Factor"])
    cmix.inputs[6].default_value = (0.12, 1.0, 0.68, 1)
    cmix.inputs[7].default_value = (0.5, 0.22, 1.0, 1)
    acol = nt.nodes.new("ShaderNodeVectorMath")
    acol.operation = "SCALE"
    links.new(cmix.outputs[2], acol.inputs[0])
    # seen directly and in reflections, but it does not light the field (green light on
    # the pale ice would turn it teal)
    lp = nt.nodes.new("ShaderNodeLightPath")
    seen = math_node(nt, "MAXIMUM", lp.outputs["Is Camera Ray"], lp.outputs["Is Glossy Ray"])
    links.new(math_node(nt, "MULTIPLY", math_node(nt, "MULTIPLY", curtain, AURORA), seen), acol.inputs["Scale"])
    # stars
    vor = nt.nodes.new("ShaderNodeTexVoronoi")
    vor.inputs["Scale"].default_value = 240.0
    links.new(tc.outputs["Generated"], vor.inputs["Vector"])
    vsep = nt.nodes.new("ShaderNodeSeparateColor")
    links.new(vor.outputs["Color"], vsep.inputs[0])
    dot = math_node(nt, "SUBTRACT", 1.0, math_node(nt, "DIVIDE", vor.outputs["Distance"], 0.1), clamp=True)
    sparse = math_node(nt, "GREATER_THAN", vsep.outputs["Red"], 0.9)
    above = math_node(nt, "MULTIPLY", math_node(nt, "SUBTRACT", el, 0.04), 10.0, clamp=True)
    star = math_node(nt, "MULTIPLY", math_node(nt, "MULTIPLY", dot, sparse),
                     math_node(nt, "MULTIPLY", above, math_node(nt, "MULTIPLY_ADD", vsep.outputs["Green"], 0.9, 0.15)))
    sk = nt.nodes.new("ShaderNodeVectorMath")
    sk.operation = "SCALE"
    sk.inputs[0].default_value = (0.75, 0.85, 1.0)
    links.new(star, sk.inputs["Scale"])
    add1 = nt.nodes.new("ShaderNodeVectorMath")
    add1.operation = "ADD"
    links.new(ramp.outputs["Color"], add1.inputs[0])
    links.new(acol.outputs[0], add1.inputs[1])
    add2 = nt.nodes.new("ShaderNodeVectorMath")
    add2.operation = "ADD"
    links.new(add1.outputs[0], add2.inputs[0])
    links.new(sk.outputs[0], add2.inputs[1])
    links.new(add2.outputs[0], bg.inputs["Color"])
    bg.inputs["Strength"].default_value = 1.0
    links.new(bg.outputs[0], out.inputs["Surface"])


# ----------------------------------------------------------------------------
# Geometry
# ----------------------------------------------------------------------------

def block_template(material):
    bpy.ops.mesh.primitive_cube_add(size=VOX, location=(0, 0, 0))
    ob = bpy.context.object
    ob.name = "block_template"
    mod = ob.modifiers.new("chamfer", "BEVEL")
    mod.width = CHAMFER
    mod.segments = 1
    ob.data.materials.append(material)
    ob.hide_render = True
    ob.hide_viewport = True
    return ob


def instance_blocks(name, pts, scales, colors, glows, template):
    me = bpy.data.meshes.new(name)
    me.vertices.add(len(pts))
    me.vertices.foreach_set("co", np.ascontiguousarray(pts, dtype=np.float32).ravel())
    a = me.attributes.new("vscale", "FLOAT", "POINT")
    a.data.foreach_set("value", np.ascontiguousarray(scales, dtype=np.float32))
    c = me.attributes.new("vcol", "FLOAT_COLOR", "POINT")
    c.data.foreach_set("color", np.ascontiguousarray(colors, dtype=np.float32).ravel())
    e = me.attributes.new("vglow", "FLOAT_COLOR", "POINT")
    e.data.foreach_set("color", np.ascontiguousarray(glows, dtype=np.float32).ravel())
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    ng = bpy.data.node_groups.new(name + "_gn", "GeometryNodeTree")
    ng.interface.new_socket("Geometry", in_out="INPUT", socket_type="NodeSocketGeometry")
    ng.interface.new_socket("Geometry", in_out="OUTPUT", socket_type="NodeSocketGeometry")
    gi = ng.nodes.new("NodeGroupInput")
    go = ng.nodes.new("NodeGroupOutput")
    iop = ng.nodes.new("GeometryNodeInstanceOnPoints")
    oi = ng.nodes.new("GeometryNodeObjectInfo")
    oi.inputs["Object"].default_value = template
    na = ng.nodes.new("GeometryNodeInputNamedAttribute")
    na.data_type = "FLOAT"
    na.inputs["Name"].default_value = "vscale"
    ng.links.new(gi.outputs[0], iop.inputs["Points"])
    ng.links.new(oi.outputs["Geometry"], iop.inputs["Instance"])
    ng.links.new(na.outputs["Attribute"], iop.inputs["Scale"])
    ng.links.new(iop.outputs["Instances"], go.inputs[0])
    ob.modifiers.new("blocks", "NODES").node_group = ng
    return ob


def trail_object(trails, radii, material):
    """Tapered tubes along the ember paths with a 0 (tail) .. 1 (head) 'fade' attribute."""
    K = 6
    verts, faces, fades = [], [], []
    ang = np.linspace(0, 2 * np.pi, K, endpoint=False)
    for pts, r0 in zip(trails, radii):
        n = len(pts)
        base = len(verts)
        for i in range(n):
            t = i / (n - 1)
            T = pts[min(i + 1, n - 1)] - pts[max(i - 1, 0)]
            T = T / (np.linalg.norm(T) + 1e-9)
            ref = np.array([0.0, 0.0, 1.0]) if abs(T[2]) < 0.9 else np.array([1.0, 0.0, 0.0])
            Nv = np.cross(T, ref)
            Nv /= np.linalg.norm(Nv) + 1e-9
            Bv = np.cross(T, Nv)
            r = r0 * (0.2 + 0.8 * t)
            for a in ang:
                verts.append(pts[i] + r * (math.cos(a) * Nv + math.sin(a) * Bv))
                fades.append(t)
        for i in range(n - 1):
            for k in range(K):
                a = base + i * K + k
                b = base + i * K + (k + 1) % K
                faces.append((a, b, b + K, a + K))
    me = bpy.data.meshes.new("trails")
    me.from_pydata([tuple(v) for v in verts], [], faces)
    attr = me.attributes.new("fade", "FLOAT", "POINT")
    attr.data.foreach_set("value", np.asarray(fades, np.float32))
    me.materials.append(material)
    for p in me.polygons:
        p.use_smooth = True
    ob = bpy.data.objects.new("trails", me)
    bpy.context.scene.collection.objects.link(ob)
    ob.visible_shadow = False
    return ob


def add_sun(name, direction_deg, elevation_deg, strength, color, angle_deg=2.0):
    L = bpy.data.lights.new(name, "SUN")
    L.energy = strength
    L.color = color
    L.angle = math.radians(angle_deg)
    ob = bpy.data.objects.new(name, L)
    bpy.context.scene.collection.objects.link(ob)
    az, el = math.radians(direction_deg), math.radians(elevation_deg)
    toward = Vector((math.sin(az) * math.cos(el), math.cos(az) * math.cos(el), math.sin(el)))  # toward the sun
    ob.location = toward * 100
    look_at(ob, (0, 0, 0))
    return ob


def build():
    reset_scene()
    field = Field()
    trails = simulate_embers(field)
    pts, scales, cols, glows = field.visible_blocks(trails)
    print("blocks:", len(pts))
    template = block_template(voxel_material())
    instance_blocks("ice_field", pts, scales, cols, glows, template)
    rng = field.rng
    radii = rng.uniform(0.45, 0.85, len(trails))
    trail_object(trails, radii * 0.5, trail_material())
    em = ember_material()
    for i, (tr, r) in enumerate(zip(trails, radii)):
        p = tuple(tr[-1])
        bpy.ops.mesh.primitive_uv_sphere_add(radius=float(r), location=p, segments=20, ring_count=12)
        ob = bpy.context.object
        ob.name = "ember%02d" % i
        ob.data.materials.append(em)
        bpy.ops.object.shade_smooth()
        ob.visible_shadow = False
        L = bpy.data.lights.new("ember_light%02d" % i, "POINT")
        L.energy = float(rng.uniform(3000, 8000))
        L.color = WARM
        L.shadow_soft_size = float(r)
        lo = bpy.data.objects.new("ember_light%02d" % i, L)
        bpy.context.scene.collection.objects.link(lo)
        lo.location = p
    # cold moonlight raking in from beyond the far rim (sheen on the block tops), and a
    # faint fill from behind the camera so the near terraces read
    add_sun("moon", 62.0, 8.0, 0.15, (0.55, 0.75, 1.0), angle_deg=6.0)
    add_sun("fill", 200.0, 25.0, 0.05, (0.45, 0.6, 1.0), angle_deg=10.0)
    sky_world()
    return field


def setup_camera():
    cam = add_camera(lens=LENS, clip_end=2000.0)
    cam.data.sensor_fit = "HORIZONTAL"
    cam.data.sensor_width = 36.0
    cam.location = CAM_LOC
    fwd = Vector((0.0, math.cos(CAM_PITCH), -math.sin(CAM_PITCH)))
    look_at(cam, Vector(CAM_LOC) + fwd * 100.0)
    return cam


def render(preview, mid=False):
    w, h = (1200, 600) if mid else (800, 400) if preview else (HERO_W, HERO_H)
    samples = 64 if mid else 32 if preview else 192
    s = setup_render(w, h, engine="CYCLES", transparent=False, samples=samples, view="Standard")
    s.cycles.denoiser = "OPENIMAGEDENOISE"
    s.cycles.use_adaptive_sampling = True
    s.cycles.adaptive_threshold = 0.02
    s.cycles.max_bounces = 4
    s.cycles.diffuse_bounces = 2
    s.cycles.glossy_bounces = 2
    s.cycles.transmission_bounces = 2
    s.cycles.transparent_max_bounces = 8
    s.cycles.volume_bounces = 0
    s.cycles.sample_clamp_indirect = 4.0
    s.cycles.caustics_reflective = False
    s.cycles.caustics_refractive = False
    setup_camera()
    return render_to_array(tmp_path("keyart", "keyart_raw.exr"))


# ----------------------------------------------------------------------------
# Post
# ----------------------------------------------------------------------------

def vignette(h, w, strength=0.42, cx=0.6, cy=0.55):
    ys, xs = np.mgrid[0:h, 0:w].astype(np.float32)
    dx = (xs / w - cx) * (w / h) * 0.5
    dy = ys / h - cy
    r2 = (dx * dx + dy * dy) / 0.5
    return np.clip(1.0 - strength * r2, 0.0, 1.0)[..., None]


def post(arr, preview):
    h, w = arr.shape[:2]
    k = w / HERO_W
    rgb = arr[..., :3]
    glow = bloom(rgb, threshold=1.1, knee=0.6, sigmas=[s * k for s in (3, 10, 30, 80)],
                 weights=(0.5, 0.36, 0.24, 0.16),
                 tints=[(1.0, 0.75, 0.45), (1.0, 0.55, 0.2), (1.0, 0.45, 0.14), (1.0, 0.4, 0.12)])
    rgb = (rgb + glow) * vignette(h, w)
    hero = np.concatenate([rgb, np.ones((h, w, 1), np.float32)], -1)
    dst = tmp_path("keyart", "hero_preview.jpg") if preview else repo_path(OUT_HERO)
    save_image(hero, dst, fmt="JPEG", view=VIEW, look=LOOK, exposure=EXPOSURE, quality=92)
    # og:image -- crop to 1.905:1 keeping the right side (the action), then darken the left third
    cw = int(round(h * OG_W / OG_H))
    og = hero[:, w - cw:]
    ow, oh = (OG_W // 2, OG_H // 2) if preview else (OG_W, OG_H)
    og = resize_area(og, ow, oh)
    xs = np.linspace(0.0, 1.0, ow, dtype=np.float32)
    t = np.clip((xs - 0.12) / 0.38, 0.0, 1.0)
    shade = 0.28 + 0.72 * (t * t * (3 - 2 * t))
    og[..., :3] *= shade[None, :, None]
    dst = tmp_path("keyart", "og_preview.jpg") if preview else repo_path(OUT_OG)
    save_image(og, dst, fmt="JPEG", view=VIEW, look=LOOK, exposure=EXPOSURE, quality=92)


def main():
    args = script_args()
    mid = "mid" in args                   # 1200x600 check render (written to the temp folder)
    preview = "preview" in args or mid
    build()
    arr = render(preview, mid)
    post(arr, preview)


if __name__ == "__main__":
    main()
