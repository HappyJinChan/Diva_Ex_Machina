# 敵人用的細節貼圖（2026-11-26）：一張 tile = 60 cm，1024 px（約 0.59 mm / px），照 5～10 m 的觀看距離設計
# 用法：python gen_enemy_detail_tex.py Assets/Material/Enemy/PBR/Textures（輸出資料夾，預設目前資料夾）
# 輸出：
#   Enemy_Detail_Mask.png：R = 高度，G = 粗糙度變化，B = 刮痕／掉漆遮罩，A = 邊角掉漆的門檻（均勻分布 0～1，shader 拿凸邊遮罩跟它比）
#   Enemy_Detail_Normal.png：切線空間法線（OpenGL，+Y 向上）
# 注意：Armor.shader 把凹凸強度乘 0.2 / _DetailTile（法線圖的慣例是「照 0.2 m tile 做」），
#   所以這張法線的坡度先乘 TILE / 0.2 = 3 倍，在 tile 0.6 時才會是真實坡度
# 跟裝甲那張（gen_detail_tex.py）的差別：刮痕寬 3～5 mm（5～9 px），10 m 外 mipmap 縮小後還留得下來；
#   數量少、比較長、有幾組平行的拖痕；另外有零星的掉漆塊
import sys, os
import numpy as np
from PIL import Image

OUT = sys.argv[1] if len(sys.argv) > 1 else '.'
N = 1024; TILE = 0.60; px = TILE / N
rng = np.random.default_rng(11)
fx = np.fft.fftfreq(N, d=px); kx, ky = np.meshgrid(fx, fx); k = np.sqrt(kx**2 + ky**2)

def band(lo_m, hi_m, seed):
    r = np.random.default_rng(seed).standard_normal((N, N))
    F = np.fft.fft2(r)
    f_lo, f_hi = 1 / hi_m, 1 / lo_m
    w = np.exp(-((np.log(k + 1e-9) - np.log(np.sqrt(f_lo * f_hi)))**2) / (2 * (np.log(f_hi / f_lo) / 2.5)**2))
    w[0, 0] = 0
    out = np.real(np.fft.ifft2(F * w)); out /= out.std() + 1e-9; return out

def rank01(a):
    # 換成均勻分布 0～1：shader 用 A 當門檻時，「凸邊遮罩 0.3」就剛好掉 30%
    r = np.empty(a.size, np.float32); r[np.argsort(a, axis=None)] = np.linspace(0, 1, a.size, dtype=np.float32)
    return r.reshape(a.shape)

grain = band(0.0015, 0.005, 1)        # 漆面顆粒 1.5～5 mm（裝甲是 0.6～3 mm，這裡一個像素 0.59 mm，太細會變雜訊）
blot = band(0.08, 0.30, 2)            # 大塊的粗糙度變化 8～30 cm
smudge = band(0.02, 0.08, 3)
chipN = band(0.02, 0.07, 4) + 0.3 * band(0.003, 0.01, 5)    # 掉漆的形狀：2～7 cm 的塊，加一點碎邊

scr = np.zeros((N, N), np.float32)
def line(x0, y0, ang, L, w, depth):
    n = int(L / px * 2) + 2
    t = np.linspace(0, 1, n)
    bend = np.sin(t * np.pi) * rng.uniform(-1, 1) * L * 0.04
    xs = (x0 + np.cos(ang) * L * t - np.sin(ang) * bend) / px
    ys = (y0 + np.sin(ang) * L * t + np.cos(ang) * bend) / px
    # 頭尾變細；沿線用低頻雜訊讓深淺不一、偶爾斷掉（刀刮過去不會一樣深）
    taper = np.sin(t * np.pi)**0.4
    ph = rng.uniform(0, 6.28, 3)
    brk = np.clip(0.75 + 0.35 * np.sin(t * 9.1 + ph[0]) + 0.25 * np.sin(t * 23.7 + ph[1]) + 0.15 * np.sin(t * 57.3 + ph[2]), 0, 1)
    r = w / 2 / px * taper
    R = int(np.ceil(w / 2 / px)) + 2
    for dx in range(-R, R + 1):
        for dy in range(-R, R + 1):
            d = np.sqrt(dx * dx + dy * dy)
            v = np.clip(r + 0.5 - d, 0, 1) * depth * brk   # 邊緣 1 px 的抗鋸齒
            xi = (np.round(xs).astype(int) + dx) % N; yi = (np.round(ys).astype(int) + dy) % N
            np.maximum.at(scr, (yi, xi), v.astype(np.float32))

