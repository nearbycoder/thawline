#!/bin/bash
# Turns the frame folders recorded by the game into the website's clips and the trailer.
#
#   builds/mac/Thawline.app/Contents/MacOS/Thawline -screen-width 1600 -screen-height 900 -screen-fullscreen 0 -thawFilm /tmp/film -thawSeed 2026
#   bash tools/film.sh /tmp/film site/media          clips (muted loops) and their poster frames
#   bash tools/film.sh /tmp/film site/media trailer  also the trailer, with captions and the title music
#
# Needs ffmpeg, and a python3 with Pillow for the trailer's captions. The trailer takes its music from the game's
# soundtrack, which isn't in the repository.
set -euo pipefail
film=$1
out=$2
mkdir -p "$out"
root=$(cd "$(dirname "$0")/.." && pwd)
font="$root/game/Assets/Thawline/Resources/UI/Fonts/Oxanium-ExtraBold.ttf"

frame() { awk "BEGIN{printf \"%d\", $1 * 30 + 0.5}"; }

clip() {  # clip NAME [START_SECONDS DURATION]  ->  NAME.mp4 (720p, silent) and NAME.jpg
  local name=$1 ss=${2:-0} t=${3:-}
  local dir="$film/$name"
  [[ -d $dir ]] || { echo "no frames for $name" >&2; return 0; }
  ffmpeg -loglevel error -y -framerate 30 -start_number "$(frame "$ss")" -i "$dir/f%05d.jpg" ${t:+-t "$t"} \
    -vf "scale=1280:-2:flags=lanczos" -c:v libx264 -preset slow -crf 25 -pix_fmt yuv420p -movflags +faststart -an "$out/$name.mp4"
  ffmpeg -loglevel error -y -framerate 30 -start_number "$(frame "$ss + 1.5")" -i "$dir/f%05d.jpg" -frames:v 1 \
    -vf "scale=1280:-2:flags=lanczos" -q:v 3 "$out/$name.jpg"
  echo "$name.mp4  $(du -h "$out/$name.mp4" | cut -f1)"
}

clip 01_title 0 6
clip 03_first_throws
clip 04_early
clip 05_mid
clip 05b_front
clip 06_late
clip 06b_front
clip 07_heatwave
clip 07_close
clip 08_relic_card 0 4.5
clip 09_pullout
clip 10_constellation 0 4
clip 11_relics 0 3.5
clip 12_stats 0 3.5

[[ ${3:-} == trailer ]] || exit 0

# ---------------------------------------------------------------- trailer
# Each shot: folder | start | length | caption. Shots cross-fade into each other, and the last is an end card.
shots=(
  "01_title|0.5|4.5|"
  "02_intro|0|6.8|"
  "03_first_throws|2|4|Throw an ember."
  "04_early|1|3.6|Watch it bounce."
  "05b_front|0.5|4.2|Melt the ice, block by block."
  "05_mid|1.5|3.6|Buy more embers. Better ones."
  "08_relic_card|0.3|3.6|Dig up twelve lost relics."
  "06b_front|0.5|4.2|Seven kinds of heat."
  "07_heatwave|0.2|4.8|Call down a Heatwave."
  "06_late|1|4|Hundreds at once."
  "07_close|0|5.2|Uncover a frozen kingdom."
  "10_constellation|0.3|3.2|Light the Constellation."
  "09_pullout|0|7|Twelve million blocks of ice."
)
fade=0.6
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

