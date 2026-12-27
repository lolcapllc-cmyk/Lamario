"""Fallen leaves, from the project's own leaf scans, dried by a few months on the ground. Run after pack_ground.py.

  Litter_CH / Litter_NOS        2 m of forest floor (colour + height, normal + occlusion + smoothness)
  FallenLeaves_Color / _Normal  sixteen single leaves (4 x 4), used on the loose leaf models
"""
import os
import numpy as np
from PIL import Image

P = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/")
OUT, F, M = P + "Ground/Textures/", P + "Forest/Textures/", P + "Meadow/Textures/MT_PM_V60_"
N = 2048
rng = np.random.default_rng(11)


def blur(a, r):
    fx, fy = np.fft.rfftfreq(a.shape[1])[None, :], np.fft.fftfreq(a.shape[0])[:, None]
    return np.fft.irfft2(np.fft.rfft2(a) * np.exp(-2 * (np.pi * r) ** 2 * (fx * fx + fy * fy)), s=a.shape).astype(np.float32)


def slopes(h, strength):
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.5 * strength
    dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.5 * strength
    l = 1 / np.sqrt(dx * dx + dy * dy + 1)
    return np.stack([-dx * l, dy * l], -1)


def cut(path, smallest):
    """Every separate whole leaf of a scanned sheet, at full resolution."""
    im = Image.open(path).convert("RGBA")
    a = np.asarray(im.resize((256, 256), Image.BOX))[..., 3] > 60
    seen, out, k = np.zeros_like(a), [], im.size[0] / 256
    for y, x in zip(*np.nonzero(a)):
        if seen[y, x]:
            continue
        stack, pts = [(y, x)], []
        seen[y, x] = True
        while stack:
            c = stack.pop()
            pts.append(c)
            for d in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                q = (c[0] + d[0], c[1] + d[1])
                if 0 <= q[0] < 256 and 0 <= q[1] < 256 and a[q] and not seen[q]:
                    seen[q] = True
                    stack.append(q)
        pts = np.array(pts)
        (y0, x0), (y1, x1) = pts.min(0), pts.max(0)
        w, h = x1 - x0 + 1, y1 - y0 + 1
        if len(pts) < smallest or len(pts) / (w * h) < 0.42 or max(w, h) / min(w, h) > 4.5 or x0 > 250:
            continue
        out.append(im.crop(tuple(int(v * k) for v in (max(x0 - 1, 0), max(y0 - 1, 0), min(x1 + 2, 256), min(y1 + 2, 256)))))
    print(os.path.basename(path), len(out), "leaves")
    return out


TAN, BROWN, DARK, RED, GREY, OCHRE = map(np.array, ([.30, .195, .105], [.170, .095, .045], [.080, .047, .026], [.200, .085, .035], [.165, .128, .092], [.255, .148, .050]))
AGES = [(BROWN, .32), (TAN, .20), (DARK, .20), (GREY, .13), (RED, .08), (OCHRE, .07)]


def dry(leaf, tint, own=0.0):
    """Keeps veins, spots and holes of the scan; swaps the green for the browns of a dead leaf, blotched and darker at the rim."""
    L = np.asarray(leaf).astype(np.float32) / 255
    h, w = L.shape[:2]
    solid = blur((L[..., 3] > 0.5).astype(np.float32), 0.8)
    a = np.clip((solid - 0.62) * 4, 0, 1)                                # one pixel inside the edge, where the scan has no halo
    lin = L[..., :3] ** 2.2
    lum = lin[..., 1] * 0.6 + lin[..., 0] * 0.4
    core = L[..., 3] > 0.9
    lum = np.where(core, lum, np.median(lum[core]))
    lum = np.clip(lum / max(np.median(lum[core]), 1e-4), 0.15, 2.6) ** 0.75
    blotch = blur(rng.standard_normal((h, w)).astype(np.float32), max(3.0, w * 0.07))
    blotch = np.clip(blotch / (blotch.std() + 1e-6) * 0.5 + 0.5, 0, 1)[..., None]
    other = AGES[rng.integers(len(AGES))][0]
    rim = np.clip(blur(core.astype(np.float32), max(2.0, w * 0.04)) * 2 - 1, 0, 1)
    c = (tint * (1 - blotch * 0.45) + other * blotch * 0.45) * (lum * (0.62 + 0.38 * rim))[..., None]
    return np.clip(c * (1 - own) + lin * own, 0, 1), a, lum


