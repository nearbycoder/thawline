"""Thawline app icon: a glowing ember core inside a chunky faceted ice cube, with a
few blocky ice "pixels" breaking off one corner, on a deep navy radial background.

Rendered in Cycles (glass + scattering volume so the core's light blooms inside the
ice).  The subject is rendered on transparent, tone-mapped with Khronos PBR Neutral
(AgX turns the ember peach), then composited over an exact-colour radial gradient so
the corners are #070b18.

Usage (from the repo root):
    blender -b --factory-startup -P art/blender/appicon.py              # final
    blender -b --factory-startup -P art/blender/appicon.py -- preview   # fast

Outputs:
    art/appicon/icon_1024.png       1024x1024, fully opaque (no rounded corners)
    art/appicon/icon_fg_1024.png    same subject on transparent, inside the inner 66 %
                                    safe zone (Android adaptive-icon foreground)
    game/Assets/Thawline/Resources/UI/appicon.png   (copy of icon_1024.png)
"""
import math
import os
import shutil
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bpy  # noqa: E402
import numpy as np  # noqa: E402
from mathutils import Vector  # noqa: E402

from brandkit import (  # noqa: E402
    add_camera, add_glow_to_rgba, alpha_bbox, bloom, hex_rgb, linear_to_srgb, load_image, look_at, math_node,
    new_material, over, render_to_array, repo_path, reset_scene, resize_area, save_image, script_args,
    setup_render, srgb_to_linear, tmp_path,
)

OUT_ICON = os.path.join("art", "appicon", "icon_1024.png")
OUT_FG = os.path.join("art", "appicon", "icon_fg_1024.png")
OUT_GAME = os.path.join("game", "Assets", "Thawline", "Resources", "UI", "appicon.png")

BG_EDGE = "#070b18"      # corners of the opaque icon
BG_CENTER = "#17306a"    # midnight blue behind the cube
ADAPTIVE_BG = "#0b1530"  # flat colour for the Android adaptive-icon background layer
SIZE = 1024
SAFE = 0.66              # adaptive icon safe zone (fraction of the canvas)

WARM = (1.0, 0.44, 0.08)
ICE_TINT = (0.88, 0.95, 1.0)     # glass colour per interface crossing (kept pale so the
                                 # orange core is not muddied; the blue comes from the backdrop)
ICE_IOR = 1.03                   # far below real ice (1.31) so the core reads as one ember
                                 # instead of a refracted copy per face; the reflections come
                                 # from a clear coat with a realistic IOR instead
ICE_ROUGH = (0.02, 0.1)          # roughness = min + noise * range
CORE_RADIUS = 0.36
HAZE_RADIUS = 1.1                # warm scattering haze around the core
HAZE_DENSITY = 2.4
FROST_EDGE = 0.65                # frosted chamfers
FROST_TOP = 0.15                 # light frost on the top face
FROST_RIM = 0.55                 # patchy frost creeping in from the face edges
RIM_WIDTH = 0.34
BACKDROP_STRENGTH = 0.8
CORE_EMISSION = 2.5
CORE_LIGHT = 55.0

# camera: 3/4 view from the front-right (turned a little toward the +X face so the
# nearest vertical edge does not split the core), ~28 degrees above the horizon
CAM_AZ, CAM_EL = math.radians(35.0), math.radians(28.0)
CAM_DIR = Vector((math.cos(CAM_EL) * math.cos(CAM_AZ), -math.cos(CAM_EL) * math.sin(CAM_AZ), math.sin(CAM_EL)))
SCR_X = Vector((0.0, 0.0, 1.0)).cross(CAM_DIR).normalized()
SCR_Y = CAM_DIR.cross(SCR_X)
CAM_DIST = 9.5
FILL = 0.8            # the cube + pixels group spans this fraction of the frame
VIEW = ("Khronos PBR Neutral", "None")   # keeps the ember a saturated orange (AgX turns it peach)

# blocky pixels breaking off the bitten corner: screen-space (u, v) relative to the
# cube centre, depth w toward the camera, edge length, rotation (degrees)
SHARDS = [
    (1.30, 0.98, 0.45, 0.34, (12, 18, 9)),      # still half inside the bite
    (1.86, 1.36, 0.35, 0.25, (-20, 8, 30)),
    (1.36, 1.52, 0.65, 0.20, (35, -12, 14)),
    (2.12, 0.98, 0.60, 0.15, (8, 40, -22)),
    (1.74, 1.78, 0.45, 0.12, (-30, 25, 40)),
]


