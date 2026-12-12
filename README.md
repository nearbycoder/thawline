<p align="center"><img src="site/img/logo.png" width="620" alt="Thawline"></p>

<p align="center"><b>Twelve million blocks of ice. One sleeping sun.</b></p>

<p align="center">
  <a href="https://nearbycoder.github.io/thawline/play/"><b>Play in your browser</b></a> ·
  <a href="https://github.com/nearbycoder/thawline/releases/latest"><b>Download</b></a> ·
  <a href="https://nearbycoder.github.io/thawline/"><b>Website</b></a>
</p>

One winter, the sun went out, and the kingdom froze beneath twelve million blocks of ice. Somewhere in the ice sleeps the Dawnstone. Throw embers, melt everything, and bring back the dawn.

Thawline is a 2D game about throwing glowing embers into an enormous sheet of pixel ice and watching them bounce, melt and multiply. Every block you melt pays out meltwater. Spend it on more embers and better ones, until hundreds of them are carving tunnels through the ice at once. Under the ice is a picture of the frozen kingdom, drawn in lines of hard white ice, and you uncover it a little at a time.

It's free and open source. If you enjoy it, you can [buy me a coffee](https://buymeacoffee.com/nearbycoder).

It's inspired by other games about smashing millions of pixels. Its world, story, art, text, music and sound are all its own, and it has no connection to the makers of any other game.

<p align="center"><img src="site/img/hero.jpg" width="820" alt="Embers melting a tunnel through the ice under the aurora"></p>

## What's in it

