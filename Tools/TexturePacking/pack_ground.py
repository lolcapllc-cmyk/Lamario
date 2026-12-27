"""Builds the ground layers in Assets/Ground/Textures.

Each layer is two textures:
  <Layer>_CH   rgb = colour (sRGB), a = height
  <Layer>_NOS  rg = tangent normal (Y up), b = occlusion, a = smoothness

Turf, Moss, Scree, Pebbles and Mud are packed from the scanned terrain samples that ship inside Unity's own
Shader Graph package (Unity Companion Licence). Litter is made afterwards by make_litter.py.
"""
import os, sys
import numpy as np
from PIL import Image, ImageFilter

EDITOR = sys.argv[1] if len(sys.argv) > 1 else "C:/Program Files/Unity/Hub/Editor/6000.6.12f1"
S = EDITOR + "/Editor/Data/Resources/PackageManager/BuiltInPackages/com.unity.shadergraph/Samples~/"
T, C = S + "Terrain/Textures/", S + "Common/Textures/"
P = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/")
OUT = P + "Ground/Textures/"
os.makedirs(OUT, exist_ok=True)
N = 2048


def load(path, n=N, mode="RGBA"):
    im = Image.open(path).convert("RGBA").convert(mode)
    if im.size != (n, n):
        im = im.resize((n, n), Image.LANCZOS)
    return np.asarray(im).astype(np.float32) / 255


def blur(a, r):
    """Tileable gaussian blur of a single channel."""
    n = a.shape[0]
    fx = np.fft.rfftfreq(n)[None, :]
    fy = np.fft.fftfreq(n)[:, None]
    return np.fft.irfft2(np.fft.rfft2(a) * np.exp(-2 * (np.pi * r) ** 2 * (fx * fx + fy * fy)), s=a.shape).astype(np.float32)


def normal_from_height(h, strength):
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.5 * strength
    dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.5 * strength
    l = 1 / np.sqrt(dx * dx + dy * dy + 1)
    return np.stack([-dx * l, dy * l], -1)   # image rows run down, v runs up


def fix_normal(xy, h):
    """Flip a channel whose slope disagrees with the height map, so every layer is lit from the same side."""
    hb = blur(h, 1.5)
    ref = normal_from_height(hb, 40)
    for c in range(2):
        r = np.corrcoef(ref[..., c].ravel()[::17], blur(xy[..., c], 1.5).ravel()[::17])[0, 1]
        print("   normal %s vs height: %.2f" % ("xy"[c], r))
        if r < -0.05:
            xy[..., c] *= -1
    return xy


def stretch(h):
    lo, hi = np.percentile(h, [1, 99])
    return np.clip((h - lo) / (hi - lo), 0, 1)


def save(name, col, h, nxy, ao, smooth):
    n = col.shape[0]
    smooth = np.broadcast_to(np.asarray(smooth, np.float32), (n, n))
    ch = np.dstack([col, h])
    nos = np.dstack([nxy * 0.5 + 0.5, ao, smooth])
    for suffix, a in (("_CH", ch), ("_NOS", nos)):
        Image.fromarray((np.clip(a, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA").save(OUT + name + suffix + ".png")
    print(name, "colour", (col.reshape(-1, 3).mean(0) * 255).round(), "ao", ao.mean().round(2), "smooth", smooth.mean().round(2))


def scan(name, colour, noh, smooth_path=None, smooth_gain=1.0, smooth_add=0.0):
    print(name)
    m = load(T + noh)
    h = stretch(m[..., 3])
    xy = fix_normal(m[..., :2] * 2 - 1, h)
    s = load(smooth_path)[..., 3] * smooth_gain + smooth_add if smooth_path else np.full(h.shape, 0.15, np.float32)
    save(name, load(colour)[..., :3], h, xy, m[..., 2], s)


scan("Turf", C + "terrain/ground_grass_fells_mossy/ground_grass_fells_mossy_c.png",
     "ground_grass_fells_mossy/ground_grass_fells_mossy_NOH.png", None)
scan("Scree", C + "terrain/ground_rockgrass_fellsdirty/ground_rockgrass_fellsdirty_c.png",
     "ground_rockgrass_fellsdirty/ground_rockgrass_fellsdirty_NOH.png", T + "ground_rockgrass_fellsdirty/ground_rockgrass_fellsdirty_CS.png")
scan("Pebbles", T + "stone_ground/stone_ground_CH.png", "stone_ground/stone_ground_noh.png", T + "stone_ground/stone_ground_cs.png")
scan("Mud", T + "dry_soil/dry_soil_CH.png", "dry_soil/dry_soil_NOH.png", T + "dry_soil/dry_soil_CS.png")

# Moss: colour + occlusion scan, height taken from its occlusion and brightness.
print("Moss")
co = load(C + "Moss_CO.png")
mh = stretch(blur(co[..., 3] * 0.6 + co[..., 1] * 0.4, 1.0))
save("Moss", co[..., :3], mh, fix_normal(load(C + "Moss_N.png")[..., :2] * 2 - 1, mh), co[..., 3], 0.12)
