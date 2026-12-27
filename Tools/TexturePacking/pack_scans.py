"""Packs scans from C:/Users/schum/Lamario_Scans (Poly Haven, CC0) the way the shaders read them:
   X_CH = colour + height, X_NOS = normal x, normal y, occlusion, smoothness."""
import os, sys, numpy as np
from PIL import Image
S = "C:/Users/schum/Lamario_Scans/"; P = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/Ground/Textures/"); N = 2048
def im(k, part, mode):
    for q in ("4k",):
        for e in ("jpg", "png"):
            f = f"{S}{k}/{k}_{part}_{q}.{e}"
            if os.path.exists(f):
                i = Image.open(f)
                if mode == "L" and i.mode.startswith("I"): return np.asarray(i.resize((N, i.size[1] * N // i.size[0]), Image.BOX) if 0 else Image.fromarray((np.asarray(i).astype(np.float32) / 257).astype(np.uint8)).resize((N, N), Image.BOX)).astype(np.float32) / 255
                return np.asarray(i.convert(mode).resize((N, N), Image.BOX)).astype(np.float32) / 255
    raise FileNotFoundError(k + part)
def pack(k, name, grey=0., gain=(1, 1, 1), bump=1.):
    c = im(k, "diff", "RGB") ** 2.2; l = (c @ np.array([.3, .55, .15]))[..., None]; c = np.clip((c * (1 - grey) + l * grey) * gain, 0, 1) ** (1 / 2.2)
    h = im(k, "disp", "L"); lo, hi = np.percentile(h, [.3, 99.7]); h = np.clip((h - lo) / (hi - lo), 0, 1)
    n = im(k, "nor_gl", "RGB") * 2 - 1; n = n / np.maximum(n[..., 2:3], .2) * [bump, bump, 1]; n /= np.linalg.norm(n, axis=-1, keepdims=True)
    try: a = im(k, "ao", "L")
    except FileNotFoundError: a = np.ones_like(h)
    s = 1 - im(k, "rough", "L")
    o = lambda x: (np.clip(x, 0, 1) * 255 + .5).astype(np.uint8)
    Image.fromarray(o(np.dstack([c, h])), "RGBA").save(P + name + "_CH.png", compress_level=4)
    Image.fromarray(o(np.dstack([n[..., 0] * .5 + .5, n[..., 1] * .5 + .5, a, s])), "RGBA").save(P + name + "_NOS.png", compress_level=4)
    print(name, "mean colour", (c.reshape(-1, 3).mean(0)).round(2), "height", h.mean().round(2))
SETS = {"Cliff": ("rock_face_03", .72, (.66, .69, .68), 1.2), "Lichen": ("mossy_rock", .1, (.80, .80, .74), 1.), 
        "BarkMaple": ("trident_maple_bark", .25, (1.0, 1.0, 1.0), 1.2), "BarkOak": ("jolcham_oak_bark_01", 0., (1, 1, 1), 1.2), "BarkOld": ("bark_brown_02", .1, (.8, .8, .8), 1.2), "BarkPine": ("pine_bark", .3, (.8, .8, .8), 1.2), "BarkZelkova": ("japanese_zelkova_bark", .5, (.62, .64, .66), 1.2),
        "Leaves": ("leaves_forest_ground", .35, (.55, .52, .48), 1.), "ForestMud": ("mud_forest", .1, (.9, .9, .9), 1.)}
for n in (sys.argv[1:] or SETS): pack(SETS[n][0], n, *SETS[n][1:])
