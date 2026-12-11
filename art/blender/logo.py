"""Thawline wordmark: chunky, slightly pixel-inspired extruded ice letters with a
molten crack of orange light running through them (the "thaw line").

The letters are designed on a unit grid (cap height 14) as unions of blocks with
stepped "pixel" notches, split by a stair-stepped crack, extruded + bevelled as
Blender curves and rendered in Cycles with a subsurface-scattering ice material.
A molten emitter sits inside the crack and a thin filament carries the line
across the gaps between letters.  Bloom is added in post so the glow survives
in the alpha channel.

Usage (from the repo root):
    blender -b --factory-startup -P art/blender/logo.py              # final
    blender -b --factory-startup -P art/blender/logo.py -- preview   # fast, low-res

Outputs:
    game/Assets/Thawline/Resources/UI/logo.png   (~2400 px wide RGBA, trimmed)
    site/assets/logo.png                         (copy)
"""
import math
import os
import shutil
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bpy  # noqa: E402
import numpy as np  # noqa: E402

from brandkit import (  # noqa: E402
    Grid, S, U, I, add_camera, alpha_bbox, bloom, add_glow_to_rgba, curve_from_loops, gaussian_blur,
    hex_rgb, look_at, math_node, new_material, render_to_array, repo_path, reset_scene, resize_area,
    save_image, script_args, sd_box, sd_polygon, sd_polyline, sd_taper, sdf_to_loops, setup_render, tmp_path,
)

OUT_GAME = os.path.join("game", "Assets", "Thawline", "Resources", "UI", "logo.png")
OUT_SITE = os.path.join("site", "assets", "logo.png")
TARGET_W = 2400
VIEW, LOOK, EXPOSURE = "AgX", "AgX - Medium High Contrast", 0.0

CAP = 14.0        # cap height (design units)
SW = 2.5          # stem width
NOTCH = 0.7       # pixel-step notch size at letter corners
TRACK = 2.5       # gap between letters (= one stem width, so every letter stays its own block)
BEVEL = 0.32      # bevel size (flat chamfer = faceted ice)
BEVEL_RES = 0
DEPTH = 0.85      # curve extrude (half depth)
LENS = 160.0      # long lens: the letters' side walls barely show, so they cannot fill the gaps
CRACK_W = 0.62    # width of the crack gap
TAIL = 3.6        # how far the glowing line runs past the first / last letter
WARM = (1.0, 0.46, 0.09)        # amber: the complement of the ice blue, so glow over ice stays golden
WARM_CORE = (1.0, 0.42, 0.06)

# Letters as unions of blocks (x0, y0, x1, y1) and polygons; notches are bitten out of the
# listed corners.  Stems are SW wide, bars 2.3 tall; counters stay >= 2.4 wide.
GLYPHS = {
    "T": dict(w=7.6, boxes=[(0, 11.7, 7.6, 14), (2.55, 0, 5.05, 11.7)],
              notches=[(0, 14), (7.6, 14)]),
    "H": dict(w=7.4, boxes=[(0, 0, 2.5, 14), (4.9, 0, 7.4, 14), (2.5, 6.9, 4.9, 9.2)],
              notches=[(0, 14), (7.4, 14), (0, 0), (7.4, 0)]),
    "A": dict(w=7.6, boxes=[(0, 0, 2.5, 12.4), (5.1, 0, 7.6, 12.4), (1.25, 11.7, 6.35, 14), (2.5, 6.0, 5.1, 8.3)],
              notches=[(0, 0), (7.6, 0)]),
    "W": dict(w=12.0, boxes=[(0, 0, 2.5, 14), (4.75, 0, 7.25, 9.0), (9.5, 0, 12.0, 14), (0, 0, 12.0, 2.3)],
              notches=[(0, 14), (12.0, 14), (0, 0), (12.0, 0)]),
    "L": dict(w=6.4, boxes=[(0, 0, 2.5, 14), (0, 0, 6.4, 2.3)],
              notches=[(0, 14), (0, 0), (6.4, 0)]),
    "I": dict(w=2.5, boxes=[(0, 0, 2.5, 14)],
              notches=[(0, 14), (2.5, 0)]),
    # a clean straight diagonal (the old stair-stepped one read as noise when small)
    "N": dict(w=8.4, boxes=[(0, 0, 2.5, 14), (5.9, 0, 8.4, 14)],
              polys=[[(0, 14), (2.2, 14), (8.4, 0), (6.2, 0)]],
              notches=[(0, 14), (8.4, 14), (0, 0), (8.4, 0)]),
    "E": dict(w=6.4, boxes=[(0, 0, 2.5, 14), (0, 0, 6.4, 2.3), (0, 5.85, 5.8, 8.15), (0, 11.7, 6.4, 14)],
              notches=[(0, 14), (0, 0), (6.4, 14), (6.4, 0)]),
}
WORD = "THAWLINE"


