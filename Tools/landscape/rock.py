# Third step: the cliffs as solid rock. A distance field around the steep faces takes the shape of scanned cliffs (wall.py), laid on
# from four sides and folded, and is turned into meshes of 0.5 m (the shader adds the rest of the same scan). Writes rock.bin.
from common import *
import struct
from skimage.measure import marching_cubes
z = np.load(os.path.join(D, 'rock.npz')); h = z['h']; core = z['core']; 
# Scraps of turf in the middle of a face, and slivers between two faces, are rock too.
core = nd.binary_closing(np.pad(core, 8), structure=nd.generate_binary_structure(2, 1), iterations=3)[8:-8, 8:-8] | core
lab, k = nd.label(~core); core |= np.isin(lab, np.flatnonzero(np.bincount(lab.ravel(), minlength=k + 1) < 140)) & ~core
inside = np.minimum(nd.distance_transform_edt(~core), z['inside'].max()) - nd.distance_transform_edt(core)      # metres to the rock, negative within it
C = .5; S = 48                                             # cell, tile (m)

@njit(cache=True)
def hsh(a, b, c, s):
    x = np.uint32(a * 73856093) ^ np.uint32(b * 19349663) ^ np.uint32(c * 83492791) ^ np.uint32(s * 2654435761)
    x ^= x >> np.uint32(13); x = np.uint32(x * np.uint32(1274126177)); x ^= x >> np.uint32(16); return (x & np.uint32(0xffffff)) / 16777215.
@njit(cache=True)
def vn(x, y, z, s):
    a = int(np.floor(x)); b = int(np.floor(y)); c = int(np.floor(z)); u = x - a; v = y - b; w = z - c
    u = u*u*(3-2*u); v = v*v*(3-2*v); w = w*w*(3-2*w); r = 0.
    for i in range(2):
        for j in range(2):
            for k in range(2): r += hsh(a+i, b+j, c+k, s) * (u if i else 1-u) * (v if j else 1-v) * (w if k else 1-w)
    return r * 2 - 1
@njit(cache=True)
def blocks(x, y, z, s, kx, ky, kz):
    """Value noise whose steps are steep: every cell is a block with flat sides, k = how steep"""
    a = int(np.floor(x)); b = int(np.floor(y)); c = int(np.floor(z)); u = x - a; v = y - b; w = z - c
    u = min(max((u - .5) * kx + .5, 0.), 1.); v = min(max((v - .5) * ky + .5, 0.), 1.); w = min(max((w - .5) * kz + .5, 0.), 1.); r = 0.
    for i in range(2):
        for j in range(2):
            for k in range(2): r += hsh(a+i, b+j, c+k, s) * (u if i else 1-u) * (v if j else 1-v) * (w if k else 1-w)
    return r * 2 - 1
WALL = np.fromfile(os.path.join(D, 'wall.f32'), '<f4').reshape(256, 512)      # 8 a metre, row 0 = bottom, periodic
@njit(cache=True)
def wall(W, u, v):
    x = u * 8 - .5; y = v * 8 - .5; i = int(np.floor(x)); j = int(np.floor(y)); a = x - i; b = y - j
    return (W[j % 256, i % 512]*(1-a) + W[j % 256, (i+1) % 512]*a)*(1-b) + (W[(j+1) % 256, i % 512]*(1-a) + W[(j+1) % 256, (i+1) % 512]*a)*b
@njit(cache=True)
def warp(x, y, z):
    """Where on the scanned wall a point lies: how far it is moved along and up. The beds dip one way over the island and are folded."""
    du = 5.5 * vn(x / 37, y / 19, z / 37, 21) + 1.1 * vn(x / 9, y / 7, z / 9, 22)
    dv = .13 * x + .07 * z + 4.5 * vn(x / 61, 0., z / 61, 3) + 1.5 * vn(x / 17, y / 21, z / 17, 4) + .45 * vn(x / 5.5, y / 6, z / 5.5, 5)
    return du, dv
@njit(cache=True)
def disp(W, x, y, z, a):
    """a: direction the slope faces, 0..4 = half a turn (four sides are enough: a wall from behind is the same wall)"""
    du, dv = warp(x, y, z); k = int(a); f = a - k; f = min(max((f - .5) * 3.2 + .5, 0.), 1.); f = f * f * (3 - 2 * f); r = 0.
    for q in range(2):
        w = f if q else 1 - f
        if w <= 0: continue
        g = ((k + q) % 4) * .7853981634; r += w * wall(W, -np.sin(g) * x + np.cos(g) * z + du + 17.3 * ((k + q) % 4), y + dv)
    t = y + dv; big = blocks((x * .82 + z * .57 + du) / 9.3, t / 5.6, (-x * .57 + z * .82 + du) / 7.7, 11, 6., 5., 5.)
    d = .92 * r + .62 * big + .95 * vn(x / 16, y / 14, z / 16, 15)
    return d if d > 0 else 1.25 * np.tanh(d / 1.25)                         # hollows stay shallower than bosses stand out, so no crest is eaten through
@njit(cache=True)
def bil(a, x, z):
    i = min(max(int(x), 0), a.shape[1] - 2); j = min(max(int(z), 0), a.shape[0] - 2); u = x - i; v = z - j
    return (a[j,i]*(1-u) + a[j,i+1]*u)*(1-v) + (a[j+1,i]*(1-u) + a[j+1,i+1]*u)*v
