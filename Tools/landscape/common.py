# Makes the land around the existing rivers and lakes: uplift, stream incision (FastScape, Braun & Willett 2013),
# soil creep and landslides, an irregular coast, and the mask of the places where bare rock stands in cliffs.
# Input (from LamarioSurvey.Heights): fresh/level/heights .f32, 2001 x 2001 at 1 m. Output: land.npz, land previews.
import sys, os, numpy as np, time
from numba import njit, prange
from scipy import ndimage as nd
from PIL import Image
D = sys.argv[1]; N = 2001
f = lambda n: np.fromfile(os.path.join(D, n + '.f32'), '<f4').reshape(N, N)
fresh, level, old = f('fresh'), f('level'), f('heights')
rng = np.random.default_rng(7)

def noise(n, wave, cell, seed):
    """smooth noise -1..1, wave in metres"""
    r = np.random.default_rng(seed); k = max(4, int(np.ceil(n * cell / wave)) + 5)
    g = r.uniform(-1, 1, (k, k)); a = np.arange(n) * cell / wave + 1.3
    return nd.map_coordinates(g, np.meshgrid(a, a, indexing='ij'), order=3, mode='reflect') * 1.55
def fbm(n, wave, cell, seed, o=4, gain=.5):
    s = 0; t = 0; g = 1
    for i in range(o): s = s + g * noise(n, wave / 2.03**i, cell, seed + 97 * i); t += g; g *= gain
    return s / t

@njit(cache=True)
def step(h, fixed, U, K, dt, cell, m):
    n = h.shape[0]; T = n * n; H = h.ravel(); F = fixed.ravel()
    rec = np.empty(T, np.int32); L = np.ones(T); cnt = np.zeros(T + 1, np.int32)
    dx = np.array([1, 1, 0, -1, -1, -1, 0, 1]); dy = np.array([0, 1, 1, 1, 0, -1, -1, -1])
    for j in range(n):
        for i in range(n):
            a = j * n + i; rec[a] = a
            if F[a]: continue
            best = 0.
            for k in range(8):
                x = i + dx[k]; y = j + dy[k]
                if x < 0 or y < 0 or x >= n or y >= n: continue
                l = cell * (1.41421356 if k & 1 else 1.); s = (H[a] - H[y * n + x]) / l
                if s > best: best = s; rec[a] = y * n + x; L[a] = l
    for a in range(T): cnt[rec[a] + 1] += 1
    for a in range(T): cnt[a + 1] += cnt[a]
    don = np.empty(T, np.int32); at = cnt[:-1].copy()
    for a in range(T): don[at[rec[a]]] = a; at[rec[a]] += 1
    order = np.empty(T, np.int32); st = np.empty(T, np.int32); q = 0
    for r in range(T):
        if rec[r] != r: continue
        sp = 0; st[sp] = r; sp += 1
        while sp:
            sp -= 1; c = st[sp]; order[q] = c; q += 1
            for d in range(cnt[c], cnt[c + 1]):
                if don[d] != c: st[sp] = don[d]; sp += 1
    A = np.full(T, cell * cell)
    for q in range(T - 1, -1, -1):
        a = order[q]
        if rec[a] != a: A[rec[a]] += A[a]
    UU = U.ravel(); KK = K.ravel()
    for q in range(T):
        a = order[q]
        if F[a]: continue
        H[a] += UU[a] * dt; r = rec[a]
        if r != a:
            c = KK[a] * dt * A[a]**m / L[a]
            if H[a] > H[r]: H[a] = (H[a] + c * H[r]) / (1 + c)
    return A.reshape(n, n)

@njit(parallel=True, cache=True)
def slump(h, fixed, tan, cell, rounds):
    """whatever stands steeper than it can slides down"""
    n = h.shape[0]
    for _ in range(rounds):
        d = np.zeros_like(h)
        for j in prange(1, n - 1):
            for i in range(1, n - 1):
                s = 0.
                for y, x, l in ((0,1,1.),(0,-1,1.),(1,0,1.),(-1,0,1.),(1,1,1.4142),(1,-1,1.4142),(-1,1,1.4142),(-1,-1,1.4142)):
                    q = h[j + y, i + x] - h[j, i]; t = tan[j, i] * cell * l
                    if q > t: s += (q - t)
                    elif q < -t: s += (q + t)
                d[j, i] = s * .11
        for j in prange(n):
            for i in range(n):
                if not fixed[j, i]: h[j, i] += d[j, i]
    return h

def shade(h, cell):
    gy, gx = np.gradient(h, cell); return np.clip(.5 + .5 * (-gx * .75 + gy * .75) / np.sqrt(1 + gx * gx + gy * gy) * 1.25, 0, 1), np.degrees(np.arctan(np.hypot(gx, gy)))

def smooth(a, b, x): t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)