def layout():
    xs, x = [], 0.0
    for ch in WORD:
        xs.append(x)
        x += GLYPHS[ch]["w"] + TRACK
    return xs, x - TRACK


def crack_steps(total_w):
    """Stair-stepped crack: list of (x_start, y).  Hand-placed so it never runs
    along a crossbar (E's gap is y 2.4..5.9, A's crossbar starts at 6.2)."""
    pts = [(-3.0, 3.55), (1.6, 3.95), (5.2, 3.5), (9.4, 3.15), (12.6, 3.6), (17.2, 4.05), (21.0, 3.6),
           (25.8, 3.2), (30.1, 3.65), (34.6, 3.95), (37.8, 3.45), (42.2, 3.1), (46.0, 3.55), (50.8, 3.95),
           (54.6, 3.5), (58.8, 3.75)]
    return [(x * total_w / 62.0, 4.2 + (y - 3.55) * 1.1) for x, y in pts]


def crack_polyline(steps, x_end):
    pts = []
    for i, (x, y) in enumerate(steps):
        x_next = steps[i + 1][0] if i + 1 < len(steps) else x_end
        pts.append((x, y))
        pts.append((x_next, y))
    return pts


def crack_y(X, steps):
    xs = np.array([s[0] for s in steps])
    ys = np.array([s[1] for s in steps])
    idx = np.clip(np.searchsorted(xs, X, side="right") - 1, 0, len(xs) - 1)
    return ys[idx]


def letter_sdf(g, spec, x0):
    d = None
    for (a, b, c, e) in spec["boxes"]:
        box = sd_box(g, x0 + (a + c) / 2, (b + e) / 2, (c - a) / 2, (e - b) / 2)
        d = box if d is None else np.minimum(d, box)
    for poly in spec.get("polys", []):
        d = np.minimum(d, sd_polygon(g, [(x0 + px, py) for px, py in poly]))
    for (cx, cy) in spec["notches"]:
        d = np.maximum(d, -sd_box(g, x0 + cx, cy, NOTCH, NOTCH))
    return d


# ----------------------------------------------------------------------------
# Materials
# ----------------------------------------------------------------------------

