# 從 gen_tex.py 的高度做 Unity 用的兩張圖（都是 1024、可重複，一個 tile = 20 cm）
#  Armor_Detail_Normal.png：切線空間法線（OpenGL，+Y 向上），Unity 匯入成 Normal map
#  Armor_Detail_Mask.png：R = 高度（備用），G = 粗糙度變化，B = 刮痕遮罩（線性，sRGB 關）
import numpy as np
from PIL import Image
m=np.asarray(Image.open('Armor_Detail_Mask.png')).astype(np.float32)/255
h=m[...,0]
px=0.20/1024
H=h*0.00035                                       # 和 Blender Bump 的 Distance 一樣
dx=(np.roll(H,-1,1)-np.roll(H,1,1))/(2*px)
dy=(np.roll(H,-1,0)-np.roll(H,1,0))/(2*px)
# 圖片的列往下走，貼圖的 V 往上：dy 反號
n=np.dstack([-dx, dy, np.ones_like(h)]); n/=np.linalg.norm(n,axis=2,keepdims=True)
Image.fromarray(((n*0.5+0.5)*255+0.5).clip(0,255).astype(np.uint8)).save('Armor_Detail_Normal.png')
Image.fromarray((m*255+0.5).astype(np.uint8)).save('Armor_Detail_Mask.png')
print('max tilt deg', np.degrees(np.arccos(n[...,2].min())), 'mean', np.degrees(np.arccos(n[...,2])).mean())
