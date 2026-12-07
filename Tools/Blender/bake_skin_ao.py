# Diva Ex Machina - 皮膚 AO 陰影位置貼圖（2026-11-27）
# 用法（Windows）：blender -b -P bake_skin_ao.py -- Body.fbx 輸出.png [AO距離m=0.12] [解析度=2048] [白點=0.92] [黑點=0.4]
#   目前用的是預設值（Jin 2026-11-27 選的「AO 強」；0.07 / 0.85 / 0.35 太淡，跟拿掉貼圖看不出差別）。
#   例：blender -b -P bake_skin_ao.py -- Assets/Model/Body.fbx Assets/Material/Texture/SkinToon_AO_ShadePos.png
# 給 UTS 的 _Set_1st_ShadePosition / _Set_2nd_ShadePosition 用：白 = 照一般光照，黑 = 固定畫成陰影。
#   在靜止姿勢下用 Cycles 烘 Body.002 的 AO（只有身體和頭當遮擋物，衣服、頭髮不算，因為會換裝、會動），
#   AO 距離短，只抓胸下、胯下、下巴底下、手指縫這種凹處；亮部推成全白（AO >= 白點 → 1，<= 黑點 → 0，中間 smoothstep）。
#   臉和耳朵（Body_R.001、ears）的 UV 塊塗回全白，不加 AO。UV 邊界往外擴 16 px，避免接縫線。
# 匯入 Unity：Default、sRGB 關、mipmap 開、wrap Clamp、Standalone 格式 BC4（單通道）。
import bpy, sys, numpy as np
args = sys.argv[sys.argv.index('--') + 1:]
src, dst = args[0], args[1]
AODIST = float(args[2]) if len(args) > 2 else 0.12
RES = int(args[3]) if len(args) > 3 else 2048
WHITE = float(args[4]) if len(args) > 4 else 0.92
BLACK = float(args[5]) if len(args) > 5 else 0.4
BAKE, OCCLUDERS, KEEP_WHITE = 'Body.002', {'Body.002', 'Body_R.001', 'ears'}, ['Body_R.001', 'ears']

for o in list(bpy.data.objects): bpy.data.objects.remove(o)
bpy.ops.import_scene.fbx(filepath=src)
for o in bpy.data.objects:
    if o.type == 'MESH': o.hide_render = o.name not in OCCLUDERS

sc = bpy.context.scene
sc.render.engine = 'CYCLES'
sc.cycles.device = 'CPU'
sc.cycles.samples = 256
if sc.world is None: sc.world = bpy.data.worlds.new('W')
sc.world.light_settings.distance = AODIST

img = bpy.data.images.new('SkinAO', RES, RES, alpha=False, float_buffer=True)
img.generated_color = (1, 1, 1, 1)
body = bpy.data.objects[BAKE]
mat = bpy.data.materials.new('BakeMat'); mat.use_nodes = True
node = mat.node_tree.nodes.new('ShaderNodeTexImage'); node.image = img
mat.node_tree.nodes.active = node
body.data.materials.clear(); body.data.materials.append(mat)

for s in bpy.context.view_layer.objects: s.select_set(s == body)
bpy.context.view_layer.objects.active = body
bake = sc.render.bake
bake.margin = 16; bake.margin_type = 'EXTEND'; bake.use_clear = False
bpy.ops.object.bake(type='AO')

a = np.array(img.pixels[:], dtype=np.float32).reshape(RES, RES, 4)[..., 0]   # 從下往上的列
print('AO raw: min %.3f mean %.3f p5 %.3f p50 %.3f' % (a.min(), a.mean(), np.percentile(a, 5), np.percentile(a, 50)))
t = np.clip((a - BLACK) / max(WHITE - BLACK, 1e-4), 0, 1)
v = t * t * (3 - 2 * t)

# 臉、耳朵的 UV 塊塗回白（逐三角形點陣化，再往外擴 2 px）
m = np.zeros((RES, RES), bool)
ys, xs = np.mgrid[0:RES, 0:RES]
for name in KEEP_WHITE:
    me = bpy.data.objects[name].data; uv = me.uv_layers.active.data
    for p in me.polygons:
        pts = [np.array(uv[li].uv[:]) * RES - 0.5 for li in p.loop_indices]
        for k in range(1, len(pts) - 1):
            A, B, C = pts[0], pts[k], pts[k + 1]
            x0, x1 = int(max(min(A[0], B[0], C[0]) - 1, 0)), int(min(max(A[0], B[0], C[0]) + 2, RES))
            y0, y1 = int(max(min(A[1], B[1], C[1]) - 1, 0)), int(min(max(A[1], B[1], C[1]) + 2, RES))
            if x1 <= x0 or y1 <= y0: continue
            X, Y = xs[y0:y1, x0:x1], ys[y0:y1, x0:x1]
            d = (B[1] - C[1]) * (A[0] - C[0]) + (C[0] - B[0]) * (A[1] - C[1])
            if abs(d) < 1e-9: continue
            l1 = ((B[1] - C[1]) * (X - C[0]) + (C[0] - B[0]) * (Y - C[1])) / d
            l2 = ((C[1] - A[1]) * (X - C[0]) + (A[0] - C[0]) * (Y - C[1])) / d
            l3 = 1 - l1 - l2
            e = -0.02
            m[y0:y1, x0:x1] |= (l1 >= e) & (l2 >= e) & (l3 >= e)
for _ in range(2):
    g = m.copy(); g[1:] |= m[:-1]; g[:-1] |= m[1:]; g[:, 1:] |= m[:, :-1]; g[:, :-1] |= m[:, 1:]; m = g
v[m] = 1.0   # v、m 都是從下往上的列（跟 Blender 一樣）

out = bpy.data.images.new('SkinAO_Out', RES, RES, alpha=False, float_buffer=False)
out.colorspace_settings.name = 'Non-Color'
rgba = np.ones((RES, RES, 4), np.float32); rgba[..., 0] = rgba[..., 1] = rgba[..., 2] = v
out.pixels = rgba.ravel()
out.filepath_raw = dst; out.file_format = 'PNG'; out.save()
print('saved %s  <1: %.3f  <0.5: %.3f  face/ear px %d' % (dst, (v < 0.999).mean(), (v < 0.5).mean(), m.sum()))