def ice_material(crack_mean):
    m, nt, out = new_material("FrostIce")
    links = nt.links
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    links.new(geo.outputs["Position"], sep.inputs[0])
    nsep = nt.nodes.new("ShaderNodeSeparateXYZ")
    links.new(geo.outputs["Normal"], nsep.inputs[0])

    def mix_rgb(fac, a, b, blend="MIX"):
        n = nt.nodes.new("ShaderNodeMix")
        n.data_type = "RGBA"
        n.blend_type = blend
        for sock, v in ((n.inputs["Factor"], fac), (n.inputs[6], a), (n.inputs[7], b)):
            if isinstance(v, (int, float)):
                sock.default_value = v
            elif isinstance(v, tuple):
                sock.default_value = v
            else:
                links.new(v, sock)
        return n.outputs[2]

    # vertical colour gradient: icy teal-blue at the base -> near white at the cap line
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs["From Min"].default_value = -0.5
    mr.inputs["From Max"].default_value = CAP + 0.5
    links.new(sep.outputs["Y"], mr.inputs["Value"])
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    cr = ramp.color_ramp
    cr.interpolation = "EASE"
    cr.elements[0].position = 0.0
    cr.elements[0].color = (0.05, 0.26, 0.62, 1)
    cr.elements[1].position = 1.0
    cr.elements[1].color = (0.80, 0.94, 1.0, 1)
    e = cr.elements.new(0.6)
    e.color = (0.30, 0.66, 0.96, 1)
    links.new(mr.outputs["Result"], ramp.inputs["Fac"])
    col = ramp.outputs["Color"]
    # thawing ice right around the line turns clear (darker, no frost) so the warm light reads amber
    dy = math_node(nt, "ABSOLUTE", math_node(nt, "SUBTRACT", sep.outputs["Y"], crack_mean))
    near = math_node(nt, "EXPONENT", math_node(nt, "MULTIPLY", dy, -1.0 / 1.0))
    # internal fracture lines (voronoi edges), faint
    vor = nt.nodes.new("ShaderNodeTexVoronoi")
    vor.feature = "DISTANCE_TO_EDGE"
    vor.inputs["Scale"].default_value = 0.42
    vor.inputs["Randomness"].default_value = 1.0
    links.new(geo.outputs["Position"], vor.inputs["Vector"])
    crack_lines = math_node(nt, "SUBTRACT", 1.0, math_node(nt, "MULTIPLY", vor.outputs["Distance"], 34.0), clamp=True)
    col = mix_rgb(math_node(nt, "MULTIPLY", crack_lines, 0.2), col, (0.92, 0.98, 1.0, 1), "SCREEN")
    # frost speckle
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 2.4
    noise.inputs["Detail"].default_value = 10.0
    noise.inputs["Roughness"].default_value = 0.7
    links.new(geo.outputs["Position"], noise.inputs["Vector"])
    speck = math_node(nt, "MULTIPLY", math_node(nt, "SUBTRACT", noise.outputs["Fac"], 0.52, clamp=True), 0.6)
    col = mix_rgb(speck, col, (0.85, 0.95, 1.0, 1), "SCREEN")
    # frost settles on up-facing surfaces: top faces and top chamfers turn white
    up = math_node(nt, "POWER", math_node(nt, "MAXIMUM", nsep.outputs["Y"], 0.0), 1.5)
    thaw = math_node(nt, "SUBTRACT", 1.0, near, clamp=True)          # 0 at the thaw line -> 1 away from it
    col = mix_rgb(math_node(nt, "MULTIPLY", math_node(nt, "MULTIPLY", up, 0.85), thaw), col, (0.95, 0.99, 1.0, 1))
    # white rim at grazing angles
    lw = nt.nodes.new("ShaderNodeLayerWeight")
    lw.inputs["Blend"].default_value = 0.2
    col = mix_rgb(math_node(nt, "MULTIPLY", math_node(nt, "MULTIPLY", lw.outputs["Facing"], 0.6), thaw), col,
                  (0.92, 0.98, 1.0, 1))
    col = mix_rgb(math_node(nt, "MULTIPLY", near, 0.85), col, (0.08, 0.12, 0.24, 1))
    links.new(col, bsdf.inputs["Base Color"])
    bsdf.inputs["Subsurface Weight"].default_value = 0.75
    bsdf.inputs["Subsurface Radius"].default_value = (0.3, 0.6, 1.0)
    bsdf.inputs["Subsurface Scale"].default_value = 0.4
    bsdf.inputs["IOR"].default_value = 1.31
    rough = math_node(nt, "MULTIPLY_ADD", noise.outputs["Fac"], 0.3, 0.14)
    links.new(rough, bsdf.inputs["Roughness"])
    links.new(math_node(nt, "MULTIPLY", math_node(nt, "MULTIPLY_ADD", near, -0.85, 1.0), 0.8), bsdf.inputs["Coat Weight"])
    bsdf.inputs["Coat Roughness"].default_value = 0.04
    bsdf.inputs["Coat IOR"].default_value = 1.33
    # inner glow: warm light near the crack, faint cold glow elsewhere
    warm = math_node(nt, "EXPONENT", math_node(nt, "MULTIPLY", dy, -1.0 / 0.6))
    # additive (not mixed) so the warm -> cold transition never passes through purple
    warm_k = math_node(nt, "MULTIPLY", math_node(nt, "POWER", warm, 1.2), 2.4)
    warm_v = nt.nodes.new("ShaderNodeVectorMath")
    warm_v.operation = "SCALE"
    warm_v.inputs[0].default_value = WARM
    links.new(warm_k, warm_v.inputs["Scale"])
    emis = nt.nodes.new("ShaderNodeVectorMath")
    emis.operation = "ADD"
    links.new(warm_v.outputs[0], emis.inputs[0])
    emis.inputs[1].default_value = (0.004, 0.018, 0.05)
    links.new(emis.outputs[0], bsdf.inputs["Emission Color"])
    bsdf.inputs["Emission Strength"].default_value = 1.0
    links.new(bsdf.outputs[0], out.inputs["Surface"])
    return m


def emit_material(name, color, strength):
    m, nt, out = new_material(name)
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Color"].default_value = (*color, 1)
    em.inputs["Strength"].default_value = strength
    nt.links.new(em.outputs[0], out.inputs["Surface"])
    return m