# studio area lights: name, location, watts, colour, size
LIGHTS = [
    ("key", (-4.5, -3.0, 6.5), 700, (0.6, 0.82, 1.0), 4.0),
    ("top", (-4.4, 4.4, 4.5), 900, (0.55, 0.8, 1.0), 5.0),     # reflected by the top face
    ("rim", (3.5, 5.0, 4.0), 900, (0.35, 0.65, 1.0), 3.0),
]


def screen_point(u, v, w=0.0):
    return SCR_X * u + SCR_Y * v + CAM_DIR * w


def set_visibility(ob, camera=True, diffuse=True, glossy=True, transmission=True, volume=True, shadow=True):
    ob.visible_camera = camera
    ob.visible_diffuse = diffuse
    ob.visible_glossy = glossy
    ob.visible_transmission = transmission
    ob.visible_volume_scatter = volume
    ob.visible_shadow = shadow


# ----------------------------------------------------------------------------
# Materials
# ----------------------------------------------------------------------------

def ice_material(name="IceCube", density=0.06):
    """Frosted glass shell + a lightly scattering, blue-absorbing interior volume."""
    m, nt, out = new_material(name)
    links = nt.links
    tc = nt.nodes.new("ShaderNodeTexCoord")
    # chamfer mask from the object-space normal: flat faces have one dominant axis
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    links.new(tc.outputs["Normal"], sep.inputs[0])
    ax = math_node(nt, "MAXIMUM", math_node(nt, "ABSOLUTE", sep.outputs["X"]),
                   math_node(nt, "MAXIMUM", math_node(nt, "ABSOLUTE", sep.outputs["Y"]),
                             math_node(nt, "ABSOLUTE", sep.outputs["Z"])))
    chamfer = math_node(nt, "SUBTRACT", 1.0, math_node(nt, "MULTIPLY", math_node(nt, "SUBTRACT", ax, 0.9), 12.0),
                        clamp=True)
    top = math_node(nt, "MULTIPLY", math_node(nt, "SUBTRACT", sep.outputs["Z"], 0.7), 3.3, clamp=True)
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 5.0
    noise.inputs["Detail"].default_value = 8.0
    links.new(tc.outputs["Object"], noise.inputs["Vector"])
    glass = nt.nodes.new("ShaderNodeBsdfPrincipled")
    glass.inputs["Base Color"].default_value = (*ICE_TINT, 1)
    glass.inputs["Transmission Weight"].default_value = 1.0
    glass.inputs["IOR"].default_value = ICE_IOR
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    # coat only on the outside: inside it would mirror the core into every face
    links.new(math_node(nt, "SUBTRACT", 1.0, geo.outputs["Backfacing"]), glass.inputs["Coat Weight"])
    glass.inputs["Coat IOR"].default_value = 1.45
    glass.inputs["Coat Roughness"].default_value = 0.04
    links.new(math_node(nt, "MULTIPLY_ADD", noise.outputs["Fac"], ICE_ROUGH[1], ICE_ROUGH[0]), glass.inputs["Roughness"])
    bump = nt.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.12
    bump.inputs["Distance"].default_value = 0.05
    links.new(noise.outputs["Fac"], bump.inputs["Height"])
    links.new(bump.outputs["Normal"], glass.inputs["Normal"])
    frost = nt.nodes.new("ShaderNodeBsdfPrincipled")
    frost.inputs["Base Color"].default_value = (0.78, 0.92, 1.0, 1)
    frost.inputs["Roughness"].default_value = 0.4
    frost.inputs["Subsurface Weight"].default_value = 0.7
    frost.inputs["Subsurface Radius"].default_value = (0.1, 0.22, 0.4)
    frost.inputs["Subsurface Scale"].default_value = 0.1
    # patchy frost creeping in from the edges of every face: distance to the nearest
    # edge is 1 - (middle of |x|, |y|, |z|) on the faces of the 2-unit cube
    sp = nt.nodes.new("ShaderNodeSeparateXYZ")
    links.new(tc.outputs["Object"], sp.inputs[0])
    a = [math_node(nt, "ABSOLUTE", sp.outputs[c]) for c in ("X", "Y", "Z")]
    mx = math_node(nt, "MAXIMUM", a[0], math_node(nt, "MAXIMUM", a[1], a[2]))
    mn = math_node(nt, "MINIMUM", a[0], math_node(nt, "MINIMUM", a[1], a[2]))
    mid = math_node(nt, "SUBTRACT", math_node(nt, "ADD", a[0], math_node(nt, "ADD", a[1], a[2])),
                    math_node(nt, "ADD", mx, mn))
    near_edge = math_node(nt, "SUBTRACT", 1.0, math_node(nt, "DIVIDE", math_node(nt, "SUBTRACT", 1.0, mid), RIM_WIDTH),
                          clamp=True)
    patch = nt.nodes.new("ShaderNodeTexNoise")
    patch.inputs["Scale"].default_value = 3.2
    patch.inputs["Detail"].default_value = 6.0
    patch.inputs["Roughness"].default_value = 0.6
    links.new(tc.outputs["Object"], patch.inputs["Vector"])
    rim = math_node(nt, "MULTIPLY", math_node(nt, "POWER", near_edge, 1.6),
                    math_node(nt, "MULTIPLY_ADD", patch.outputs["Fac"], 1.4, -0.2, clamp=True))
    mix = nt.nodes.new("ShaderNodeMixShader")
    links.new(math_node(nt, "MAXIMUM", math_node(nt, "MULTIPLY", chamfer, FROST_EDGE),
                        math_node(nt, "MAXIMUM", math_node(nt, "MULTIPLY", top, FROST_TOP),
                                  math_node(nt, "MULTIPLY", rim, FROST_RIM))), mix.inputs["Fac"])
    links.new(glass.outputs[0], mix.inputs[1])
    links.new(frost.outputs[0], mix.inputs[2])
    links.new(mix.outputs[0], out.inputs["Surface"])
    vol = nt.nodes.new("ShaderNodeVolumePrincipled")
    vol.inputs["Color"].default_value = (0.92, 0.95, 1.0, 1)
    sph = nt.nodes.new("ShaderNodeTexGradient")
    sph.gradient_type = "SPHERICAL"
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Location"].default_value = (0.0, 0.0, 0.05)
    mp.inputs["Scale"].default_value = (1.0 / HAZE_RADIUS,) * 3
    links.new(tc.outputs["Object"], mp.inputs["Vector"])
    links.new(mp.outputs[0], sph.inputs["Vector"])
    haze = math_node(nt, "MULTIPLY", sph.outputs["Fac"], sph.outputs["Fac"])
    links.new(math_node(nt, "MULTIPLY_ADD", haze, HAZE_DENSITY, density), vol.inputs["Density"])
    vol.inputs["Anisotropy"].default_value = 0.35
    vol.inputs["Absorption Color"].default_value = (0.42, 0.74, 1.0, 1)
    links.new(vol.outputs[0], out.inputs["Volume"])
    return m