T = TILE
# 主要刮痕：長、寬，10 m 外要看得到
for i in range(10):
    line(rng.uniform(0, T), rng.uniform(0, T), rng.uniform(0, np.pi), rng.uniform(0.10, 0.30), rng.uniform(0.003, 0.005), rng.uniform(0.7, 1.0))
# 平行拖痕（爪痕／擦撞）：3 組，每組 3～4 條
for g in range(3):
    x0, y0, ang = rng.uniform(0, T), rng.uniform(0, T), rng.uniform(0, np.pi)
    L = rng.uniform(0.12, 0.25); gap = rng.uniform(0.008, 0.015)
    for j in range(rng.integers(3, 5)):
        off = (j - 1.5) * gap
        line(x0 - np.sin(ang) * off + np.cos(ang) * rng.uniform(-0.01, 0.01), y0 + np.cos(ang) * off,
             ang + rng.normal(0, 0.03), L * rng.uniform(0.7, 1.0), rng.uniform(0.0025, 0.004), rng.uniform(0.6, 0.95))
# 次要刮痕：中距離才看得到
for i in range(30):
    line(rng.uniform(0, T), rng.uniform(0, T), rng.uniform(0, np.pi), rng.uniform(0.03, 0.10), rng.uniform(0.0012, 0.002), rng.uniform(0.3, 0.6))

# 零星的掉漆塊（不靠邊角，平面上也會有幾塊）：取雜訊最高的約 0.6%
chipR = rank01(chipN)
chips = np.clip((chipR - 0.994) / 0.002, 0, 1)
scr = np.maximum(scr, chips.astype(np.float32))

height = 0.5 + 0.05 * grain - 0.40 * scr + 0.03 * smudge
rough = 0.5 + 0.13 * blot + 0.06 * smudge + 0.20 * scr
edgeA = rank01(chipN)   # 邊角掉漆的門檻：跟零星掉漆同一個雜訊，形狀一致

def u8(a): return (np.clip(a, 0, 1) * 255 + 0.5).astype(np.uint8)
Image.fromarray(np.dstack([u8(height), u8(rough), u8(scr), u8(edgeA)]), 'RGBA').save(os.path.join(OUT, 'Enemy_Detail_Mask.png'))

# 法線（從 8-bit 量化前的高度算，避免台階）
H = height * 0.0008                                # 刮痕深約 0.3 mm
dx = (np.roll(H, -1, 1) - np.roll(H, 1, 1)) / (2 * px) * (TILE / 0.2)
dy = (np.roll(H, -1, 0) - np.roll(H, 1, 0)) / (2 * px) * (TILE / 0.2)
n = np.dstack([-dx, dy, np.ones_like(H)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
Image.fromarray(((n * 0.5 + 0.5) * 255 + 0.5).clip(0, 255).astype(np.uint8)).save(os.path.join(OUT, 'Enemy_Detail_Normal.png'))

tilt = np.degrees(np.arccos(n[..., 2]))
print('scratch coverage >0.5: %.2f%%' % (100 * (scr > 0.5).mean()), ' chips: %.2f%%' % (100 * (chips > 0.5).mean()))
print('normal tilt (before shader /3) max %.1f mean %.2f deg' % (tilt.max(), tilt.mean()))