def setup_world():
    w = bpy.data.worlds.new("LogoWorld")
    bpy.context.scene.world = w
    nt = w.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputWorld")
    bg = nt.nodes.new("ShaderNodeBackground")
    tc = nt.nodes.new("ShaderNodeTexCoord")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(tc.outputs["Generated"], sep.inputs[0])
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].color = (0.004, 0.006, 0.014, 1)
    ramp.color_ramp.elements[1].color = (0.16, 0.24, 0.36, 1)
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs["From Min"].default_value = -0.2
    mr.inputs["From Max"].default_value = 1.0
    nt.links.new(sep.outputs["Y"], mr.inputs["Value"])
    nt.links.new(mr.outputs["Result"], ramp.inputs["Fac"])
    nt.links.new(ramp.outputs["Color"], bg.inputs["Color"])
    bg.inputs["Strength"].default_value = 1.0
    nt.links.new(bg.outputs[0], out.inputs["Surface"])


def add_light(kind, name, loc, energy, color, size=1.0, target=None):
    L = bpy.data.lights.new(name, kind)
    L.energy = energy
    L.color = color
    if kind == "AREA":
        L.size = size
    elif kind == "POINT":
        L.shadow_soft_size = size
    ob = bpy.data.objects.new(name, L)
    bpy.context.scene.collection.objects.link(ob)
    ob.location = loc
    if target is not None:
        look_at(ob, target, up=(0, 1, 0))
    return ob


# ----------------------------------------------------------------------------
# Build + render
# ----------------------------------------------------------------------------

def build(preview=False):
    reset_scene()
    xs, total_w = layout()
    steps = crack_steps(total_w)
    crack_mean = float(np.mean([y for _, y in steps]))
    ice = ice_material(crack_mean)
    molten = emit_material("Molten", WARM_CORE, 9.0)
    fil_mat = emit_material("Filament", WARM_CORE, 7.0)
    res = 0.025 if preview else 0.016
    pieces = 0
    for ch, x0 in zip(WORD, xs):
        spec = GLYPHS[ch]
        ext = spec["w"] / 2 + 1.2
        n = int(2 * ext / res) + 1
        ny = int((CAP + 2.4) / res) + 1
        g = Grid(n=n, extent=ext, cx=x0 + spec["w"] / 2, cy=CAP / 2, ny=ny, extent_y=(CAP + 2.4) / 2)
        F = letter_sdf(g, spec, x0)
        band = sd_polyline(g, crack_polyline(steps, total_w + 3), CRACK_W / 2)
        yc = crack_y(g.X, steps)
        top = S(I(F, yc - g.Y), band)
        bot = S(I(F, g.Y - yc), band)
        for part, P in (("top", top), ("bot", bot)):
            loops = sdf_to_loops(P + BEVEL, g, tol_px=0.3)
            if loops:
                curve_from_loops("%s_%s_%d" % (ch, part, pieces), loops, extrude=DEPTH, bevel=BEVEL,
                                 bevel_res=BEVEL_RES, offset=0.0, material=ice)
                pieces += 1
        core = I(band + 0.07, F - 0.05)
        loops = sdf_to_loops(core, g, tol_px=0.3)
        if loops:
            curve_from_loops("%s_core" % ch, loops, extrude=DEPTH * 0.82, bevel=0.0, offset=0.0, material=molten)
        # lights inside the crack
        cx = x0 + spec["w"] / 2
        for lx in np.linspace(x0 + 0.8, x0 + spec["w"] - 0.8, max(1, int(spec["w"] / 3.2) + 1)):
            add_light("POINT", "crack_%s" % ch, (float(lx), float(crack_y(np.array([lx]), steps)[0]), 0.0),
                      130.0, WARM, size=0.15)
    # the thaw line: a thin filament running through the whole word, tapering out at both ends
    ext = total_w / 2 + 5.5
    n = int(2 * ext / res) + 1
    ny = int(4.0 / res) + 1
    g = Grid(n=n, extent=ext, cx=total_w / 2, cy=crack_mean, ny=ny, extent_y=2.0)
    line = sd_polyline(g, crack_polyline(steps, total_w + 3), 0.085)
    fade_l = sd_taper(g, 0.2, steps[0][1], -TAIL, steps[0][1], 0.085, 0.01)
    fade_r = sd_taper(g, total_w - 0.2, steps[-1][1], total_w + TAIL, steps[-1][1], 0.085, 0.01)
    line = U(I(line, -g.X, g.X - total_w), fade_l, fade_r)   # clip to the word, taper out past it
    loops = sdf_to_loops(line, g, tol_px=0.3)
    curve_from_loops("filament", loops, extrude=0.08, bevel=0.0, offset=0.0, material=fil_mat)
    setup_world()
    tgt = (total_w / 2, CAP / 2 - 0.3, 0.0)
    add_light("AREA", "key", (total_w * 0.2, CAP + 40, 38), 6500, (0.82, 0.92, 1.0), size=22, target=tgt)
    strip = add_light("AREA", "strip", (total_w * 0.5, CAP + 30, 14), 9000, (0.9, 0.96, 1.0), size=60, target=tgt)
    strip.data.shape = "RECTANGLE"
    strip.data.size_y = 5.0
    add_light("AREA", "rim", (total_w * 0.5, CAP + 22, -22), 26000, (0.55, 0.85, 1.0), size=30, target=tgt)
    add_light("AREA", "side", (-30, CAP + 6, 16), 5000, (0.6, 0.85, 1.0), size=14, target=tgt)
    add_light("AREA", "fill", (total_w * 0.5, -24, 36), 1200, (0.3, 0.45, 1.0), size=40, target=tgt)
    return total_w, crack_mean