def backdrop_material():
    """Cool gradient that is only seen *through* the ice (refraction), never directly:
    it is what makes the cube read as luminous blue ice instead of grey glass."""
    m, nt, out = new_material("IceBackdrop")
    links = nt.links
    tc = nt.nodes.new("ShaderNodeTexCoord")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    links.new(tc.outputs["Object"], sep.inputs[0])
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs["From Min"].default_value = -2.6
    mr.inputs["From Max"].default_value = 2.6
    links.new(sep.outputs["Y"], mr.inputs["Value"])
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    cr = ramp.color_ramp
    cr.elements[0].position = 0.0
    cr.elements[0].color = (0.008, 0.025, 0.12, 1)
    cr.elements[1].position = 1.0
    cr.elements[1].color = (0.16, 0.55, 1.0, 1)
    e = cr.elements.new(0.5)
    e.color = (0.025, 0.12, 0.45, 1)
    links.new(mr.outputs[0], ramp.inputs["Fac"])
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Strength"].default_value = BACKDROP_STRENGTH
    links.new(ramp.outputs["Color"], em.inputs["Color"])
    links.new(em.outputs[0], out.inputs["Surface"])
    return m


def frost_material():
    """Solid frosted ice for the small breaking-off pixels (reads well when tiny)."""
    m, nt, out = new_material("FrostPixel")
    b = nt.nodes.new("ShaderNodeBsdfPrincipled")
    b.inputs["Base Color"].default_value = (0.42, 0.74, 1.0, 1)
    b.inputs["Subsurface Weight"].default_value = 1.0
    b.inputs["Subsurface Radius"].default_value = (0.2, 0.4, 0.8)
    b.inputs["Subsurface Scale"].default_value = 0.15
    b.inputs["Roughness"].default_value = 0.3
    b.inputs["Coat Weight"].default_value = 0.6
    b.inputs["Coat Roughness"].default_value = 0.05
    b.inputs["IOR"].default_value = 1.31
    nt.links.new(b.outputs[0], out.inputs["Surface"])
    return m


