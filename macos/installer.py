# /// script
# requires-python = ">=3.10"
# dependencies = ["dmgbuild==1.6.7", "Pillow>=11,<13"]
# ///
"""Builds the Mac disk image: a night over the ice, and a trail of embers from Thawline to the Applications folder.

  uv run macos/installer.py "builds/mac/Thawline.app" Thawline-Mac.dmg
  uv run macos/installer.py - picture.png        only the background picture, to look at"""
import argparse, math, plistlib, tempfile
from pathlib import Path

from PIL import Image, ImageDraw, ImageEnhance, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[1]
WINDOW = (820, 520)
GAME, APPS = (200, 318), (620, 318)
ICE, EMBER, GOLD = (210, 236, 255), (255, 150, 70), (255, 214, 122)


def font(size):
    return ImageFont.truetype(str(ROOT / 'game/Assets/Thawline/Resources/UI/Fonts/Oxanium-SemiBold.ttf'), size * 2)


def picture():
    W, H = WINDOW[0] * 2, WINDOW[1] * 2
    # the key art: the aurora over the ice, darkened so the icons and their names stand out
    art = Image.open(ROOT / 'site/img/hero.jpg').convert('RGB')
    scale = max(W / art.width, H / art.height)
    art = art.resize((math.ceil(art.width * scale), math.ceil(art.height * scale)), Image.LANCZOS)
    left, top = (art.width - W) // 2, (art.height - H) // 2
    im = ImageEnhance.Brightness(art.crop((left, top, left + W, top + H))).enhance(0.55).convert('RGBA')
    shade = Image.new('RGBA', (W, H), (3, 5, 11, 0))
    d = ImageDraw.Draw(shade)
    for y in range(H):
        d.line([(0, y), (W, y)], fill=(3, 5, 11, int(150 * (y / H) ** 1.6)))
    im.alpha_composite(shade)

    # the logo
    logo = Image.open(ROOT / 'site/img/logo.png').convert('RGBA')
    logo.thumbnail((980, 240), Image.LANCZOS)
    im.alpha_composite(logo, (W // 2 - logo.width // 2, 70))

    # a trail of embers arcing from the game to the Applications folder, brightest at the end
    glow = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    g = ImageDraw.Draw(glow)
    dots = []
    ax, bx = GAME[0] * 2 + 130, APPS[0] * 2 - 130
    for i in range(11):
        t = (i + 0.5) / 11
        x, y = ax + (bx - ax) * t, GAME[1] * 2 - 40 - 120 * math.sin(math.pi * t)
        r = 6 + 6 * t
        dots.append((x, y, r))
        g.ellipse([x - r * 3, y - r * 3, x + r * 3, y + r * 3], fill=EMBER + (int(90 + 60 * t),))
    im.alpha_composite(glow.filter(ImageFilter.GaussianBlur(14)))
    d = ImageDraw.Draw(im)
    for x, y, r in dots:
        d.ellipse([x - r, y - r, x + r, y + r], fill=(255, 226, 180))
    tip = (bx + 34, GAME[1] * 2 - 30)
    d.polygon([tip, (bx - 6, GAME[1] * 2 - 62), (bx + 2, GAME[1] * 2 - 12)], fill=(255, 226, 180))

    d.text((W // 2, H - 92), 'Drag Thawline into Applications', font=font(21), anchor='mm', fill=ICE)
    return im.convert('RGB')


def build(app, output):
    import dmgbuild
    with (app / 'Contents/Info.plist').open('rb') as file:
        icon = plistlib.load(file)['CFBundleIconFile']
    if not icon.endswith('.icns'):
        icon += '.icns'
    with tempfile.TemporaryDirectory() as tmp:
        im = picture()
        im.resize(WINDOW, Image.LANCZOS).save(f'{tmp}/night.png', dpi=(72, 72))
        im.save(f'{tmp}/night@2x.png', dpi=(144, 144))
        dmgbuild.build_dmg(str(output), 'Thawline', settings={
            'format': 'UDZO', 'filesystem': 'HFS+', 'files': [str(app)], 'symlinks': {'Applications': '/Applications'},
            'icon': str(app / 'Contents/Resources' / icon), 'icon_locations': {app.name: GAME, 'Applications': APPS},
            'window_rect': ((180, 120), WINDOW), 'background': f'{tmp}/night.png', 'default_view': 'icon-view', 'icon_size': 104,
            'text_size': 14, 'show_toolbar': False, 'show_sidebar': False})


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('app')
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    if args.output.suffix == '.png':
        picture().save(args.output)
    else:
        build(Path(args.app).resolve(), args.output.resolve())
