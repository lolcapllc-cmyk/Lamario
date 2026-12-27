# Makes the land. See common.py for the method.
from common import *
cell = 2.; n = (N - 1) // 2 + 1
F2, L2 = fresh[::2, ::2], level[::2, ::2]
ax = np.arange(n) * cell - 1000; X, Z = np.meshgrid(ax, ax)
wx = X + 95 * fbm(n, 330, cell, 1) + 22 * fbm(n, 80, cell, 2); wz = Z + 95 * fbm(n, 330, cell, 3) + 22 * fbm(n, 80, cell, 4)
rad = (np.abs(wx)**2.5 + np.abs(wz)**2.5)**(1 / 2.5)
coast = 815 - rad + 60 * fbm(n, 260, cell, 5)             # metres inland, roughly
# rivers reach the sea where they are down at its level
for line in open(os.path.join(D, 'rivers.txt')):
    a = line.strip().split(';')
    if a[0] not in ('North Outlet', 'South Outlet'): continue
    for q in a[1:]:
        x, y, z = map(float, q.split(','))
        near = np.exp(-((X - x)**2 + (Z - z)**2) / (2 * 60**2))
        want = 70 if y > -41.7 else None
        if want: coast = np.maximum(coast, want * near * 1.4 - 30 * (1 - near) - 200 * (near < .05))
near = nd.distance_transform_edt(F2 >= 0) * cell
coast = np.where((np.maximum(abs(X), abs(Z)) < 690) & (near < 60), np.maximum(coast, 30 - near * .5), coast)
SEA = -42.; sea = coast < 0
wet = F2 < 1.0
fixed = wet | sea
# starting land: the broad lie of the old hills without their creases
idx = nd.distance_transform_edt(~(F2 < 0), return_distances=False, return_indices=True)
nearest = L2[idx[0], idx[1]]
start = nd.gaussian_filter(old[::2, ::2].astype(float), 26)
h = np.where(sea, SEA, np.where(wet, np.where(F2 < 0, L2, nearest), np.maximum(start, nearest + .5) + rng.uniform(0, .5, (n, n))))
lift = 1 + .75 * fbm(n, 420, cell, 11) + .35 * fbm(n, 130, cell, 12)
meadow = np.sqrt(X * X + Z * Z)
lift *= smooth(55, 210, meadow + 40 * fbm(n, 90, cell, 13)); lift = np.clip(lift, .05, 2.2) * (.25 + .75 * smooth(0, 160, coast))
valley = nd.distance_transform_edt(~wet) * cell                     # broad floors beside the big waters
lift *= .12 + .88 * smooth(4, 75, valley + 22 * fbm(n, 110, cell, 14))
hard = np.exp(.55 * fbm(n, 240, cell, 21) + .35 * fbm(n, 60, cell, 22))
t0 = time.time(); m = .45; dt = 1.; K = .022 / hard; U = lift * .165; Dc = .8
tan = np.clip(.50 + .28 * np.log(hard) + .10 * fbm(n, 45, cell, 23), .36, .95)          # soil lies up to ~27 degrees, bare rock ~43
STEPS = int(sys.argv[2]) if len(sys.argv) > 2 else 260
for s in range(STEPS):
    A = step(h, fixed, U, K, dt, cell, m)
    lap = nd.laplace(h) / cell**2; h = np.where(fixed, h, h + Dc * dt * lap * .9)
    if s % 10 == 9: h = slump(h, fixed, tan, cell, 14)
print('erosion %.0fs' % (time.time() - t0), 'land', h[~sea].min(), h[~sea].max())
sh, sl = shade(h, cell)
im = np.stack([sh] * 3, -1) * [.82, .86, .72]; im[wet] = [.2, .35, .6]; im[sea] = [.16, .28, .5]
im[(sl > 38) & ~fixed] = im[(sl > 38) & ~fixed] * .5 + np.array([1, .6, .1]) * .5
Image.fromarray((im[::-1] * 255).astype('u1')).save(os.path.join(D, 'land1.png'))
print('slope percentiles', np.percentile(sl[~fixed], [10, 50, 75, 90, 99]).round(1), 'heights', np.percentile(h[~sea], [5, 25, 50, 75, 95]).round(1))
np.savez(os.path.join(D, 'land1.npz'), h=h, coast=coast, wet=wet, sea=sea, A=A, hard=hard, nearest=nearest)