def main():
    args = script_args()
    preview = "preview" in args
    total_w, crack_mean = build(preview)
    W = 1400 if preview else 2700
    H = int(W * 0.34)
    s = setup_render(W, H, engine="CYCLES", samples=48 if preview else 160, view="Standard")
    s.cycles.adaptive_threshold = 0.015
    s.cycles.denoiser = "OPENIMAGEDENOISE"
    s.cycles.max_bounces = 8
    s.cycles.diffuse_bounces = 3
    s.cycles.glossy_bounces = 4
    s.cycles.transmission_bounces = 6
    s.cycles.sample_clamp_indirect = 12.0
    s.cycles.use_adaptive_sampling = True
    s.render.filter_size = 1.2
    cam = add_camera(lens=LENS, clip_end=5000.0)
    visible_w = total_w + 2 * TAIL + 4.0
    dist = visible_w / 2 / (18.0 / LENS)
    pitch = math.radians(15.0)
    tgt = (total_w / 2, CAP / 2 - 0.2, 0.0)
    cam.location = (tgt[0], tgt[1] + dist * math.sin(pitch), dist * math.cos(pitch))
    look_at(cam, tgt, up=(0, 1, 0))
    cam.data.sensor_fit = "HORIZONTAL"
    cam.data.sensor_width = 36
    arr = render_to_array(tmp_path("logo", "logo_raw.exr"))
    post(arr, preview)


def add_shadow(img, scale, color="#070b18", opacity=0.5, blur=6.0, dy=5.0):
    """Soft navy shadow under the letters so the logo also reads on light backgrounds."""
    a = img[..., 3]
    sh = gaussian_blur(a[..., None], blur * scale)[..., 0]
    k = int(round(dy * scale))
    sh = np.roll(sh, k, axis=0)
    sh[:k] = 0
    sa = np.clip(sh * opacity, 0, 1)[..., None]
    col = np.array(hex_rgb(color), dtype=np.float32)
    shadow = np.concatenate([col * sa, sa], axis=-1)
    return img + shadow * (1 - img[..., 3:4])


def post(arr, preview):
    h, w = arr.shape[:2]
    rgb = arr[..., :3]
    scale = w / 3000.0
    glow = bloom(rgb, threshold=1.6, knee=0.8, sigmas=[s * scale for s in (4, 12, 32, 80)],
                 weights=(0.45, 0.34, 0.22, 0.12),
                 tints=[(1.0, 0.8, 0.55), (1.0, 0.55, 0.18), (1.0, 0.42, 0.1), (1.0, 0.36, 0.08)])
    out = add_glow_to_rgba(arr, glow * 0.8, alpha_gain=1.0)
    out = add_shadow(out, scale)
    # trim to the visible pixels with a little breathing room, then scale to the target width
    x0, y0, x1, y1 = alpha_bbox(out, thresh=3 / 255)
    pad = int(10 * scale)
    x0, y0 = max(0, x0 - pad), max(0, y0 - pad)
    x1, y1 = min(w, x1 + pad), min(h, y1 + pad)
    out = out[y0:y1, x0:x1]
    tw = 1200 if preview else TARGET_W
    th = int(round(out.shape[0] * tw / out.shape[1]))
    out = resize_area(out, tw, th)
    dst = tmp_path("logo", "logo_preview.png") if preview else repo_path(OUT_GAME)
    save_image(out, dst, view=VIEW, look=LOOK, exposure=EXPOSURE)
    if not preview:
        shutil.copyfile(dst, repo_path(OUT_SITE))
        print("copied to", repo_path(OUT_SITE))


if __name__ == "__main__":
    main()
