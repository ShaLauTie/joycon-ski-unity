# 把 GLB 模型轉成遊戲用的 models.bin:三角形 + 調色盤編號(網頁版與 Unity 版共用)
import trimesh, numpy as np, struct, sys, math
try: import fast_simplification as fs
except Exception: fs = None
Q = {'Snow': (0.96, 0.98, 1.0), 'Green': (0.22, 0.47, 0.33), 'DarkGreen': (0.15, 0.38, 0.28), 'Wood': (0.45, 0.31, 0.21), 'Rock': (0.52, 0.54, 0.58), 'White': (0.82, 0.82, 0.78), 'Black': (0.20, 0.20, 0.21)}
NATURE = ['PineTree_Snow_%d' % i for i in range(1, 6)] + ['CommonTree_Snow_1', 'CommonTree_Snow_3', 'BirchTree_Dead_Snow_1', 'BirchTree_Dead_Snow_3'] + ['Rock_Snow_%d' % i for i in range(1, 8)] + ['Bush_Snow_1', 'Bush_Snow_2', 'TreeStump_Snow', 'WoodLog_Snow']
KENNEY = ['raceCarRed', 'raceCarGreen', 'raceCarOrange', 'raceCarWhite', 'grandStandCovered', 'grandStand', 'tent', 'tentClosed', 'barrierRed', 'barrierWhite', 'lightPostLarge', 'bannerTowerRed', 'bannerTowerGreen']
MAXTRI = 620
# 第二批(Quaternius 的動物、村莊、營地、雲):顏色是線性值,轉成 sRGB;屋頂改成積雪
BUILD = ['House_1', 'House_2', 'House_3', 'Inn', 'Mill', 'Bell_Tower', 'Stable']
ANIMAL = ['Deer', 'Stag', 'Fox', 'Wolf', 'Husky', 'ShibaInu']
PROPS = ['Well', 'Cart', 'Barrel', 'Hay', 'Bench_1', 'Crate', 'Bonfire_Lit', 'Tent', 'Bonfire_Fire', 'Cloud_1', 'Cloud_2', 'Cloud_3']
LIMIT = dict([(n, 1800) for n in BUILD] + [(n, 800) for n in ANIMAL] + [(n, 400) for n in PROPS])
REMAP = {'RoofTiles': (0.96, 0.98, 1.0), 'Fire': (1.0, 0.55, 0.12), 'Cloud': (1.0, 1.0, 1.0)}
def srgb(v): v /= 255.0; return 1.055 * v ** (1 / 2.4) - 0.055 if v > 0.0031308 else v * 12.92
import os
palette, models = [], []
def pal(c):
    c = tuple(int(round(max(0, min(1, v)) * 255)) for v in c)
    if c not in palette: palette.append(c)
    return palette.index(c)
for name in NATURE + KENNEY + BUILD + ANIMAL + PROPS:
    sc = trimesh.load(('src/%s.glb' if os.path.exists('src/%s.glb' % name) else 'src2/%s.glb') % name, force='scene')
    parts = []
    for node in sc.graph.nodes_geometry:
        T, gname = sc.graph[node]; g = sc.geometry[gname]
        v = trimesh.transformations.transform_points(g.vertices, T); f = np.asarray(g.faces)
        m = g.visual.material; mn = (m.name or '').split('.')[0]
        col = Q[mn] if name in NATURE else REMAP[mn] if (name in LIMIT and mn in REMAP) else tuple(srgb(v_) for v_ in m.baseColorFactor[:3]) if name in LIMIT else tuple(v_ / 255 for v_ in m.baseColorFactor[:3])
        if np.linalg.det(T[:3, :3]) < 0: f = f[:, ::-1]
        parts.append([v, f, pal(col)])
    total = sum(len(p[1]) for p in parts)
    lim = LIMIT.get(name, MAXTRI)
    if (name in NATURE or name in LIMIT) and total > lim and fs:
        for p in parts:
            if len(p[1]) < 40: continue
            tm = trimesh.Trimesh(p[0], p[1], process=True)          # 合併重複頂點後再簡化
            v2, f2 = fs.simplify(np.asarray(tm.vertices, dtype=np.float32), np.asarray(tm.faces), target_reduction=1 - lim / total)
            p[0], p[1] = v2, f2
    tri = np.concatenate([p[0][p[1]] for p in parts]).astype(np.float64)           # (n,3,3)
    idx = np.concatenate([np.full(len(p[1]), p[2], dtype=np.uint8) for p in parts])
    pts = tri.reshape(-1, 3); lo, hi = pts.min(0), pts.max(0)
    off = np.array([0, lo[1], 0]) if name in NATURE or name in ANIMAL else np.array([(lo[0] + hi[0]) / 2, lo[1], (lo[2] + hi[2]) / 2])
    tri -= off
    if name.startswith('raceCar'): tri = tri[:, :, [2, 1, 0]] * np.array([1, 1, -1])  # 車頭轉到 +x(繞 y 轉 90 度)
    pts = tri.reshape(-1, 3)
    area = np.linalg.norm(np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0]), axis=1); keep = area > 1e-9
    tri, idx = tri[keep], idx[keep]
    models.append((name, float(pts[:, 1].max()), float(np.abs(pts[:, [0, 2]]).max()), idx, tri.astype('<f4')))
    print('%-24s tris %5d -> %5d  h %.2f  r %.2f' % (name, total, len(tri), models[-1][1], models[-1][2]))
out = bytearray(b'SKM1') + struct.pack('<B', len(palette)) + bytes(v for c in palette for v in c) + struct.pack('<H', len(models))
for name, h, r, idx, tri in models:
    out += struct.pack('<B', len(name)) + name.encode() + struct.pack('<ffI', h, r, len(tri)) + idx.tobytes() + tri.tobytes()
open(sys.argv[1], 'wb').write(out); print('palette', len(palette), 'bytes', len(out), 'tris', sum(len(m[4]) for m in models))
