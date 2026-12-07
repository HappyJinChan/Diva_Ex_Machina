# Diva Ex Machina - 裝甲倒角 + 頂點色遮罩（2026-11-22）
# 輸入原本的裝甲 FBX，輸出 <名稱>_PBR.fbx：
#   每條 35° 以上的硬邊加 4 mm、兩段的倒角（Harden Normals，蒙皮權重照倒角內插保留），
#   頂點色 R = 環境光遮蔽（整套零件一起算，零件之間互相遮）、G = 凸邊（磨亮）、B = 凹處（髒）、A = 1。
# 骨架、物件名稱、UV0、材質槽都不動；Unity 那邊只拿這份的幾何和權重，骨架順序和綁定姿勢沿用原檔。
import bpy, sys, math, numpy as np
args = sys.argv[sys.argv.index('--') + 1:]
src, dst = args[0], args[1]
WIDTH, SEG, ANGLE = 0.004, 2, 35.0

for o in list(bpy.data.objects): bpy.data.objects.remove(o)
bpy.ops.import_scene.fbx(filepath=src)
meshes = [o for o in bpy.data.objects if o.type == 'MESH']
orig = {o.name: (len(o.data.vertices), np.array([v.co[:] for v in o.data.vertices])) for o in meshes}

# 1. 倒角：放在修改器最前面再套用（不然會先算骨架變形）
for o in meshes:
    bpy.context.view_layer.objects.active = o
    for s in bpy.context.view_layer.objects: s.select_set(s == o)
    bv = o.modifiers.new('DEM_Bevel', 'BEVEL')
    bv.width = WIDTH; bv.segments = SEG; bv.limit_method = 'ANGLE'; bv.angle_limit = math.radians(ANGLE)
    bv.harden_normals = True; bv.miter_outer = 'MITER_ARC'
    while o.modifiers[0] != bv: bpy.ops.object.modifier_move_up(modifier=bv.name)
    bpy.ops.object.modifier_apply(modifier=bv.name)

# 2. 烘焙用的暫時材質：放射 = 凸邊、凹處（Cycles 的 pointiness）
sc = bpy.context.scene
sc.render.engine = 'CYCLES'; sc.cycles.device = 'CPU'; sc.cycles.samples = 128
sc.world = sc.world or bpy.data.worlds.new('w')
bm = bpy.data.materials.new('DEM_BakeMask'); bm.use_nodes = True
nt = bm.node_tree; N = nt.nodes; L = nt.links
for n in list(N): N.remove(n)
geo = N.new('ShaderNodeNewGeometry')
cvx = N.new('ShaderNodeMapRange'); cvx.inputs['From Min'].default_value = 0.51; cvx.inputs['From Max'].default_value = 0.58
cav = N.new('ShaderNodeMapRange'); cav.inputs['From Min'].default_value = 0.49; cav.inputs['From Max'].default_value = 0.43
L.new(geo.outputs['Pointiness'], cvx.inputs['Value']); L.new(geo.outputs['Pointiness'], cav.inputs['Value'])
comb = N.new('ShaderNodeCombineColor'); L.new(cvx.outputs['Result'], comb.inputs['Green']); L.new(cav.outputs['Result'], comb.inputs['Blue'])
em = N.new('ShaderNodeEmission'); L.new(comb.outputs['Color'], em.inputs['Color'])
out = N.new('ShaderNodeOutputMaterial'); L.new(em.outputs['Emission'], out.inputs['Surface'])
saved = {}
for o in meshes:
    saved[o.name] = [s.material for s in o.material_slots]
    if not o.material_slots: o.data.materials.append(bm)
    for s in o.material_slots: s.material = bm

def bake(o, kind, attr):
    ca = o.data.color_attributes.get(attr) or o.data.color_attributes.new(attr, 'FLOAT_COLOR', 'CORNER')
    o.data.color_attributes.active_color = ca
    for s in bpy.context.view_layer.objects: s.select_set(s == o)
    bpy.context.view_layer.objects.active = o
    if kind == 'AO':
        bpy.ops.object.bake(type='AO', target='VERTEX_COLORS')
    else:
        bpy.ops.object.bake(type='EMIT', target='VERTEX_COLORS')
    return np.array([c.color[:] for c in ca.data])

sc.world.light_settings.distance = 0.06                                           # AO 的距離：6 cm（零件之間的縫）
for o in meshes:
    ao = bake(o, 'AO', 'DEM_AO')
    ms = bake(o, 'EMIT', 'DEM_Mask')
    col = np.stack([ao[:, 0], ms[:, 1], ms[:, 2], np.ones(len(ao))], 1)
    for a in [a.name for a in o.data.color_attributes]: o.data.color_attributes.remove(o.data.color_attributes[a])
    fin = o.data.color_attributes.new('Col', 'BYTE_COLOR', 'CORNER')
    fin.data.foreach_set('color', np.clip(col, 0, 1).ravel())
    o.data.color_attributes.active_color = fin
    o.data.color_attributes.render_color_index = 0
    # 材質槽還原
    for s, m in zip(o.material_slots, saved[o.name]): s.material = m
    if not saved[o.name]: o.data.materials.clear()
    print(f'{o.name:28s} verts {orig[o.name][0]:5d} -> {len(o.data.vertices):5d}  AO avg {ao[:,0].mean():.2f}  edge {(ms[:,1]>0.5).mean():.2f}  cavity {(ms[:,2]>0.5).mean():.2f}')

# 3. 輸出
bpy.ops.export_scene.fbx(filepath=dst, use_selection=False, object_types={'ARMATURE', 'MESH'}, add_leaf_bones=False,
                         bake_anim=False, mesh_smooth_type='OFF', use_mesh_modifiers=True, colors_type='LINEAR',
                         use_armature_deform_only=False, apply_unit_scale=True, apply_scale_options='FBX_SCALE_NONE')
print('EXPORTED', dst)