caption() {  # caption TEXT OUT.png: large text low on the screen, with a soft shadow so it reads over bright embers
  python3 - "$1" "$font" "$2" <<'PY'
import sys
from PIL import Image, ImageDraw, ImageFilter, ImageFont
text, font_path, out = sys.argv[1:]
W, H = 1920, 1080
f = ImageFont.truetype(font_path, 74)
shadow = Image.new('RGBA', (W, H), (0, 0, 0, 0))
ImageDraw.Draw(shadow).text((W // 2, int(H * 0.8)), text, font=f, anchor='mm', fill=(2, 4, 12, 235), stroke_width=10, stroke_fill=(2, 4, 12, 235))
im = shadow.filter(ImageFilter.GaussianBlur(14))
ImageDraw.Draw(im).text((W // 2, int(H * 0.8)), text, font=f, anchor='mm', fill=(255, 244, 226, 255))
im.save(out)
PY
}

inputs=()
i=0
for s in "${shots[@]}"; do
  IFS='|' read -r name ss t text <<< "$s"
  [[ -d $film/$name ]] || { echo "skipping $name: no frames" >&2; continue; }
  base="scale=1920:1080:flags=lanczos,setsar=1,fps=30"
  if [[ -n $text ]]; then
    caption "$text" "$work/c$i.png"
    ffmpeg -loglevel error -y -framerate 30 -start_number "$(frame "$ss")" -i "$film/$name/f%05d.jpg" -loop 1 -framerate 30 -i "$work/c$i.png" -t "$t" \
      -filter_complex "[0:v]$base[b];[1:v]format=rgba,fade=t=in:st=0.35:d=0.45:alpha=1,fade=t=out:st=$(awk "BEGIN{print $t - 0.8}"):d=0.45:alpha=1[c];[b][c]overlay=0:0:shortest=1,format=yuv420p" \
      -c:v libx264 -preset fast -crf 16 "$work/s$i.mp4"
  else
    ffmpeg -loglevel error -y -framerate 30 -start_number "$(frame "$ss")" -i "$film/$name/f%05d.jpg" -t "$t" \
      -vf "$base" -c:v libx264 -preset fast -crf 16 -pix_fmt yuv420p "$work/s$i.mp4"
  fi
  inputs+=("$work/s$i.mp4")
  i=$((i + 1))
done

# the end card: the logo over the last frame of the pull-out, and where to play
last=$(ls "$film/09_pullout" | tail -1)
python3 - "$film/09_pullout/$last" "$root/site/img/logo.png" "$root/game/Assets/Thawline/Resources/UI/Fonts/Oxanium-SemiBold.ttf" "$work/end.png" <<'PY'
import sys
from PIL import Image, ImageDraw, ImageEnhance, ImageFilter, ImageFont
bg, logo_path, font_path, out = sys.argv[1:]
im = Image.open(bg).convert('RGB').resize((1920, 1080), Image.LANCZOS).filter(ImageFilter.GaussianBlur(6))
im = ImageEnhance.Brightness(im).enhance(0.35).convert('RGBA')
logo = Image.open(logo_path).convert('RGBA')
logo.thumbnail((1200, 260), Image.LANCZOS)
im.alpha_composite(logo, ((1920 - logo.width) // 2, 330))
d = ImageDraw.Draw(im)
f1 = ImageFont.truetype(font_path, 46)
f2 = ImageFont.truetype(font_path, 34)
d.text((960, 680), 'Play free in your browser', font=f1, anchor='mm', fill=(255, 214, 122))
d.text((960, 750), 'Windows  ·  Mac  ·  Linux  ·  Android', font=f2, anchor='mm', fill=(210, 226, 245))
d.text((960, 840), 'nearbycoder.github.io/thawline', font=f2, anchor='mm', fill=(159, 227, 255))
im.convert('RGB').save(out)
PY
ffmpeg -loglevel error -y -loop 1 -framerate 30 -i "$work/end.png" -t 4.5 -vf "fps=30,setsar=1" -c:v libx264 -preset fast -crf 16 -pix_fmt yuv420p "$work/s$i.mp4"
inputs+=("$work/s$i.mp4")

# chain the cross-fades
args=()
for f in "${inputs[@]}"; do args+=(-i "$f"); done
filter=""
offset=0
prev="0:v"
for ((k = 1; k < ${#inputs[@]}; k++)); do
  len=$(ffprobe -v error -show_entries format=duration -of csv=p=0 "${inputs[$((k - 1))]}")
  if ((k == 1)); then offset=$(awk "BEGIN{print $len - $fade}"); else offset=$(awk "BEGIN{print $offset + $len - $fade}"); fi
  filter+="[$prev][$k:v]xfade=transition=fade:duration=$fade:offset=$offset[v$k];"
  prev="v$k"
done
total=$(awk "BEGIN{print $offset + 4.5}")
music="$root/game/Assets/Thawline/Resources/Audio/music/title.mp3"
ffmpeg -loglevel error -y "${args[@]}" -i "$music" \
  -filter_complex "${filter}[$prev]fade=t=in:st=0:d=0.8,fade=t=out:st=$(awk "BEGIN{print $total - 1.2}"):d=1.2[vout];[${#inputs[@]}:a]atrim=0:$total,afade=t=in:st=0:d=1.5,afade=t=out:st=$(awk "BEGIN{print $total - 3}"):d=3[aout]" \
  -map "[vout]" -map "[aout]" -c:v libx264 -preset slow -crf 21 -pix_fmt yuv420p -c:a aac -b:a 160k -movflags +faststart "$out/trailer.mp4"
# the poster: the mural close-up, "Uncover a frozen kingdom."
ffmpeg -loglevel error -y -ss 39.5 -i "$out/trailer.mp4" -frames:v 1 -q:v 3 "$out/trailer.jpg"
echo "trailer.mp4  $(du -h "$out/trailer.mp4" | cut -f1)  ${total}s"
