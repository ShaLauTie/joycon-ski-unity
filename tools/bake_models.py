# 把 GLB 模型轉成遊戲用的 models.bin:三角形 + 調色盤編號(網頁版與 Unity 版共用)
import trimesh, numpy as np, struct, sys, math
try: import fast_simplification as fs
except Exception: fs = None
Q = {'Snow': (0.96, 0.98, 1.0), 'Green': (0.22, 0.47, 0.33), 'DarkGreen': (0.15, 0.38, 0.28), 'Wood': (0.45, 0.31, 0.21), 'Rock': (0.52, 0.54, 0.58), 'White': (0.82, 0.82, 0.78), 'Black': (0.20, 0.20, 0.21)}
NATURE = ['PineTree_Snow_%d' % i for i in range(1, 6)] + ['CommonTree_Snow_1', 'CommonTree_Snow_3', 'BirchTree_Dead_Snow_1', 'BirchTree_Dead_Snow_3'] + ['Rock_Snow_%d' % i for i in range(1, 8)] + ['Bush_Snow_1', 'Bush_Snow_2', 'TreeStump_Snow', 'WoodLog_Snow']
KENNEY = ['grandStandCovered', 'grandStand', 'tent', 'tentClosed', 'barrierRed', 'barrierWhite', 'lightPostLarge', 'bannerTowerRed', 'bannerTowerGreen']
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
# ---------------------------------------------------------------- 程式產生的電動車(車頭朝 +x,單位公尺,不含廠徽)
GLASS, TIRE, HUB, LAMP, TAIL = (0.10, 0.13, 0.17), (0.07, 0.07, 0.08), (0.62, 0.64, 0.68), (0.97, 0.97, 0.92), (0.85, 0.08, 0.08)
def make_car(name, L, W, H, paint, lower, upper, axles, wheel_r, bars=False):
    tris, cols = [], []
    X = lambda f: L / 2 - f * L
    def face(pts, col, center):                       # 把多邊形切成三角形,並讓正面朝外
        for i in range(1, len(pts) - 1):
            a, b, c = np.array(pts[0], float), np.array(pts[i], float), np.array(pts[i + 1], float)
            if np.dot(np.cross(b - a, c - a), (a + b + c) / 3 - center) < 0: b, c = c, b
            tris.append([a, b, c]); cols.append(pal(col))
    def loft(secs, colors):                           # secs: (f, 底高, 頂高, 底半寬, 頂半寬);相鄰兩個斷面之間連成一段
        ring = lambda q: [(X(q[0]), q[1], -q[3]), (X(q[0]), q[2], -q[4]), (X(q[0]), q[2], q[4]), (X(q[0]), q[1], q[3])]
        for i in range(len(secs) - 1):
            r0, r1 = ring(secs[i]), ring(secs[i + 1]); cen = np.mean(np.array(r0 + r1, float), axis=0); col = colors[i] if isinstance(colors, list) else colors
            for k in range(4): face([r0[k], r0[(k + 1) % 4], r1[(k + 1) % 4], r1[k]], col, cen)
            if i == 0: face(r0, col, cen)
            if i == len(secs) - 2: face(r1, col, cen)
    def box(c, sz, col):
        c, h = np.array(c, float), np.array(sz, float) / 2
        p = [c + h * np.array([sx, sy, sz_]) for sx in (-1, 1) for sy in (-1, 1) for sz_ in (-1, 1)]
        for q in ([0, 1, 3, 2], [4, 5, 7, 6], [0, 1, 5, 4], [2, 3, 7, 6], [0, 2, 6, 4], [1, 3, 7, 5]): face([p[i] for i in q], col, c)
    hw = W / 2
    loft([(f, yb, yt, hw * wb, hw * wt) for f, yb, yt, wb, wt in lower], paint)
    loft([(f, yb, yt, hw * wb, hw * wt) for f, yb, yt, wb, wt, _ in upper], [paint if u[5] else GLASS for u in upper][:-1])
    for f in axles:                                   # 輪子:十二邊形的圓柱,外側加一片輪圈
        for sd in (-1, 1):
            zc, n = sd * (hw - 0.11), 12; cen = np.array([X(f), wheel_r, zc])
            ang = [2 * math.pi * i / n for i in range(n)]
            o = [(X(f) + math.cos(a) * wheel_r, wheel_r + math.sin(a) * wheel_r, zc + sd * 0.13) for a in ang]
            i_ = [(x, y, zc - sd * 0.13) for x, y, _ in o]
            for k in range(n): face([o[k], o[(k + 1) % n], i_[(k + 1) % n], i_[k]], TIRE, cen)
            face(o, TIRE, cen); face(i_, TIRE, cen)
            face([(X(f) + math.cos(a) * wheel_r * 0.6, wheel_r + math.sin(a) * wheel_r * 0.6, zc + sd * 0.135) for a in ang], HUB, cen)
    f0, f1 = lower[0], lower[-1]
    if bars:                                          # 整條的頭燈與尾燈
        box((X(0) + 0.01, f0[2] - 0.05, 0), (0.05, 0.05, W * f0[4] * 0.98), LAMP); box((X(1) - 0.01, f1[2] - 0.06, 0), (0.05, 0.05, W * f1[4] * 0.98), TAIL)
    else:
        for sd in (-1, 1):
            box((X(0.015), f0[2] - 0.06, sd * hw * f0[4] * 0.66), (0.10, 0.07, hw * 0.34), LAMP)
            box((X(1) - 0.005, f1[2] - 0.08, sd * hw * f1[4] * 0.62), (0.06, 0.08, hw * 0.46), TAIL)
    tri = np.array(tris)
    models.append((name, float(tri[:, :, 1].max()), float(np.abs(tri[:, :, [0, 2]]).max()), np.array(cols, dtype=np.uint8), tri.astype('<f4')))
    print('%-24s tris %5d  %.2f x %.2f x %.2f m' % (name, len(tri), L, W, tri[:, :, 1].max()))
