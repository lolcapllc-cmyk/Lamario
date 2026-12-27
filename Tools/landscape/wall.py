# The scanned cliffs (LamarioScans.Flatten) woven into one periodic face of 64 x 32 m: Wall_CH (colour, fine relief), Wall_NOS
# (fine normal, occlusion, smoothness) for the shader and wall.f32, the coarse shape, for rock.py.
import sys, os, numpy as np, scipy.ndimage as nd
from PIL import Image
D = sys.argv[1]; R = os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../Logs/Flat/'); OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../Assets/Ground/Textures/')
W, H, P = 4096, 2048, 64; rng = np.random.default_rng(4)
def noise(shape, s, seed):
    n = nd.gaussian_filter(np.random.default_rng(abs(int(seed))).standard_normal(shape), s, mode='wrap'); return n / n.std()
def load(name):
    w, h = [(int(a), int(b)) for n, a, b in (l.split() for l in open(R + 'list.txt')) if n == name][0]
    c = np.fromfile(R + name + '_CD.f32', '<f4').reshape(h, w, 4); n = np.fromfile(R + name + '_N.f32', '<f4').reshape(h, w, 4)      # row 0 = bottom
    d = c[..., 3].astype(np.float64); ok = nd.binary_erosion(nd.binary_opening((d > -900) & (n[..., 2] > .02), iterations=2), iterations=3)
    lab, k = nd.label(ok); ok = nd.binary_fill_holes(lab == np.argmax(np.bincount(lab.ravel())[1:]) + 1)
    d[ok & (d < -900)] = np.nan; bad = np.isnan(d) | ~ok | (n[..., 2] < .02)
    idx = nd.distance_transform_edt(bad, return_distances=False, return_indices=True); d = d[idx[0], idx[1]]; col = np.clip(c[..., :3], 0, 1)[idx[0], idx[1]].astype(np.float64)
    y, x = np.mgrid[0:h, 0:w]; A = np.stack([x[ok], y[ok], np.ones(ok.sum())], 1); q = np.linalg.lstsq(A[::7], d[ok][::7], rcond=None)[0]; lean = q[1]
    d = d - (q[0] * x + q[1] * y + q[2]); d -= .55 * nd.gaussian_filter(d, 4.5 * P)
    nz = np.maximum(n[..., 2], .22); s = np.stack([n[..., 0] / nz, -n[..., 1] / nz + lean * P], -1)[idx[0], idx[1]]; s = np.clip(s, -3, 3)      # dH/dx to the right, dH/dy up
    return col, d, s, ok
MEAN = np.array([.128, .118, .098])
def match(col, ok, keep):
    l = col @ [.3, .55, .15]; base = nd.gaussian_filter(np.where(ok, l, l[ok].mean()), 3.2 * P); col = col * (l[ok].mean() / np.maximum(base, 1e-3))[..., None] ** .55
    m = col[ok].mean(0); l = (col @ [.3, .55, .15])[..., None]; grey = l / l[ok].mean() * MEAN
    return np.clip(grey * (1 - keep) + col / m * MEAN * keep, 0, 1)
C = np.zeros((H, W, 3)); Z = np.zeros((H, W)); S = np.zeros((H, W, 2)); done = np.zeros((H, W))
S1 = {n: load(n) for n in ('coastal_cliff_02', 'mountainside', 'namaqualand_cliff_02', 'namaqualand_cliff_01', 'rock_face_01', 'rock_face_02')}
S1 = {n: (match(c, ok, {'coastal_cliff_02': .8}.get(n, .35)), d, s, ok) for n, (c, d, s, ok) in S1.items()}
def turn(v, deg):
    if not deg: return v
    c, d, s, ok = v; r = lambda a, o=1: nd.rotate(a, deg, axes=(0, 1), reshape=True, order=o, mode='nearest')
    q = np.deg2rad(deg); s = r(s); s = np.stack([s[..., 0] * np.cos(q) + s[..., 1] * np.sin(q), -s[..., 0] * np.sin(q) + s[..., 1] * np.cos(q)], -1)
    return r(c), r(d), s, nd.binary_erosion(nd.rotate(ok.astype(np.float32), deg, axes=(0, 1), order=1, cval=0) > .9, iterations=2)
