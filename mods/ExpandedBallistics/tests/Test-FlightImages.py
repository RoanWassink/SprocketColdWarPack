"""Visibility checks for the fixed 120 mm daylight separation fixture."""
from pathlib import Path
import sys
from PIL import Image, ImageStat


def check(folder):
    for kind in ("apfsds_short", "apfsds_gen4", "apds", "apds_late"):
        for i in range(6):
            with Image.open(folder / f"{kind}-160-split-{i}.png") as shot:
                # The flash used to white out the entire first exposure.
                if ImageStat.Stat(shot.convert("L")).stddev[0] < 4:
                    raise ValueError(f"{kind} frame {i} has no visible detail")

    def flash(mode):
        readings = []
        for i in range(5):
            with Image.open(folder / f"{mode}-heat-160-rear-{i}.png") as image:
                w, h = image.size
                area = image.crop((int(w*.44), int(h*.225), int(w*.89), int(h*.6))).convert("L")
                readings.append(sum(area.histogram()[226:]) / (area.width * area.height))
        return readings

    normal = flash("standard")
    vented = flash("vented")
    print(f"Rear flash coverage, standard {max(normal):.2%}, recoilless {max(vented):.2%}")
    if max(vented[:3]) <= max(normal + vented[-1:]) + .002:
        raise ValueError("Rear flash absent or persistent")


if __name__ == "__main__":
    check(Path(sys.argv[1]))