def ember_material():
    """Molten orb: white-hot where it faces the camera, deep orange at the rim, with a
    mottled crust so it reads as an ember rather than a light bulb."""
    m, nt, out = new_material("EmberCore")
    links = nt.links
    lw = nt.nodes.new("ShaderNodeLayerWeight")
    lw.inputs["Blend"].default_value = 0.4
    facing = lw.outputs["Facing"]
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    cr = ramp.color_ramp
    cr.elements[0].color = (1.0, 0.62, 0.22, 1)      # yellow-hot centre
    cr.elements[1].color = (0.85, 0.12, 0.01, 1)     # deep orange-red rim
    mid = cr.elements.new(0.4)
    mid.color = (1.0, 0.33, 0.04, 1)
    links.new(facing, ramp.inputs["Fac"])
    tc = nt.nodes.new("ShaderNodeTexCoord")
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 4.5
    noise.inputs["Detail"].default_value = 4.0
    links.new(tc.outputs["Object"], noise.inputs["Vector"])
    mottle = math_node(nt, "MULTIPLY_ADD", noise.outputs["Fac"], 0.9, 0.55)
    falloff = math_node(nt, "SUBTRACT", 2.4, math_node(nt, "MULTIPLY", math_node(nt, "POWER", facing, 0.6), 2.0))
    strength = math_node(nt, "MULTIPLY", math_node(nt, "MULTIPLY", falloff, mottle), CORE_EMISSION)
    em = nt.nodes.new("ShaderNodeEmission")
    links.new(ramp.outputs["Color"], em.inputs["Color"])
    links.new(strength, em.inputs["Strength"])
    links.new(em.outputs[0], out.inputs["Surface"])
    return m


# ----------------------------------------------------------------------------
# Geometry
# ----------------------------------------------------------------------------

def cube_mesh(name, size, location=(0, 0, 0), rotation=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add(size=size, location=location, rotation=rotation)
    ob = bpy.context.object
    ob.name = name
    return ob


def chamfer(ob, width):
    mod = ob.modifiers.new("chamfer", "BEVEL")
    mod.width = width
    mod.segments = 1
    mod.limit_method = "ANGLE"
    mod.angle_limit = math.radians(30)
    mod.harden_normals = False
    return mod


def boolean_cut(ob, cutter):
    mod = ob.modifiers.new("cut_" + cutter.name, "BOOLEAN")
    mod.operation = "DIFFERENCE"
    mod.solver = "EXACT"
    mod.object = cutter
    cutter.hide_render = True
    cutter.hide_viewport = True
    return mod


def build():
    reset_scene()
    ice = ice_material()
    shard_ice = frost_material()
    # main block with a stair-stepped bite out of the top-right corner (where the pixels break off)
    block = cube_mesh("block", 2.0)
    c1 = cube_mesh("cut1", 0.84, location=(1.0, 1.0, 1.0))
    c2 = cube_mesh("cut2", 0.5, location=(1.0, 0.36, 1.0))
    c3 = cube_mesh("cut3", 0.5, location=(0.36, 1.0, 1.0))
    c4 = cube_mesh("cut4", 0.5, location=(1.0, 1.0, 0.36))
    for c in (c1, c2, c3, c4):
        boolean_cut(block, c)
    chamfer(block, 0.11)
    block.data.materials.append(ice)
    for poly in block.data.polygons:
        poly.use_smooth = False
    # the glowing ember core
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=4, radius=CORE_RADIUS, location=(0.0, 0.0, -0.05))
    core = bpy.context.object
    core.name = "core"
    tex = bpy.data.textures.new("lumps", "CLOUDS")
    tex.noise_scale = 0.35
    disp = core.modifiers.new("lumps", "DISPLACE")
    disp.texture = tex
    disp.strength = 0.14
    disp.mid_level = 0.5
    core.data.materials.append(ember_material())
    bpy.ops.object.shade_smooth()
    core.visible_shadow = False          # let the point light inside shine through the orb
    L = bpy.data.lights.new("core_light", "POINT")
    L.energy = CORE_LIGHT
    L.color = WARM
    L.shadow_soft_size = 0.4
    lo = bpy.data.objects.new("core_light", L)
    bpy.context.scene.collection.objects.link(lo)
    lo.location = (0.0, 0.0, -0.05)
    # blocky ice pixels breaking off the bitten corner, drifting up and out
    for i, (u, v, w, size, rot) in enumerate(SHARDS):
        ob = cube_mesh("pixel%d" % i, size, location=screen_point(u, v, w),
                       rotation=[math.radians(a) for a in rot])
        chamfer(ob, size * 0.12)
        ob.data.materials.append(shard_ice)
    # the cool backdrop that is only visible through the ice
    bpy.ops.mesh.primitive_plane_add(size=30.0, location=-CAM_DIR * 6.0)
    bd = bpy.context.object
    bd.name = "ice_backdrop"
    look_at(bd, bd.location - CAM_DIR)          # -Z away from the camera, +Y = screen up
    bd.data.materials.append(backdrop_material())
    set_visibility(bd, camera=False, diffuse=False, glossy=False, transmission=True, volume=False, shadow=False)
    return block


