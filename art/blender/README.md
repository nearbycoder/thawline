# Thawline mural

The hidden line-art mural under the ice. Everything is modelled procedurally in
bpy, rendered as Freestyle line art through orthographic cameras, captured as
vector strokes, then composed and rasterised with numpy. This covers the
`*mural*` scripts plus `build_mural.py` and `verify_mural.py`; the other
scripts in this folder are separate.

## Regenerate (one command, from the repo root)

```sh
blender -b --factory-startup -P art/blender/build_mural.py -- --work /tmp/thawline-mural
```

The build needs Blender 5.3 with Freestyle and takes about 10 s. `--work` holds
the captured strokes, a few MB of JSON, and defaults to `$TMPDIR/thawline-mural`.
The build is deterministic: every random choice is seeded. It exits with status 1
if a check fails.

It writes three files:

- `game/Assets/Thawline/Resources/World/Mural.png`: 3904×3904, 8-bit gray,
  white (255) lines on black (0). Row 0 is north.
- `art/mural/layout.json`: one `{id, name, cx, cy, radius}` per vignette, plus
  the hearth, in mural px (x right, y down).
- `art/mural/preview.png`: a 1024×1024 preview.

## Files

| File | Role |
|---|---|
| `build_mural.py` | Entry point. It renders every scene, composes the mural, then verifies it. |
| `mural_scenes.py` | One `@scene` builder per vignette or decoration, each with its camera azimuth/elevation and px per unit. |
| `mural_geo.py` | Modelling helpers (`box`, `lathe`, `prism`, `tube`, `rock`, `wire`, ...) and `render_lines`, which captures the Freestyle strokes. |
| `compose_mural.py` | Layout tables (`VIGNETTES`, `DECOR`), rasterising, clean-up, `layout.json` and the preview. Needs numpy only. |
| `mural_raster.py` | PNG I/O, the rasteriser (2 px, 4-connected lines) and the speckle and pinhole clean-up. Needs numpy only. |
| `verify_mural.py` | Spec checks: size and format, {0,255}, no diagonal-only joins, the empty ring past r=1890, the clear r=30 start pocket, no pinholes, 3–6% coverage. |

## Iterating

```sh
# one scene, also saving the raw Freestyle render to DIR/renders/
blender -b --factory-startup -P art/blender/mural_scenes.py -- --work DIR --only castle --png
# re-compose and verify without re-rendering (e.g. after editing the layout tables)
blender -b --factory-startup -P art/blender/build_mural.py -- --work DIR --skip-render
# compose or verify alone, with any Python that has numpy; Blender's bundled
# Python works (Blender.app/Contents/Resources/5.3/python/bin/python3.13)
python art/blender/compose_mural.py --work DIR
python art/blender/verify_mural.py
```

Lines are only drawn between r=32 and r=1887 px, so the 4-connectivity fix can
never cross the hard limits. Outer-band pieces are pulled inwards automatically
if they would cross the edge. `compose_mural.py` prints any two pieces that
come closer than 14 px.

---

# Thawline brand art: logo, UI icons, app icon, key art

`brandkit.py`, `icons.py`, `logo.py`, `appicon.py` and `keyart.py` make the
brand art. They are separate from the mural scripts above. Everything is
procedural: there are no `.blend` files and no add-ons. Each script needs only
Blender 5.3 and its bundled numpy. Cycles renders on the GPU (Metal) when one is
available, otherwise on the CPU. The scripts are deterministic (seeded).

## Regenerate (from the repo root)

```sh
# Intermediate EXRs and previews go here (default: $TMPDIR/thawline-art)
export THAWLINE_ART_TMP=/tmp/thawline-art

blender -b --factory-startup -P art/blender/icons.py                # all 47 icons + contact sheet, ~10 s
blender -b --factory-startup -P art/blender/icons.py -- star lock   # just these icons; partial sheet goes to the temp folder
blender -b --factory-startup -P art/blender/logo.py                 # ~35 s
blender -b --factory-startup -P art/blender/appicon.py              # ~65 s
blender -b --factory-startup -P art/blender/keyart.py               # ~45 s
```

`logo.py`, `appicon.py` and `keyart.py` also take `-- preview`, which renders
at low resolution with fewer samples. `keyart.py` also takes `-- mid`, a
1200×600 check. Previews are written to the temp folder and never overwrite the
real outputs.

| Script | Writes |
|---|---|
| `icons.py` | `game/Assets/Thawline/Resources/UI/Icons/<name>.png`: 47 icons, 128×128 RGBA, white/light grey so the game can tint them. The names are in `ICONS`. Also `art/icons_preview.png`, a contact sheet of 64 px icons in 4 rows on #0b1222 with a tinted 32 px strip. |
| `logo.py` | `game/Assets/Thawline/Resources/UI/logo.png`: 2400×447 RGBA on a transparent background, trimmed. It is copied to `site/assets/logo.png`. |
| `appicon.py` | `art/appicon/icon_1024.png` (opaque, square corners); `art/appicon/icon_fg_1024.png` (transparent, everything inside the central 66 % circle, for an adaptive-icon foreground); and a copy of the first at `game/Assets/Thawline/Resources/UI/appicon.png`. |
| `keyart.py` | `site/assets/hero.jpg` (2400×1200) and `site/assets/og.jpg` (1200×630, with a darkened left third left free for a title). |
| `brandkit.py` | Shared helpers: render setup, the SDF glyph toolkit, curve extrusion, bloom and compositing, and image I/O through Blender's view transforms. |

**App icon background.** A radial gradient runs from `#17306a` at the centre to
`#070b18` at the corners, and the corners are exactly `#070b18`. For an Android
adaptive-icon background layer, put a solid `#0b1530` behind
`icon_fg_1024.png`.

**Logo spacing rule.** Letters sit on a cap height of 14 units with stems
`SW` = 2.5 units wide. The gap between letters (`TRACK`) is also 2.5 units, one
full stem width. Counters stay at least 2.4 units wide. At 2400 px this gives
stems of about 70–74 px and letter gaps of about 66–73 px (about 0.9–1.0× the
stem). At 300 px wide, stems and gaps are both about 8–10 px. If you change
`TRACK`, `SW`, `BEVEL`, `DEPTH` or `LENS`, re-check the logo at 300 px wide. The
app icon has no letterforms.

**Colour.** The app icon and key art use the Khronos PBR Neutral view
transform, because AgX turns saturated ember orange peach or white. The logo
uses AgX (Medium High Contrast). The icons use Standard.
