"""Tone, colour and detail statistics of game captures next to real photographs (from the Lamario Photorealism Spec, section 11).
   python Tools/photo/compare.py references/ Captures/Random_20261227_120000/
Matching numbers proves nothing by itself; a large gap shows where to look (darkest 1 % far above the photos = milky shade)."""
import sys, glob, os
import numpy as np
from PIL import Image

def stats(path):
    im = Image.open(path).convert("RGB")
    im = im.resize((960, round(960 * im.height / im.width)), Image.LANCZOS)
    a = np.asarray(im, dtype=float) / 255
    y = a @ [0.2126, 0.7152, 0.0722]
    mx, mn = a.max(2), a.min(2)
    return [*np.percentile(y, [1, 50, 99]), (mx > 0.98).mean(), ((mx - mn) / np.maximum(mx, 1e-6)).mean(), np.abs(np.diff(y, axis=1)).mean()]

names = ["dark_p1", "median", "bright_p99", "clipped", "saturation", "fine_detail"]
for folder in sys.argv[1:3]:
    files = [f for f in glob.glob(os.path.join(folder, "*")) if f.lower().endswith((".png", ".jpg", ".jpeg"))]
    if not files: print(folder, "no pictures"); continue
    med = np.median([stats(f) for f in files], axis=0)
    print(folder, len(files), "images")
    print("  " + "  ".join(f"{n}={v:.3f}" for n, v in zip(names, med)))