def setup_world(color):
    w = bpy.data.worlds.new("IconWorld")
    bpy.context.scene.world = w
    bg = w.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (*color, 1)
    bg.inputs["Strength"].default_value = 1.0


def add_area(name, loc, energy, color, size, target=(0, 0, 0)):
    L = bpy.data.lights.new(name, "AREA")
    L.energy = energy
    L.color = color
    L.size = size
    ob = bpy.data.objects.new(name, L)
    bpy.context.scene.collection.objects.link(ob)
    ob.location = loc
    look_at(ob, target)
    return ob


def render(preview):
    s = setup_render(640 if preview else SIZE, 640 if preview else SIZE, engine="CYCLES",
                     samples=64 if preview else 512, view="Standard")
    s.cycles.denoiser = "OPENIMAGEDENOISE"
    s.cycles.use_adaptive_sampling = True
    s.cycles.adaptive_threshold = 0.01
    s.cycles.max_bounces = 16
    s.cycles.transmission_bounces = 16
    s.cycles.volume_bounces = 2
    s.cycles.glossy_bounces = 6
    s.cycles.sample_clamp_indirect = 20.0
    s.cycles.caustics_reflective = False
    s.cycles.caustics_refractive = True
    setup_world(hex_rgb("#101a38"))
    # studio lights light the pixels and draw reflections on the cube, but are kept out
    # of the refracted/volume paths so the ice interior stays dark blue and the warm
    # light inside comes only from the core
    for name, loc, energy, color, size in LIGHTS:
        ob = add_area(name, loc, energy, color, size)
        set_visibility(ob, transmission=False, volume=False)
    cam = add_camera(lens=70.0)
    cam.location = CAM_DIR * CAM_DIST
    look_at(cam, (0.0, 0.0, 0.0))
    fit_camera(cam, [o for o in bpy.context.scene.objects if o.name == "block" or o.name.startswith("pixel")])
    return render_to_array(tmp_path("appicon", "icon_raw.exr"))


def fit_camera(cam, objs, fill=None, iters=6):
    """Centre the group with lens shift and zoom (lens) so it spans `fill` of the frame."""
    from bpy_extras.object_utils import world_to_camera_view
    fill = fill or FILL
    scene = bpy.context.scene
    dg = bpy.context.evaluated_depsgraph_get()
    pts = []
    for ob in objs:
        ev = ob.evaluated_get(dg)
        me = ev.to_mesh()
        pts += [ev.matrix_world @ v.co for v in me.vertices]
        ev.to_mesh_clear()
    for _ in range(iters):
        bpy.context.view_layer.update()
        co = [world_to_camera_view(scene, cam, p) for p in pts]
        x0, x1 = min(c.x for c in co), max(c.x for c in co)
        y0, y1 = min(c.y for c in co), max(c.y for c in co)
        cam.data.shift_x += (x0 + x1) / 2 - 0.5          # centre at the current zoom ...
        cam.data.shift_y += (y0 + y1) / 2 - 0.5
        k = fill / max(x1 - x0, y1 - y0)                 # ... then zoom about the centre
        cam.data.lens *= k
        cam.data.shift_x *= k
        cam.data.shift_y *= k


# ----------------------------------------------------------------------------
# Post: glow, PBR Neutral for the subject, exact-colour background
# ----------------------------------------------------------------------------