def lay(name, x0, y0, flip, soft=1.0, raise_=0., deg=0):
    c, d, s, ok = turn(S1[name], deg)
    if flip: c, d, s, ok = c[:, ::-1], d[:, ::-1], s[:, ::-1] * [-1, 1], ok[:, ::-1]
    h, w = d.shape; iy, ix = np.ix_((int(y0 * P) + np.arange(h)) % H, (int(x0 * P) + np.arange(w)) % W)
    e = nd.distance_transform_edt(np.pad(ok, 1))[1:-1, 1:-1] / P; q = int(x0 * 7 + y0 * 31); e = np.where(ok, e - np.maximum(.55 + .42 * noise((h, w), 110, q + 5) + .16 * noise((h, w), 22, q + 6) + .06 * noise((h, w), 6, q + 7), 0) , -1)
    def sm(a, b): t = np.clip((e - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)
    a = np.where(done[iy, ix] > 0, sm(0, 1.1 * soft), sm(-1., -.99) * ok); k = np.where(done[iy, ix] > 0, sm(.38 * soft, .62 * soft), a > 0)
    # where the borders cross, the rock that stands out further wins
    a2 = np.clip(a + np.where(done[iy, ix] > 0, (d + raise_ - Z[iy, ix]) * .35 * 4 * a * (1 - a), 0), 0, 1)
    Z[iy, ix] = Z[iy, ix] * (1 - a2) + (d + raise_) * a2; C[iy, ix] = C[iy, ix] * (1 - k[..., None]) + c * k[..., None]; S[iy, ix] = S[iy, ix] * (1 - k[..., None]) + s * k[..., None]
    done[iy, ix] = np.maximum(done[iy, ix], a)
for row in range(5):
    for x in (0, 38.5): lay('coastal_cliff_02', x + 23.7 * row, row * 6.6 - 1, (row + (x > 0)) % 2 == 1)
D1, D2 = -33, -24        # how far these are turned so that their beds lie level
for n, x, y, f, q in (('mountainside', 4, 2, 0, D1), ('mountainside', 38, 8, 1, D1), ('rock_face_02', 24, 5, 0, D2), ('mountainside', 20, 17, 1, D1), ('mountainside', 52, 21, 0, D1), ('namaqualand_cliff_02', 30, 12, 0, 0), ('rock_face_01', 55, 13, 1, 0),
        ('namaqualand_cliff_02', 3, 22, 1, 0), ('rock_face_02', 38, 25, 1, D2), ('namaqualand_cliff_01', 14, 12, 0, 0), ('rock_face_01', 29, 27, 0, 0), ('rock_face_02', 60, 5, 0, D2)):
    lay(n, x, y, f, 1.4, 0, q)
print('covered', (done > 0).mean().round(3), 'shape', np.percentile(Z, [1, 50, 99]).round(2))
hole = done <= 0
if hole.any(): i = nd.distance_transform_edt(~done.astype(bool), return_distances=False, return_indices=True); Z, C, S = Z[i[0], i[1]], C[i[0], i[1]], S[i[0], i[1]]
Z -= .5 * nd.gaussian_filter(Z, 9 * P, mode='wrap'); Z -= Z.mean()
coarse = nd.gaussian_filter(Z, .24 * P, mode='wrap'); fine = Z - coarse
g = np.stack([(np.roll(coarse, -1, 1) - np.roll(coarse, 1, 1)) * P / 2, (np.roll(coarse, -1, 0) - np.roll(coarse, 1, 0)) * P / 2], -1)
det = np.clip(S - g, -2.2, 2.2); n = np.stack([-det[..., 0], -det[..., 1], np.ones((H, W))], -1); n /= np.linalg.norm(n, axis=-1, keepdims=True)
ao = np.clip(1 - 1.6 * np.maximum(nd.gaussian_filter(Z, .12 * P, mode='wrap') - Z, 0) - .5 * np.maximum(nd.gaussian_filter(Z, .5 * P, mode='wrap') - Z, 0), .15, 1)
o = lambda a: (np.clip(a, 0, 1) * 255 + .5).astype('u1')
Image.fromarray(np.dstack([o(C ** (1 / 2.2)), o(fine / .7 + .5)])[::-1], 'RGBA').save(OUT + 'Wall_CH.png', compress_level=4)
Image.fromarray(np.dstack([o(n[..., 0] * .5 + .5), o(n[..., 1] * .5 + .5), o(ao), o(.12 + (C @ [.3, .55, .15]) * .6)])[::-1], 'RGBA').save(OUT + 'Wall_NOS.png', compress_level=4)
nd.zoom(coarse, .125, order=1, grid_mode=True, mode='grid-wrap').astype('<f4').tofile(os.path.join(D, 'wall.f32')); print('fine', np.percentile(fine, [1, 99]).round(2))
sl = S; light = np.clip(.62 + .5 * (-(-sl[..., 0]) * .5 + -sl[..., 1] * .6) / np.sqrt(1 + (sl ** 2).sum(-1)), 0, 1.2)      # sun from the upper left
rows = [o(C ** (1 / 2.2)), o(np.repeat(((Z + 2.5) / 5)[..., None], 3, 2)), o((C * light[..., None] * ao[..., None] * 1.8) ** (1 / 2.2))]
Image.fromarray(np.vstack([r[::-1] for r in rows])).resize((1400, 2100)).save(os.path.join(D, 'wall.jpg'))
