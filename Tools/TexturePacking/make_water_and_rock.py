"""Builds the water ripple normals, the foam mask and the rock ground layer. Run from the project root."""
import numpy as np
from PIL import Image
rng = np.random.default_rng(11)

# --- ripples: a tiling field of wind waves (random phases, k^-3.2 spectrum, weak direction), stored as a normal map
n = 1024
k = np.fft.fftfreq(n, 1.0 / n)
kx, ky = np.meshgrid(k, k)
kk = np.hypot(kx, ky); kk[0, 0] = 1
amp = np.where((kk > 3) & (kk < 170), kk ** -2.35, 0) * np.exp(-(kk / 110) ** 2)
amp *= 0.45 + 0.55 * np.abs(kx / kk) ** 2
h = np.real(np.fft.ifft2(np.fft.fft2(rng.normal(size=(n, n))) * amp))
h += 0.16 * np.sign(h) * np.abs(h) ** 1.5 / h.std() ** 0.5        # crests a little sharper than troughs
gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)); gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0))
s = 0.30 / np.sqrt((gx ** 2 + gy ** 2).mean())
nx, ny = np.clip(-gx * s, -.95, .95), np.clip(gy * s, -.95, .95)      # image rows run down, so y flips once
nz = np.sqrt(np.clip(1 - nx ** 2 - ny ** 2, 0.05, 1))
Image.fromarray((np.stack([nx, ny, nz], -1) * 127.5 + 127.5).round().astype(np.uint8)).save("Assets/Water/WaterRipples.png")

# --- foam: walls between bubbles at several sizes, thinned out by a cloudy mask
def worley(n, cells):
    p = rng.random((cells, cells, 2))
    y, x = np.mgrid[0:n, 0:n] / n * cells
    cx, cy = x.astype(int), y.astype(int)
    d1 = np.full((n, n), 9.0); d2 = d1.copy()
    for oy in (-1, 0, 1):
        for ox in (-1, 0, 1):
            q = p[(cy + oy) % cells, (cx + ox) % cells]
            d = np.hypot(cx + ox + q[..., 0] - x, cy + oy + q[..., 1] - y)
            d2 = np.where(d < d1, d1, np.minimum(d2, d)); d1 = np.minimum(d1, d)
    return d2 - d1
n = 1024
cloud = np.real(np.fft.ifft2(np.fft.fft2(rng.normal(size=(n, n))) * np.where(kk > 1, kk ** -1.7, 0) * np.exp(-(kk / 60) ** 2)))
cloud = np.argsort(np.argsort(cloud.ravel())).reshape(n, n) / n ** 2
foam = np.zeros((n, n))
for cells, w in ((9, .55), (23, .8), (57, 1.0), (120, .8)):
    foam = np.maximum(foam, np.exp(-worley(n, cells) * (3.2 + 4 * (1 - cloud))) * w * (0.35 + 0.65 * cloud))
foam = np.clip(foam * 0.75 + cloud ** 2 * 0.45 - 0.05, 0, 1)
Image.fromarray((foam * 255).astype(np.uint8)).save("Assets/Water/WaterFoam.png")

# --- rock: the scanned cliff face, grain and mineral staining that ship in Unity's Shader Graph samples (Unity Companion Licence)
S = "C:/Program Files/Unity/Hub/Editor/6000.6.12f1/Editor/Data/Resources/PackageManager/BuiltInPackages/com.unity.shadergraph/Samples~/Common/Textures/"
N = 2048
def load(f, n=N): return np.asarray(Image.open(S + f).convert("RGBA").resize((n, n), Image.LANCZOS), float) / 255
def tile(a, k): return np.tile(a[::k, ::k], (k, k) + (1,) * (a.ndim - 2))
macro, micro, stain = load("Rock_Macro_NOS.png"), tile(load("Rock_Micro_NOS.png"), 2), load("Rock_Projection_01.png")
def blur(a, r):
    f = np.fft.fftfreq(N)
    return np.real(np.fft.ifft2(np.fft.fft2(a) * np.exp(-2 * (np.pi * r) ** 2 * (f[:, None] ** 2 + f[None, :] ** 2))))
nx = (macro[..., 0] * 2 - 1) + (micro[..., 0] * 2 - 1) * 0.55
ny = (macro[..., 1] * 2 - 1) + (micro[..., 1] * 2 - 1) * 0.55
f = np.fft.fftfreq(N); fx, fy = np.meshgrid(f, f); d = fx ** 2 + fy ** 2; d[0, 0] = 1
h = np.real(np.fft.ifft2((-1j * fx * np.fft.fft2(-nx) - 1j * fy * np.fft.fft2(ny)) / (2 * np.pi * d)))
h -= blur(h, 260); lo, hi = np.percentile(h, [1, 99]); h = np.clip((h - lo) / (hi - lo), 0, 1)
ao = np.clip(macro[..., 2] * (0.55 + 0.45 * micro[..., 2]) * np.clip(1 - (blur(h, 18) - h) * 1.1, .4, 1), .2, 1)
pale, rust = stain[..., 2], np.clip(stain[..., 0] * 1.2 - 0.35, 0, 1)
c = np.array([.335, .325, .31]) + (pale - pale.mean())[..., None] * np.array([.115, .12, .12])
c = c * (1 - rust[..., None] * .38) + np.array([.42, .31, .20]) * rust[..., None] * .38
c *= (0.62 + 0.38 * ao)[..., None] * (0.88 + 0.24 * h)[..., None] * (0.92 + 0.16 * micro[..., 2])[..., None] * 1.18
nxy = np.stack([nx, ny], -1); nxy /= np.maximum(1, np.hypot(nx, ny) / .97)[..., None]
Image.fromarray((np.dstack([np.clip(c, 0, 1), h]) * 255).round().astype(np.uint8), "RGBA").save("Assets/Ground/Textures/Rock_CH.png")
Image.fromarray((np.clip(np.dstack([nxy * .5 + .5, ao, 0.16 + 0.22 * micro[..., 3]]), 0, 1) * 255).round().astype(np.uint8), "RGBA").save("Assets/Ground/Textures/Rock_NOS.png")
g = np.gradient(blur(h, 2)); print("rock normal vs height: x %.2f y %.2f" % (np.corrcoef(-g[1].ravel(), nx.ravel())[0, 1], np.corrcoef(g[0].ravel(), ny.ravel())[0, 1]), "colour", c.mean((0, 1)).round(2))
