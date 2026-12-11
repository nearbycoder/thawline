"""Sign the Unity player's native code from the inside out."""

import plistlib
import subprocess
import sys
from pathlib import Path


def sign_app(app, identity):
    contents = app / "Contents"
    with (contents / "Info.plist").open("rb") as file:
        executable = contents / "MacOS" / plistlib.load(file)["CFBundleExecutable"]
    sign = ["codesign", "--force", "--timestamp", "--options", "runtime", "--sign", identity]
    # A Burst plug-in can be a Mach-O file named .bundle. Mono assemblies are data.
    macho = {bytes.fromhex(word) for word in (
        "feedface", "cefaedfe", "feedfacf", "cffaedfe",
        "cafebabe", "bebafeca", "cafebabf", "bfbafeca",
    )}
    for path in sorted(contents.rglob("*"), key=lambda item: len(item.parts), reverse=True):
        if path == executable or path.is_symlink():
            continue
        if path.is_dir():
            if path.suffix not in {".app", ".framework", ".bundle", ".xpc", ".plugin"}:
                continue
        else:
            with path.open("rb") as file:
                if file.read(4) not in macho:
                    continue
        subprocess.run([*sign, path], check=True)

    entitlements = Path(__file__).with_name("Mono.entitlements")
    subprocess.run([*sign, "--entitlements", entitlements, app], check=True)
    subprocess.run(["codesign", "--verify", "--deep", "--strict", "--all-architectures",
                    "-R=anchor apple generic and certificate leaf[field.1.2.840.113635.100.6.1.13] exists",
                    app], check=True)


if __name__ == "__main__":
    sign_app(Path(sys.argv[1]).resolve(), sys.argv[2])
