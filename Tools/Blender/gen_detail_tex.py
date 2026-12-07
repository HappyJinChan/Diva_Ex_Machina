# 產生細節遮罩 Armor_Detail_Mask.png（R 高度、G 粗糙度、B 刮痕；1024、可重複、一個 tile 20 cm）。之後跑 gen_detail_unity.py 做法線圖
# 可重複的裝甲細節貼圖：一張 tile = 20 cm，1024 px（0.2 mm / px）
# 輸出 Armor_Detail_Mask.png：R = 高度（漆面顆粒 + 刮痕凹陷），G = 粗糙度變化，B = 刮痕遮罩
import numpy as np
from PIL import Image
N=1024; TILE=0.20; px=TILE/N
rng=np.random.default_rng(7)
fx=np.fft.fftfreq(N,d=px); kx,ky=np.meshgrid(fx,fx); k=np.sqrt(kx**2+ky**2)
def band(lo_m,hi_m,seed):
    r=np.random.default_rng(seed).standard_normal((N,N))
    F=np.fft.fft2(r)
    f_lo,f_hi=1/hi_m,1/lo_m
    w=np.exp(-((np.log(k+1e-9)-np.log(np.sqrt(f_lo*f_hi)))**2)/(2*(np.log(f_hi/f_lo)/2.5)**2))
    w[0,0]=0
    out=np.real(np.fft.ifft2(F*w)); out/=out.std()+1e-9; return out
grain=band(0.0006,0.003,1)            # 漆面橘皮顆粒 0.6～3 mm
blot=band(0.03,0.12,2)                # 大塊的粗糙度變化 3～12 cm
smudge=band(0.008,0.03,3)
# 刮痕：細線，會 wrap
scr=np.zeros((N,N),np.float32)
def line(x0,y0,ang,L,w,depth):
    n=int(L/px*1.5)+2
    t=np.linspace(0,1,n)
    xs=(x0+np.cos(ang)*L*t)/px; ys=(y0+np.sin(ang)*L*t)/px
    # 輕微彎曲
    bend=np.sin(t*np.pi)*rng.uniform(-1,1)*L*0.03/px
    xs+= -np.sin(ang)*bend; ys+= np.cos(ang)*bend
    wpx=max(w/px,0.6)
    taper=np.sin(np.clip(t,0,1)*np.pi)**0.5
    for dx in range(-3,4):
        for dy in range(-3,4):
            d=np.sqrt(dx*dx+dy*dy)
            v=np.clip(1-d/(wpx*taper+0.3),0,1)*depth
            xi=(np.round(xs).astype(int)+dx)%N; yi=(np.round(ys).astype(int)+dy)%N
            np.maximum.at(scr,(yi,xi),v.astype(np.float32))
# 主方向一組 + 隨機
for i in range(25):
    base=rng.uniform(0,np.pi) if i%3 else 0.6
    line(rng.uniform(0,TILE),rng.uniform(0,TILE),base+rng.normal(0,0.25),rng.uniform(0.008,0.05),rng.uniform(0.00012,0.0003),rng.uniform(0.3,1.0))
for i in range(90):   # 細微髮絲刮痕
    line(rng.uniform(0,TILE),rng.uniform(0,TILE),rng.uniform(0,np.pi),rng.uniform(0.003,0.015),0.0001,rng.uniform(0.1,0.35))
height=0.5+0.06*grain-0.35*scr+0.03*smudge
rough=0.5+0.13*blot+0.06*smudge+0.25*scr
def u8(a): return (np.clip(a,0,1)*255+0.5).astype(np.uint8)
Image.fromarray(np.dstack([u8(height),u8(rough),u8(scr)])).save('Armor_Detail_Mask.png')
Image.fromarray(u8(height)).save('h.png'); print('ok', height.min(),height.max(),rough.min(),rough.max())