def tonemap(arr, view=VIEW[0], look=VIEW[1], exposure=0.0):
    """Run a linear premultiplied image through Blender's view transform and bring it
    back as display-referred (sRGB-encoded) straight colour + alpha."""
    path = tmp_path("appicon", "tonemap_tmp.png")
    save_image(arr, path, view=view, look=look, exposure=exposure, depth="16")
    img = bpy.data.images.load(path, check_existing=False)
    img.colorspace_settings.name = "Non-Color"      # read the stored values as they are
    w, h = img.size
    a = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    bpy.data.images.remove(img)
    return a.reshape(h, w, 4)[::-1].copy()


def radial_bg(n, cx, cy, center_hex, edge_hex, radius=0.7071):
    ys, xs = np.mgrid[0:n, 0:n].astype(np.float32) / (n - 1)
    d = np.hypot(xs - cx, ys - cy) / radius
    t = np.clip(d, 0, 1) ** 1.35
    t = t * t * (3 - 2 * t)
    c0 = np.array(srgb_to_linear(np.array([int(center_hex[i:i + 2], 16) / 255 for i in (1, 3, 5)])))
    c1 = np.array(srgb_to_linear(np.array([int(edge_hex[i:i + 2], 16) / 255 for i in (1, 3, 5)])))
    rgb = c0 * (1 - t[..., None]) + c1 * t[..., None]
    out = np.ones((n, n, 4), np.float32)
    out[..., :3] = rgb
    return out


def main():
    preview = "preview" in script_args()
    build()
    arr = render(preview)
    n = arr.shape[0]
    k = n / SIZE
    glow = bloom(arr[..., :3], threshold=1.5, knee=0.8, sigmas=[s * k for s in (6, 18, 50, 120)],
                 weights=(0.5, 0.4, 0.3, 0.2),
                 tints=[(1.0, 0.8, 0.55), (1.0, 0.55, 0.2), (1.0, 0.45, 0.12), (1.0, 0.4, 0.1)])
    subject = add_glow_to_rgba(arr, glow, alpha_gain=1.0)
    disp = tonemap(subject)                      # sRGB-encoded straight colour + alpha
    # composite in linear light over an exact-colour radial gradient
    a = disp[..., 3:4]
    lin = srgb_to_linear(disp[..., :3]).astype(np.float32) * a
    fg = np.concatenate([lin, a], axis=-1)
    bg = radial_bg(n, 0.5, 0.5, BG_CENTER, BG_EDGE)     # every corner is exactly BG_EDGE
    icon = over(fg, bg)
    icon = resize_area(icon, SIZE, SIZE) if n != SIZE else icon
    dst = tmp_path("appicon", "icon_preview.png") if preview else repo_path(OUT_ICON)
    save_image(icon, dst, view="Standard", rgb_only=True)
    # adaptive-icon foreground: subject on transparent, fitted inside a centred circle
    # whose diameter is SAFE of the canvas (so no launcher mask shape can clip it)
    x0, y0, x1, y1 = alpha_bbox(fg, thresh=0.01)
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    ys, xs = np.nonzero(fg[..., 3] > 0.01)
    radius = float(np.sqrt((xs + 0.5 - cx) ** 2 + (ys + 0.5 - cy) ** 2).max())
    scale = SAFE * n / (2.0 * radius)
    big = int(round(n / scale))
    canvas = np.zeros((big, big, 4), np.float32)
    ox, oy = int(round(big / 2 - cx)), int(round(big / 2 - cy))
    sx0, sy0 = max(0, -ox), max(0, -oy)
    dx0, dy0 = max(0, ox), max(0, oy)
    wcp = min(n - sx0, big - dx0)
    hcp = min(n - sy0, big - dy0)
    canvas[dy0:dy0 + hcp, dx0:dx0 + wcp] = fg[sy0:sy0 + hcp, sx0:sx0 + wcp]
    fg_icon = resize_area(canvas, SIZE, SIZE)
    # fade the faintest glow fringe to zero at the safe-zone circle so nothing leaks past it
    yy, xx = np.mgrid[0:SIZE, 0:SIZE].astype(np.float32)
    rr = np.hypot(xx + 0.5 - SIZE / 2, yy + 0.5 - SIZE / 2) / SIZE
    fg_icon *= np.clip((SAFE / 2 - rr) / 0.006, 0.0, 1.0)[..., None]
    dst_fg = tmp_path("appicon", "icon_fg_preview.png") if preview else repo_path(OUT_FG)
    save_image(fg_icon, dst_fg, view="Standard")
    if not preview:
        shutil.copyfile(dst, repo_path(OUT_GAME))
        print("copied to", repo_path(OUT_GAME))


if __name__ == "__main__":
    main()
