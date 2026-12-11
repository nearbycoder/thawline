"""Build the Thawline mural end to end: model + render every scene in Blender
(Freestyle line art), compose the 3904x3904 mural, then verify it.

    blender -b --factory-startup -P art/blender/build_mural.py -- [--work DIR] [--repo DIR] [--skip-render]

--work         scratch dir for the captured strokes (a few MB of JSON);
               default: <system temp>/thawline-mural
--repo         repository root (default: two levels above this file)
--skip-render  reuse the strokes already in --work and only compose + verify

Exits with status 1 if verification fails.
"""

import argparse
import os
import sys
import tempfile
import time

sys.dont_write_bytecode = True     # keep art/blender free of __pycache__
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)


def main(argv):
    ap = argparse.ArgumentParser(prog="build_mural.py")
    ap.add_argument("--work", default=os.path.join(tempfile.gettempdir(), "thawline-mural"))
    ap.add_argument("--repo", default=os.path.abspath(os.path.join(HERE, "..", "..")))
    ap.add_argument("--skip-render", action="store_true")
    a = ap.parse_args(argv)
    os.makedirs(a.work, exist_ok=True)
    t0 = time.time()
    if not a.skip_render:
        import mural_scenes
        mural_scenes.main(["--work", a.work])
    import compose_mural
    compose_mural.main(["--work", a.work, "--repo", a.repo])
    import verify_mural
    ok, _ = verify_mural.main(["--repo", a.repo])
    print(f"[build] done in {time.time() - t0:.1f}s, work dir {a.work}", flush=True)
    return ok


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    sys.exit(0 if main(argv) else 1)
