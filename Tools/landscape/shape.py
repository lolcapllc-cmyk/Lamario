# Second step: 1 m detail, banks, beaches, meadow, rock bands. Writes height.r16 (metres = v / 65535 * 220 - 90), coast.r16, rock.npz
from common import *
z = np.load(os.path.join(D, 'land1.npz')); h2, coast2, hard2 = z['h'], z['coast'], z['hard']
def up(a, o=3):
    c = np.arange(N) / 2.; return nd.map_coordinates(a, np.meshgrid(c, c, indexing='ij'), order=o, mode='nearest')
ax = np.arange(N) - 1000.; X, Z = np.meshgrid(ax, ax)
h = up(h2); coast = up(coast2, 1); hard = up(hard2)
wet = fresh < 0
idx = nd.distance_transform_edt(~wet, return_distances=False, return_indices=True); lev = level[idx[0], idx[1]]
h = np.where(fresh < 1.5, np.where(coast > 0, np.maximum(h, lev), h), h)

# ---- rock bands: where hard rock crops out on a steep side, the slope breaks into faces and ledges
gy, gx = np.gradient(nd.gaussian_filter(h, 7)); sl = np.hypot(gx, gy)
band = smooth(.42, .62, sl) * smooth(.95, 1.35, hard * (1 + .35 * fbm(N, 70, 1., 41))) * smooth(9, 20, np.where(fresh > 1e6, 1e3, fresh)) * smooth(5, 14, coast) * smooth(120, 170, np.hypot(X, Z))
band = np.maximum(band, smooth(.5, .7, sl) * smooth(70, 25, coast) * smooth(3, 9, coast) * smooth(.75, 1.1, hard))
tall = 25 + 8 * noise(N, 310, 1., 43)
softly = smooth(45, 8, np.where(fresh > 1e6, 1e3, fresh)); h = h + (nd.gaussian_filter(h, 5) - h) * softly      # valley floors carry no rills
p = (h + 52 + 8 * fbm(N, 95, 1., 42) + 1.6 * fbm(N, 17, 1., 44)) / tall; k = np.floor(p); fr = p - k
# every face has its own length: it dies out, breaks into gullies and starts again elsewhere
broken = np.stack([fbm(N, 120, 1., 400 + 7 * q, 3) for q in range(6)]); broken = np.take_along_axis(broken, np.clip(k, 0, 5).astype(int)[None], 0)[0]
band = band * smooth(-.20, .10, broken)
wide = .11 + .05 * noise(N, 60, 1., 45); a0 = .56 - wide; g = np.where(fr < a0, fr / a0 * .30, np.where(fr < .56 + wide * .3, .30 + (fr - a0) / (wide * 1.3) * .58, .88 + (fr - .56 - wide * .3) / (.44 - wide * .3) * .12))
stepped = h + (k + g - p) * tall
hb = h + (stepped - h) * band
# ---- small relief: hollows, mounds of fallen trees, terracettes
rough = .55 * fbm(N, 22, 1., 51, 3) + .22 * fbm(N, 7, 1., 52, 2)
m = np.random.default_rng(5); mounds = np.zeros((N, N)); c = m.integers(4, N - 4, (26000, 2)); mounds[c[:, 0], c[:, 1]] = m.uniform(-1, 1, len(c)) * m.uniform(.4, 1.6, len(c))
mounds = nd.gaussian_filter(mounds, 1.3) * 5.2
flat = smooth(1.5, 9, np.minimum(np.where(fresh > 1e6, 1e3, fresh), coast * .8))
hb = hb + (rough + mounds * .55) * flat * (1 - .6 * smooth(1.1, 2.2, np.hypot(*np.gradient(hb))))
# ---- banks of fresh water: a low lip, then the land; never lower than the water beside it
e = np.where(fresh > 1e6, 1e4, fresh)
lip = lev + np.clip(e, 0, 3) * .16 + (.30 + .28 * fbm(N, 26, 1., 61)) * smooth(.8, 3.2, e) + e * .03
hb = np.where((e > 0) & (e < 60), lip + (hb - lip) * smooth(1.5, 16, e + 5 * fbm(N, 30, 1., 62)), hb)
hb = np.where((e > 0) & (e < 40) & (coast > 0), np.maximum(hb, lev + np.minimum(e * .3, .4) - np.maximum(0, e - 6) * .25), hb)
# ---- coast: beaches in the bays, rock at the headlands
soft = 1 - smooth(.85, 1.25, hard)
beach = -42 + coast * (.055 + .05 * noise(N, 140, 1., 71)) + .12 * fbm(N, 12, 1., 72)
reach = 10 + 34 * soft
hb = np.where((coast > 0) & (e > 12), beach + (hb - beach) * smooth(.25, 1, coast / reach), hb)
hb = np.where((coast > 0) & (e > 0), np.maximum(hb, -42 + np.minimum(coast * .05, .3)), hb)
d = -coast; bed = -42 - np.where(d < 60, d * .07, 4.2 + (d - 60) * .13) + .5 * fbm(N, 30, 1., 73) * smooth(3, 25, d)
hb = np.where(coast <= 0, np.maximum(bed, -72), hb)
rb = np.maximum(old, lev - np.where(np.where(fresh > 1e6, 0, fresh) < -40, 30, 7.)); rb = np.maximum(rb, lev - .15 + np.minimum(fresh, 0) * .4); sb = np.maximum(rb, -45.5)
hb = np.where(wet, np.where(coast > 0, rb, np.minimum(bed, sb + (bed - sb) * smooth(0, 40, d))), hb)
# ---- the meadow keeps its place; it only gets a natural, slightly uneven floor
r = np.maximum(abs(X), abs(Z)); keep = 1 - smooth(45, 66, r)
und = (.30 * fbm(N, 27, 1., 82, 3) + .06 * noise(N, 5, 1., 83)) * smooth(.8, 7, e)
hb = np.where(wet, hb, hb * (1 - keep) + (old + und) * keep)
beside = nd.grey_dilation(np.where(wet, level, -999.), 3); hb = np.where(~wet & (coast > 0) & (beside > -900), np.maximum(hb, beside + .07), hb)
gy, gx = np.gradient(hb); s1 = np.hypot(gx, gy)
core = (s1 > 1.12) & (e > 5) & (coast > 1); core = nd.binary_opening(core, iterations=1)
lab, cnt = nd.label(nd.binary_dilation(core, iterations=3)); size = nd.sum(core, lab, np.arange(cnt + 1)); core &= size[lab] > 45
inside = nd.distance_transform_edt(~core)
print('cliff area m2', core.sum(), 'pieces', (size > 45).sum(), '| left steep outside', int(((s1 > 1.3) & (inside > 4) & (e > 0)).sum()))
jy, jx = np.nonzero((np.hypot(*np.gradient(hb)) > 2.2) & (inside > 3) & (coast > -40)); print('stray steep spots', list(zip(jx[::max(1,len(jx)//12)] - 1000, jy[::max(1,len(jx)//12)] - 1000)))
sh, sd = shade(hb, 1.)
im = np.stack([sh] * 3, -1) * [.82, .86, .72]; im[fresh < 0] = [.2, .35, .6]; im[coast < 0] = [.16, .28, .5]; im[core] = [.75, .45, .35]
Image.fromarray((im[::-1] * 255).astype('u1')).save(os.path.join(D, 'land2.png'))
print('slopes', np.percentile(sd[(coast > 0) & ~wet], [10, 50, 75, 90, 99]).round(1), 'range', hb.min().round(1), hb.max().round(1), 'jump', np.abs(np.diff(hb)).max().round(2))
q = lambda a: np.clip((a + 90) / 220 * 65535 + .5, 0, 65535).astype('<u2')
q(hb).tofile(os.path.join(D, 'height.r16'))
q(np.where(wet & (coast > 0), lev + 3, hb)).tofile(os.path.join(D, 'coast.r16'))
np.savez(os.path.join(D, 'rock.npz'), h=hb, core=core, inside=inside, old=old, coast=coast, e=e)