- **Twelve million cells of ice** in ten grades, from Powder near the middle to Black Ice at the edge of the world. Each grade takes more heat to melt.
- **Seven embers**, and each one melts in its own way. Ember bounces forever. Lance flies straight along the four winds. Arc throws lightning at nearby ice. Comet scorches everything it brushes. Brine salts the ice so it keeps melting. Nova bursts into a ball of heat. Splinter shatters into sparks. Dowsers burrow toward buried relics, and Dawnseekers hunt for the Dawnstone.
- **The Constellation**: 40 stars across eight branches, bought with points from the 230 aurora shards hidden in the dark.
- **Twelve relics** buried in the kingdom, from the Lighthouse Lens to the Keeper's Letter, each with its own story. They unlock the Relic tree: Ember Stream throws a steady stream while you hold, Homing Embers drift back to your hand when they run out of ice, Heatwave triples all heat for 20 seconds, and Fusion grafts one ember's trait onto another.
- **The Dawnstone**, deep in the ice. Find it to open the Dawn tree, then melt every last flake.
- **A hidden mural** of twelve scenes, from the Frozen Harbor and Rimeholt Castle to the Whale's Rest and the Balloon Peaks. It was modelled in Blender and drawn as line art, and its lines are ice that never melts, so embers bounce off them.
- **28 achievements**, statistics for every ember, and a Forge that sells aurora shards for spare meltwater in the late game.
- **Plays anywhere**: mouse and keyboard, touch, or a controller. The prompts follow whatever you touched last, every menu works with all three, and an Interface size setting makes everything bigger. The game saves by itself.
- **Sound** made with [ElevenLabs](https://elevenlabs.io): five music tracks, and sound effects for every kind of ice and ember.

## Controls

| Action | Mouse and keyboard | Controller | Touch |
| --- | --- | --- | --- |
| Throw an ember | Drag in open water, then release | Hold A, aim, release | Drag in open water, then release |
| Quick throw | Space, at the cursor | | |
| Pick an ember | 1 to 9, or comma and period | LB and RB, or D-pad left and right | Tap a slot on the left |
| Recall your embers | Right-click or R | X | Tap Recall, then the map |
| Look around | Right-drag, middle-drag or WASD | Right stick | Drag with two fingers |
| Zoom | Mouse wheel, or Q and E | LT and RT | Pinch, or the zoom buttons |
| Heatwave | H | D-pad up | The Heatwave button |
| Throw a Dowser | Pick its slot | D-pad down | Tap its slot |
| Constellation | Tab or U | Y | The star button |
| Relics | T | View | The relic button |
| Pause | Esc | Menu | The pause button |
| Menus | Mouse (point and press Space, or click), or arrow keys and Enter | D-pad or left stick, A to choose, B to go back | Tap |

On a controller the left stick moves a cursor, so you can also point at the buttons at the top of the screen and press A. The full list is under **Settings > Controls** in the game.

## Change the game

You need [Unity 6000.3.30f1](https://unity.com/releases/editor/archive) with the build support for the platforms you want. Open the `game` folder in Unity Hub, open `Assets/Scenes/Thawline.unity` and press Play. The scene is empty on purpose: `GameRoot` builds the world, the camera and the interface when the game starts. The **Thawline** menu sets up the project and builds each version.

The models and pictures are made by Python scripts in `art/blender`, run with [Blender 5](https://www.blender.org/download/). `art/blender/README.md` explains the mural, which is the biggest of them:

```sh
blender -b --factory-startup -P art/blender/build_mural.py
```

The music and sound effects are made with [ElevenLabs](https://elevenlabs.io) by `tools/gen-audio.mjs`. Every sound is described by a prompt in `tools/audio-manifest.json`:

```sh
ELEVENLABS_API_KEY=... node tools/gen-audio.mjs              # only the files that are missing
node tools/gen-audio.mjs --key-file ~/.elevenlabs-key --only zap,nova --force
```

The player build takes a few options for testing. Automated runs are silent unless you add `-thawSound`.

| Option | What it does |
| --- | --- |
| `-thawBot 8` | A bot plays a new game at 8× speed |
| `-thawTour <dir>` | The bot plays for a while and saves screenshots and a pacing report |
| `-thawUiAudit <dir>` | Opens every menu at six screen sizes, checks for text that overlaps, spills or can't be reached, and tests the keyboard, controller, mouse and touch |
| `-thawFilm <dir>` | Records the website's clips frame by frame (`tools/film.sh` makes the videos) |
| `-thawBench <file.sav>` | Continues a copy of that save while the bot plays, then writes `<file>.bench.txt` (frame times, the cost of each part of a frame, the autosave, garbage, particles) and `<file>.png`. Add `-thawBenchSeconds <n>` (default 30), `-thawBenchVsync` to measure at 60 fps instead of uncapped, and `-thawBenchAlloc` to count garbage per part instead of time |
| `-thawSeed <n>` | The world seed for a new game |

`tools/botsim` runs the same simulation and bot without Unity, much faster than real time, to check the pacing of a whole game (`zsh tools/botsim/build.sh`).

| Where | What |
| --- | --- |
| `game/Assets/Thawline/Scripts/Core` | The simulation: the ice, the embers, the upgrades, saving, and the bot |
| `game/Assets/Thawline/Scripts/Core/GameConfig.cs` | Every ember, ice grade, upgrade, relic and achievement |
| `game/Assets/Thawline/Scripts/View` | Drawing the ice and embers, the camera, input, sound, and the test modes |
| `game/Assets/Thawline/Scripts/UI` | The menus and HUD, built in code with UI Toolkit, and the menu audit |
| `game/Assets/Thawline/Resources/UI/Thawline.uss` | How the menus look |
| `art/blender` | Scripts for the mural, icons, logo, app icon and key art |
| `tools` | The ElevenLabs generator, the headless bot, the film script and the release packer |
| `macos` | Signing and the disk image for the Mac version |
| `site` | The website |

## Release a version

Every version is built on a Mac with Unity, from the **Thawline > Build** menu or from the command line:

```sh
Unity -batchmode -quit -projectPath game -executeMethod Thawline.EditorTools.Builder.BuildAll -thawTargets mac,win,linux,android,ios,webgl
```

The builds go to `builds/`. Pack them into the files the website links to:

```sh
bash tools/package.sh out
```

| File | What it is |
| --- | --- |
| `Thawline-Mac.dmg` and `Thawline-Mac.zip` | The Mac app, from `macos/release.sh` (see below) |
| `Thawline-Windows.zip` | `builds/windows` without the debug symbols |
| `Thawline-Linux.tar.gz` | `builds/linux` in a `Thawline` folder |
| `Thawline-x86_64.AppImage` | The same, as one file. Needs `mksquashfs` (`brew install squashfs`) |
| `Thawline-Android.apk` | `builds/android/Thawline.apk` |
| `Thawline-Web.zip` | `builds/webgl`, for the website |
| `Thawline-iOS.zip` | The Xcode project in `builds/ios` |

Upload them to a GitHub release and mark it as the latest. When you publish it, the website workflow puts the web version from `Thawline-Web.zip` at `/play/`. To show a trailer, put `trailer.mp4` in `site/media` or in a release called `trailer`, then run the workflow by hand. GitHub Pages publishes each commit only once, so when main's last commit is already on the website, the workflow adds an empty "Publish" commit to main to publish from.

Raise `Version` and `AndroidVersionCode` in `game/Assets/Thawline/Editor/Builder.cs` for each release, so phones accept the new version as an update.

### Sign the Mac version

Without a signing identity, `macos/release.sh` makes downloads that macOS warns about the first time they're opened. To sign and notarize them you need a **Developer ID Application** certificate and the Xcode command-line tools:

```sh
export MAC_SIGN_IDENTITY='Developer ID Application: Your Name (TEAMID)'
bash macos/release.sh builds/mac/Thawline.app out --keychain-profile YOUR_PROFILE
```

`--keychain-profile` is the Apple sign-in you saved with `xcrun notarytool store-credentials`. `tools/package.sh` signs the same way when you set `MAC_SIGN_IDENTITY` and `MAC_KEYCHAIN_PROFILE`. The disk image script needs [uv](https://docs.astral.sh/uv/), or a Python with `dmgbuild` and `Pillow`.

### Android

The APK is signed with Unity's debug key. To sign it with your own, set a keystore under **Project Settings > Player > Android > Publishing Settings** before you build. Keep that keystore safe: Android only installs an update signed with the same key.

### iPhone and iPad

`builds/ios` is an Xcode project. Open `Unity-iPhone.xcodeproj`, choose your team under **Signing & Capabilities**, then archive it and upload it to TestFlight from the Organizer.

## License

The code is under the [MIT license](LICENSE). The models, textures and pictures are under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), so you can use them anywhere if you credit Thawline. Some things have their own terms:

- **The recorded soundtrack** was made with [ElevenLabs](https://elevenlabs.io/terms-of-use), which allows it in the game but not as separate files, so it isn't in this repository. Without it the game is just quieter. `node tools/gen-audio.mjs --music` records a new one.
- **The sound effects** were made with [ElevenLabs](https://elevenlabs.io/terms-of-use). Use them in this game and versions of it, not as a separate sound library.
- **Fonts**: Oxanium and Silkscreen are under the [Open Font License](https://openfontlicense.org).

Created in [T3 Code](https://t3.codes).
