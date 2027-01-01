"""Check the daylight fixture's background beside the target, outside its silhouette."""
import sys
from pathlib import Path
from PIL import Image, ImageChops


def check_turret(folder):
    # Compare identical HDRP frames, toggling only the two plate details.
    # The stock mark and camouflage should cancel out in this difference.
    for side in ("mirror", "original"):
        def patch(view):
            with Image.open(folder / f"{side}-heat-175-{view}.png") as im:
                w, h = im.size
                return im.crop((w//2-150, h//2-150, w//2+150, h//2+150)).convert("RGB")

        diff = ImageChops.difference(patch("face"), patch("without")).convert("L")
        changed = sum(diff.histogram()[40:])
        print(f"HEAT {side}, zichtbare markering: {changed} pixels")
        if changed < 800:
            raise ValueError(f"{side}: te weinig zichtbaar verschil na vier seconden")


def dark_fraction(image, x):
    w, h = image.size
    stripe = image.crop((int(w*x), int(h*.12), int(w*(x+.20)), int(h*.52))).convert("L")
    return sum(stripe.histogram()[:118]) / (stripe.width * stripe.height)


def check_side(folder):
    # Fixed Challenger camera. Sample the wedge of sky just above the barrel,
    # clear of the turret. The first 650 ms can legitimately contain soot.
    for frame in (6, 7, 8):
        with Image.open(folder / f"heat-175-side-{frame}.png") as im:
            w, h = im.size
            box = (round(.617*w), round(.389*h), round(.669*w), round(.457*h))
            crop = im.crop(box).convert("L")
            dark = sum(crop.histogram()[:85]) / (crop.width * crop.height)
            print(f"Challenger, boven de loop, beeld {frame}: {dark:.1%} zwart")
            if dark > .01:
                raise ValueError("Aanhoudende zwarte pluim boven de loop")


def check(folder):
    for metres in (160, 175):
        readings = []
        for frame in range(1, 6):
            with Image.open(folder / f"heat-{metres}-vfx-{frame}.png") as image:
                readings.append(max(dark_fraction(image, .13), dark_fraction(image, .67)))
        # A terrain blast used to obscure 37-100% of a flank at 50-650 ms.
        # Allow isolated debris and ambient smoke on either side.
        print(f"HEAT {metres} m, donkerste zijvak: {max(readings):.1%}")
        if sum(value > .25 for value in readings) >= 2:
            raise ValueError(f"HEAT {metres} m: te veel donkere rook naast het doel")
    if (folder / "heat-175-side-6.png").exists():
        check_side(folder)


if __name__ == "__main__":
    (check_turret if "--turret" in sys.argv else check)(Path(sys.argv[1]))