def sedan(name, L, W, H, paint, hood, belt, cowl, r0, r1, tail, tail_h, wheel_r, axles=(0.17, 0.80), deck=None):
    k = 0.19                                          # 離地高
    lower = [(0, k + 0.12, hood * 0.72, 0.74, 0.70), (0.035, k, hood * 0.90, 0.93, 0.88), (cowl, k, belt, 0.97, 0.95), (0.78, k, belt + 0.04, 0.97, 0.95), (0.965, k + 0.03, (deck or tail_h), 0.94, 0.88), (1, k + 0.14, (deck or tail_h) - 0.16, 0.80, 0.74)]
    upper = [(cowl - 0.03, belt - 0.03, belt - 0.02, 0.93, 0.93, 0), (r0, belt, H, 0.93, 0.74, 0), (r1, belt + 0.02, H - 0.02, 0.93, 0.74, 0), (tail, belt + 0.03, tail_h + 0.01, 0.90, 0.80, 0)]
    make_car(name, L, W, H, paint, lower, upper, axles, wheel_r)
RED, WHITE, BLUE, SILVER, BLACK, ORANGE, STEEL = (0.66, 0.06, 0.09), (0.93, 0.94, 0.95), (0.09, 0.22, 0.52), (0.36, 0.38, 0.41), (0.11, 0.11, 0.13), (0.92, 0.38, 0.06), (0.70, 0.71, 0.73)
#      名稱              長    寬    高    烤漆   引擎蓋 腰線  前擋起點 車頂前 車頂後 車尾   尾高   輪半徑
sedan('ev_roadster',     3.95, 1.85, 1.13, ORANGE, 0.66, 0.80, 0.30,   0.47,  0.60,  0.80, 0.84, 0.33, (0.18, 0.79), deck=0.86)   # 2008 年的初代跑車
sedan('ev_roadster_red', 3.95, 1.85, 1.13, RED,    0.66, 0.80, 0.30,   0.47,  0.60,  0.80, 0.84, 0.33, (0.18, 0.79), deck=0.86)
sedan('ev_sedan_s',      4.98, 1.96, 1.44, WHITE,  0.80, 0.96, 0.27,   0.46,  0.60,  0.97, 1.00, 0.36)                            # 大型掀背轎車
sedan('ev_sedan_s_black',4.98, 1.96, 1.44, BLACK,  0.80, 0.96, 0.27,   0.46,  0.60,  0.97, 1.00, 0.36)
sedan('ev_sedan_3',      4.69, 1.85, 1.44, RED,    0.78, 0.95, 0.24,   0.42,  0.58,  0.90, 1.00, 0.34, deck=1.00)                 # 短車頭的小型轎車
sedan('ev_sedan_3_silver',4.69, 1.85, 1.44, SILVER, 0.78, 0.95, 0.24,  0.42,  0.58,  0.90, 1.00, 0.34, deck=1.00)
sedan('ev_suv_x',        5.04, 2.00, 1.68, WHITE,  0.92, 1.08, 0.24,   0.40,  0.72,  0.97, 1.20, 0.38)                            # 大型休旅車
sedan('ev_suv_y',        4.75, 1.92, 1.62, BLUE,   0.90, 1.05, 0.24,   0.40,  0.66,  0.96, 1.14, 0.37)                            # 中型休旅車
# 不鏽鋼皮卡:側面是一個三角形,車頂最高點在前段,整條的頭燈和尾燈
roof = lambda f: 1.00 + (1.80 - 1.00) * f / 0.38 if f < 0.38 else 1.80 - (1.80 - 1.24) * (f - 0.38) / 0.62
ct_lower = [(0, 0.46, 0.98, 0.96, 0.94), (0.06, 0.36, 1.10, 0.98, 0.97), (0.5, 0.36, 1.14, 0.98, 0.97), (0.97, 0.38, 1.16, 0.98, 0.97), (1, 0.50, 1.14, 0.96, 0.95)]
ct_upper = [(f, 1.10 + 0.04 * f, roof(f) + 0.005, 0.965, 0.90 if 0.05 < f < 0.9 else 0.955, steel) for f, steel in [(0.045, 0), (0.38, 0), (0.62, 1), (0.985, 1)]]
make_car('ev_truck', 5.68, 2.03, 1.80, STEEL, ct_lower, ct_upper, (0.165, 0.79), 0.44, bars=True)

out = bytearray(b'SKM1') + struct.pack('<B', len(palette)) + bytes(v for c in palette for v in c) + struct.pack('<H', len(models))
for name, h, r, idx, tri in models:
    out += struct.pack('<B', len(name)) + name.encode() + struct.pack('<ffI', h, r, len(tri)) + idx.tobytes() + tri.tobytes()
open(sys.argv[1], 'wb').write(out); print('palette', len(palette), 'bytes', len(out), 'tris', sum(len(m[4]) for m in models))