@njit(parallel=True, cache=True)
def field(W, h, cs, ins, mx, mz, x0, y0, z0, nx, ny, nz):
    f = np.empty((nx, ny, nz), np.float32)
    for i in prange(nx):
        x = x0 + i * .5
        for k in range(nz):
            z = z0 + k * .5; g = bil(h, x + 1000, z + 1000); c = bil(cs, x + 1000, z + 1000); q = bil(ins, x + 1000, z + 1000)
            w = min(max((5.2 - q) / 4.4, 0.), 1.); w = w * w * (3 - 2 * w)
            facing = (np.arctan2(bil(mz, x + 1000, z + 1000), bil(mx, x + 1000, z + 1000)) / .7853981634) % 4
            for j in range(ny):
                y = y0 + j * .5; e = (y - g) * c
                if abs(e) >= 5.: f[i, j, k] = e + (1 - w) * 1.5; continue
                d = disp(W, x, y, z, facing) * (.25 + .75 * w) + .15 * w
                if q < 1.:                                              # at its rim the rock always stands out of the turf, never behind it
                    rim = min(max((q + 3.5) / 2.5, 0.), 1.); d = d + (max(d, .12) - d) * rim
                f[i, j, k] = e + (1 - w) * 1.5 - d
    return f
hs = nd.map_coordinates(h, np.meshgrid(np.arange(N), np.arange(N), indexing='ij'), order=1); gy, gx = np.gradient(nd.gaussian_filter(h, 1.6))
cs = 1 / np.sqrt(1 + gx * gx + gy * gy)
my, mx = np.gradient(nd.gaussian_filter(h, 7.)); q = np.hypot(mx, my) + 1e-6; mx = -mx / q; mz = -my / q      # the way the whole slope faces, small features ignored
@njit(parallel=True, cache=True)
def place(p, mx, mz):
    o = np.empty((len(p), 4), np.float32)
    for i in prange(len(p)):
        x, y, z = p[i]; du, dv = warp(x, y, z); o[i, 0] = du; o[i, 1] = dv; o[i, 2] = bil(mx, x + 1000, z + 1000); o[i, 3] = bil(mz, x + 1000, z + 1000)
    return o
out = []; tot = 0; area = 0
for tz in range(-1000, 1000, S):
    for tx in range(-1000, 1000, S):
        I = slice(tx + 1000, min(tx + 1000 + S + 1, N)); J = slice(tz + 1000, min(tz + 1000 + S + 1, N))
        near = inside[J, I] < 5.4
        if not near.any(): continue
        lo = np.floor(h[J, I][near].min() - 4.5); hi = np.ceil(h[J, I][near].max() + 4.5)
        M = 12                                                  # cells beyond the tile, to see what hangs together
        nx = nz = int(S / C) + 1 + 2 * M; ny = int((hi - lo) / C) + 1
        F = field(WALL, h, cs, inside, mx, mz, tx - M * C, lo, tz - M * C, nx, ny, nz)
        # Rock that is joined to the ground nowhere would hang in the air: it goes.
        lab, k = nd.label(F < 0)
        if k > 1:
            fast = np.zeros(k + 1, bool); fast[np.unique(lab[F < -2.2])] = True; fast[0] = True
            loose = ~fast[lab]; F[nd.binary_dilation(loose, iterations=1) & (~(F < 0) | loose)] = .3
        F = F[M - 1:-(M - 1), :, M - 1:-(M - 1)]
        if F.min() > 0 or F.max() < 0: continue
        core = F[1:-1, :, 1:-1]
        try: v, t, _, _ = marching_cubes(core, 0.)
        except ValueError: continue
        g = np.stack(np.gradient(F, C), 0); at = (v + [1, 0, 1]).T
        nrm = np.stack([nd.map_coordinates(g[q], at, order=1, mode='nearest') for q in range(3)], 1); nrm /= np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-9
        ao = np.clip(.62 + .55 * (nd.map_coordinates(nd.gaussian_filter(F, 1.6), at, order=1, mode='nearest')) + .28 * nd.map_coordinates(nd.gaussian_filter(F, 4.), at, order=1, mode='nearest'), .12, 1)
        p = v * C + [tx, lo, tz]
        q = nd.map_coordinates(inside, np.stack([p[:, 2] + 1000, p[:, 0] + 1000]), order=1, mode='nearest')
        deep = p[:, 1] < nd.map_coordinates(h, np.stack([p[:, 2] + 1000, p[:, 0] + 1000]), order=1, mode='nearest') - 1.35
        keep = (q[t] < 4.9).any(1) & ~((q[t] > 2.2) & deep[t]).all(1); t = t[keep]
        if len(t) < 60: continue
        used, inv = np.unique(t, return_inverse=True); t = inv.reshape(-1, 3); p, nrm, ao, q = p[used], nrm[used], ao[used], q[used]
        a, b, c = p[t[:, 0]], p[t[:, 1]], p[t[:, 2]]; fn = np.cross(b - a, c - a)
        if (fn * nrm[t[:, 0]]).sum() > 0: pass
        else: t = t[:, ::-1]
        area += np.linalg.norm(fn, axis=1).sum() / 2; tot += len(t)
        out.append((tx, tz, p.astype('<f4'), nrm.astype('<f4'), ao.astype('<f4'), np.clip(q, 0, 9).astype('<f4'), place(p, mx, mz).astype('<f4'), t.astype('<i4')))
with open(os.path.join(D, 'rock.bin'), 'wb') as w:
    w.write(struct.pack('<i', len(out)))
    for tx, tz, p, nn, ao, q, on, t in out:
        w.write(struct.pack('<iiii', tx, tz, len(p), len(t))); [w.write(a.tobytes()) for a in (p, nn, ao, q, on, t)]
np.clip(np.maximum(inside, 0) * 16, 0, 255).astype('u1').tofile(os.path.join(D, 'rock.u8'))
print(len(out), 'tiles', tot, 'triangles', round(area), 'm2 of rock,', os.path.getsize(os.path.join(D, 'rock.bin')) >> 20, 'MB')