def pick():
    return AGES[rng.choice(len(AGES), p=np.array([w for _, w in AGES]))][0] * rng.uniform(0.75, 1.2)


horn = cut(F + "Carpinus_Betulus_LeafA_Cutout.png", 500)
broad = cut(F + "Carpinus_Betulus_Broadleaf_Leaf_Cutout.png", 1500)
maple = cut(M + "Acer_buergerianum_01_Leaf_01_C1.png", 1200)
alder = cut(M + "Alnus_cremastogyne_01_Leaf_01.png", 900)

# ---- sixteen single leaves
C = 512
sheet, bumps = np.zeros((C * 4, C * 4, 4), np.float32), np.zeros((C * 4, C * 4), np.float32)
tints = [BROWN, TAN * 0.7, DARK * 1.2, GREY * 0.7, RED * 0.75, OCHRE * 0.62, BROWN * 0.8, BROWN * 1.1]
chosen = [horn[i % len(horn)] for i in (2, 5, 7, 8, 10, 12, 13)] + broad[:4] + [maple[i % len(maple)] for i in (2, 4, 5)] + [alder[i % len(alder)] for i in (1, 3)]
for i, leaf in enumerate(chosen[:16]):
    k = (C - 20) / max(leaf.size)
    leaf = leaf.resize((int(leaf.size[0] * k), int(leaf.size[1] * k)), Image.LANCZOS)
    c, a, lum = dry(leaf, tints[i % len(tints)], 0.12 if 11 <= i < 14 else 0.0)
    h, w = a.shape
    y0, x0 = (i // 4) * C + (C - h) // 2, (i % 4) * C + (C - w) // 2
    cell = np.s_[(i // 4) * C:(i // 4 + 1) * C, (i % 4) * C:(i % 4 + 1) * C]
    sheet[cell][..., :3] = c[a > 0.5].mean(0)                            # no dark halo in the small mip levels
    s = np.s_[y0:y0 + h, x0:x0 + w]
    sheet[s] = np.dstack([c * a[..., None] + sheet[s][..., :3] * (1 - a[..., None]), a])
    bumps[s] = lum * a
rgb = np.dstack([np.clip(sheet[..., :3], 0, 1) ** (1 / 2.2), sheet[..., 3]])
Image.fromarray((rgb * 255 + 0.5).astype(np.uint8), "RGBA").save(OUT + "FallenLeaves_Color.png")
n = slopes(blur(bumps, 1.2), 3.0)
z = np.sqrt(np.clip(1 - (n ** 2).sum(-1), 0, 1))
Image.fromarray((np.dstack([n * 0.5 + 0.5, z * 0.5 + 0.5]) * 255 + 0.5).astype(np.uint8), "RGB").save(OUT + "FallenLeaves_Normal.png")

# ---- two metres of forest floor
PX = N / 2.08                                                            # pixels per metre
def small(leaves, metres):
    return [l.resize((max(8, int(l.size[0] * metres * PX / max(l.size))), max(8, int(l.size[1] * metres * PX / max(l.size)))), Image.LANCZOS) for l in leaves]
sets = [(small(horn, 0.075), .55), (small(broad, 0.095), .15), (small(maple, 0.07), .15), (small(alder, 0.085), .15)]
odds = np.array([w for _, w in sets])
mud = np.asarray(Image.open(OUT + "Mud_CH.png")).astype(np.float32) / 255
col = mud[..., :3] ** 2.2 * np.array([0.34, 0.28, 0.22])
hgt = mud[..., 3] * 2.0


def lay(c, a, lh):
    hh, ww = a.shape
    iy, ix = np.ix_((rng.integers(N) + np.arange(hh)) % N, (rng.integers(N) + np.arange(ww)) % N)
    under, m = hgt[iy, ix], a > 0.5
    if not m.any():
        return
    nh = np.maximum(np.percentile(under[m], 55) + lh + 1.0, under + 0.25)
    # what lies underneath is in the shadow of the leaf that covers it
    col[iy, ix] = col[iy, ix] * (1 - a[..., None]) + c * a[..., None]
    hgt[iy, ix] = np.where(m, nh, under)


COUNT = 8200
for i in range(COUNT):
    age = i / COUNT                                                      # the oldest lie at the bottom: dark, half rotted
    kind = rng.random()
    if kind < 0.05:                                                      # twigs
        length, wide = int(rng.uniform(0.04, 0.30) * PX), int(rng.choice([0, 0, 1, 1, 2]))
        im = np.zeros((length, length, 4), np.uint8)
        x = np.arange(length)
        y = (length / 2 + np.sin(x / length * rng.uniform(1, 4) + rng.uniform(0, 6)) * length * 0.04).astype(int)
        for o in range(-wide, wide + 1):
            v = 150 - 90 * abs(o) / (wide + 1)
            im[np.clip(y + o, 0, length - 1), x] = (v, v, v, 255)
        im = np.asarray(Image.fromarray(im, "RGBA").rotate(rng.uniform(0, 360), resample=Image.BICUBIC)).astype(np.float32) / 255
        c = (im[..., :1] ** 2.2) * np.array([.62, .40, .24]) * rng.uniform(0.35, 1.0) * (0.4 + 0.6 * age)
        lay(c, np.clip(im[..., 3] * 1.5 - 0.25, 0, 1), np.full(im.shape[:2], rng.uniform(1, 4), np.float32) + im[..., 0] * 3)
        continue
    group = sets[rng.choice(len(sets), p=odds)][0]
    leaf = group[rng.integers(len(group))]
    s = rng.uniform(0.55, 1.15)
    leaf = leaf.resize((max(6, int(leaf.size[0] * s * rng.uniform(0.6, 1))), max(6, int(leaf.size[1] * s))), Image.LANCZOS)
    if kind < 0.30:                                                      # broken pieces
        w, h = leaf.size
        x0, y0 = int(rng.uniform(0, 0.5) * w), int(rng.uniform(0, 0.5) * h)
        leaf = leaf.crop((x0, y0, x0 + max(5, int(w * rng.uniform(0.25, 0.6))), y0 + max(5, int(h * rng.uniform(0.2, 0.5)))))
    leaf = leaf.rotate(rng.uniform(0, 360), expand=True, resample=Image.BICUBIC)
    if min(leaf.size) < 5 or (np.asarray(leaf)[..., 3] > 230).sum() < 12:
        continue
    c, a, lum = dry(leaf, pick(), 0.0)
    c = c * (0.30 + 0.70 * age ** 1.3)
    hh, ww = a.shape
    yy, xx = np.mgrid[0:hh, 0:ww]
    u, v = xx / ww - 0.5, yy / hh - 0.5
    t = rng.normal(0, 4.5, 2)
    b = rng.uniform(0, np.pi)
    across = u * np.cos(b) + v * np.sin(b)
    lay(c, a, (t[0] * u + t[1] * v + rng.uniform(-14, 26) * across ** 2 + lum.clip(0, 2) * 0.5).astype(np.float32))
    if i % 1000 == 999:
        hgt = np.minimum(hgt, blur(hgt, 40) + 10)                        # litter settles, it does not grow towers
ao = np.clip(1 - np.clip(blur(hgt, 4) - hgt, 0, 9) * 0.15 - np.clip(blur(hgt, 14) - hgt, 0, 12) * 0.055, 0.08, 1)
col *= (0.35 + 0.65 * ao[..., None])
d = hgt - blur(hgt, 30)
lo, hi = np.percentile(d, [1, 99])
ch = np.dstack([np.clip(col, 0, 1) ** (1 / 2.2), np.clip((d - lo) / (hi - lo), 0, 1)])
nos = np.dstack([slopes(blur(hgt, 0.8), 0.6) * 0.5 + 0.5, ao, np.full((N, N), 0.2)])
for suffix, x in (("_CH", ch), ("_NOS", nos)):
    Image.fromarray((np.clip(x, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA").save(OUT + "Litter" + suffix + ".png")
print("litter colour (linear)", col.reshape(-1, 3).mean(0).round(3), "ao", ao.mean().round(2))
