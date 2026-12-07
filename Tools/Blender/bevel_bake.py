# Diva Ex Machina - 裝甲倒角 + 頂點色遮罩（2026-11-22）
# 用法（Windows）：blender -b -P bevel_bake.py -- 輸入.fbx 輸出_PBR.fbx [倒角寬度m=0.003] [AO距離m=0.06]
#   裝甲：預設值。Direwolf：0.015 0.25；Direwolf_Turret：0.012 0.2（寬度要跟 EnemyPBRTool.BevelWidths 一致）
#   敵人輸出放 Assets/Model/Enemy/PBR/，meta 從原檔複製、換 GUID、importAnimation 0、clipAnimations []
# 輸入原本的裝甲 FBX，輸出 <名稱>_PBR.fbx：
#   每條 35° 以上的硬邊加 3 mm（Jin 2026-11-27 選的；4 mm 會吃掉窄的斜切面）、兩段的倒角（平面保持平、倒角是圓的，原本的硬邊保留；蒙皮權重照倒角內插保留），
#   （2026-11-27 以前的輸出倒角寬度只有 1/100，見第 1 步的註解；舊的 _PBR 都要重跑）
#   倒角寬度照每條邊附近的空間縮小（ROOM、MINW），套用後清掉退化面、重複面。
#   頂點色 R = 環境光遮蔽（整套零件一起算，零件之間互相遮）、G = 凸邊（磨亮）、B = 凹處（髒）、A = 1。
# 骨架、物件名稱、UV0、材質槽都不動；Unity 那邊只拿這份的幾何和權重，骨架順序和綁定姿勢沿用原檔。
import bpy, sys, math, numpy as np
args = sys.argv[sys.argv.index('--') + 1:]
src, dst = args[0], args[1]
WIDTH, SEG, ANGLE = float(args[2]) if len(args)>2 else 0.003, 2, 35.0
AODIST = float(args[3]) if len(args)>3 else 0.06
ROOM, MINW = 6, 0.0008      # 相鄰邊要有寬度的 6 倍才倒滿（窄的斜切面不會被吃掉）；縮完窄於 0.8 mm 就不倒

for o in list(bpy.data.objects): bpy.data.objects.remove(o)
bpy.ops.import_scene.fbx(filepath=src)
meshes = [o for o in bpy.data.objects if o.type == 'MESH' and len(o.data.polygons) > 0]   # 只有一個頂點的定位點跳過
orig = {o.name: (len(o.data.vertices), np.array([v.co[:] for v in o.data.vertices])) for o in meshes}

# 1. 倒角：放在修改器最前面再套用（不然會先算骨架變形）
bevel_faces = {}
for o in meshes:
    bpy.context.view_layer.objects.active = o
    for s in bpy.context.view_layer.objects: s.select_set(s == o)
    bv = o.modifiers.new('DEM_Bevel', 'BEVEL')
    # 只倒「兩個面共用」的硬邊：敵人模型有幾條邊被三個以上的面共用（板子疊在一起），在那附近倒角會開出縫
    import bmesh
    bmw = bmesh.new(); bmw.from_mesh(o.data)
    bad = set(v.index for e in bmw.edges if not e.is_manifold for v in e.verts)
    # 每條邊照附近的空間縮小倒角（權重 = 寬度倍率），不用 Blender 的「防止重疊」（2026-11-27）：
    # 那個是整個零件取最小值，一條短邊就把整個零件的倒角壓扁（Leg Armor 全部壓到 0、Waist 剩 0.3 mm）
    osc0 = o.matrix_world.to_scale()[0]
    room = WIDTH * ROOM / osc0
    def wt(e):
        if not (e.is_manifold and e.calc_face_angle() > math.radians(ANGLE)) or any(v.index in bad for v in e.verts): return 0.0
        near = min(nb.calc_length() for v in e.verts for nb in v.link_edges if nb != e)
        near = min(near, e.calc_length())
        w = min(1.0, near / room)
        return w if w * WIDTH >= MINW else 0.0      # 擠到太窄就不倒（不然又是一條極細的面）
    wts = [wt(e) for e in bmw.edges]
    bmw.free()
    attr = o.data.attributes.get('bevel_weight_edge') or o.data.attributes.new('bevel_weight_edge', 'FLOAT', 'EDGE')
    attr.data.foreach_set('value', wts)
    # 原本的硬邊（兩邊的面法線不連續）先記成 sharp_edge，倒角後照著設（Jin 2026-11-27：倒角真的有寬度以後，
    # Harden Normals 會把沒倒角的小角度硬邊抹平，頭盔的稜線不見了）
    me = o.data
    cn = np.array([n.vector[:] for n in me.corner_normals])
    seen_n, sharp = {}, np.zeros(len(me.edges), bool)
    for p in me.polygons:
        ls = list(p.loop_indices)
        for i, li in enumerate(ls):
            e = me.loops[li].edge_index; nx = ls[(i + 1) % len(ls)]
            for lj in (li, nx):
                key = (e, me.loops[lj].vertex_index)
                if key in seen_n and np.dot(seen_n[key], cn[lj]) < 0.9998: sharp[e] = True
                seen_n.setdefault(key, cn[lj])
    sa = me.attributes.get('sharp_edge') or me.attributes.new('sharp_edge', 'BOOLEAN', 'EDGE')
    sa.data.foreach_set('value', sharp)
    # 寬度要換算成物件自己的單位（2026-11-27 修）：FBX 匯入後物件縮放是 0.01（網格是公分），
    # 以前直接給 WIDTH，倒角只有 1/100 寬（4 mm → 0.04 mm），變成一堆極細的三角形，遊戲裡邊緣會出現閃爍的白點
    osc = o.matrix_world.to_scale()[0]
    bv.width = WIDTH / osc; bv.segments = SEG; bv.limit_method = 'WEIGHT'
    bv.harden_normals = False; bv.miter_outer = 'MITER_ARC'; bv.use_clamp_overlap = False
    # 倒角產生的面先給一個暫時的材質編號，套用後才認得出來（凸邊遮罩只寫在倒角面上，見第 2 步）
    # （編號要有真的材質槽，不然會被夾回原本的範圍；沒有材質槽的物件先補一個空的）
    n0 = len(o.data.materials)
    if n0 == 0: o.data.materials.append(None)
    o.data.materials.append(bpy.data.materials.get('DEM_BevelTag') or bpy.data.materials.new('DEM_BevelTag'))
    K = len(o.data.materials) - 1
    bv.material = K
    while o.modifiers[0] != bv: bpy.ops.object.modifier_move_up(modifier=bv.name)
    bpy.ops.object.modifier_apply(modifier=bv.name)
    # 清理：倒角在窄的地方會擠出退化或重複的面（0.01 mm 以內的邊收掉；材質編號、權重、自訂法線都跟著面走）
    # 不用 remove_doubles：原本分開的頂點（硬邊、分開的板子）會被黏起來，硬邊就不見了（Jin 2026-11-27）
    bmc = bmesh.new(); bmc.from_mesh(o.data)
    tol = 0.00001 / osc
    bmesh.ops.dissolve_degenerate(bmc, edges=bmc.edges, dist=tol)
    bmc.verts.ensure_lookup_table(); bmc.verts.index_update()   # 收掉之後編號會亂，要先重編（不然會誤刪一大堆面）
    seen, dup = set(), []
    for f in bmc.faces:
        k = tuple(sorted(v.index for v in f.verts))
        if k in seen: dup.append(f)
        else: seen.add(k)
    if dup: bmesh.ops.delete(bmc, geom=dup, context='FACES_ONLY')
    bmc.to_mesh(o.data); bmc.free()
    mi = np.zeros(len(o.data.polygons), np.int32); o.data.polygons.foreach_get('material_index', mi)
    isbev = mi == K
    bevel_faces[o.name] = isbev.copy()
    # 法線：清掉自訂法線、全部平滑，再用 sharp_edge 決定硬邊 = 原本的硬邊 + 倒角跟原本平面的交界。
    # 結果跟 Harden Normals 一樣（平面是平的、倒角是圓的），但沒倒角的硬邊會留著
    me = o.data
    if me.has_custom_normals: bpy.ops.mesh.customdata_custom_splitnormals_clear()
    me.polygons.foreach_set('use_smooth', np.ones(len(me.polygons), bool))
    sa = me.attributes.get('sharp_edge') or me.attributes.new('sharp_edge', 'BOOLEAN', 'EDGE')
    sv = np.zeros(len(me.edges), bool); sa.data.foreach_get('value', sv)
    ef = {}
    for p in me.polygons:
        for li in p.loop_indices: ef.setdefault(me.loops[li].edge_index, []).append(isbev[p.index])
    for e, fl in ef.items():
        if len(fl) == 2 and fl[0] != fl[1]: sv[e] = True
    sa = me.attributes.get('sharp_edge') or me.attributes.new('sharp_edge', 'BOOLEAN', 'EDGE')
    sa.data.foreach_set('value', sv)
    # 材質編號還原：從相鄰的原始面一圈一圈傳進去（兩段倒角的中間那排只跟倒角面相鄰）
    e2f = {}
    for p in o.data.polygons:
        for ek in p.edge_keys: e2f.setdefault(ek, []).append(p.index)
    todo = set(np.nonzero(isbev)[0].tolist())
    while todo:
        done = {}
        for f in todo:
            for ek in o.data.polygons[f].edge_keys:
                nb = [g for g in e2f[ek] if g != f and g not in todo]
                if nb: done[f] = mi[nb[0]]; break
        if not done:
            for f in todo: mi[f] = 0
            break
        for f, m in done.items(): mi[f] = m
        todo -= set(done)
    o.data.polygons.foreach_set('material_index', mi)
    o.data.materials.pop(index=K)
    if n0 == 0: o.data.materials.pop(index=0)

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

sc.world.light_settings.distance = AODIST
for o in meshes:
    ao = bake(o, 'AO', 'DEM_AO')
    ms = bake(o, 'EMIT', 'DEM_Mask')
    # 凸邊遮罩只留在倒角面上（Jin 2026-11-26）：pointiness 是逐頂點的，大平面的角落頂點就是倒角的邊界，
    # 不清掉的話 G 會沿著整個平面內插，凸邊磨損把整片面刷亮（wolf3 原本 G 中位數 0.55、只有 9% 是 0）
    tot = np.zeros(len(o.data.polygons), np.int32); o.data.polygons.foreach_get('loop_total', tot)
    loop_bev = np.repeat(bevel_faces[o.name], tot)
    ms[~loop_bev, 1] = 0.0
    col = np.stack([ao[:, 0], ms[:, 1], ms[:, 2], np.ones(len(ao))], 1)
    for a in [a.name for a in o.data.color_attributes]: o.data.color_attributes.remove(o.data.color_attributes[a])
    fin = o.data.color_attributes.new('Col', 'BYTE_COLOR', 'CORNER')
    fin.data.foreach_set('color', np.clip(col, 0, 1).ravel())
    o.data.color_attributes.active_color = fin
    o.data.color_attributes.render_color_index = 0
    # 材質槽還原
    for s, m in zip(o.material_slots, saved[o.name]): s.material = m
    if not saved[o.name]: o.data.materials.clear()
    print(f'{o.name:28s} verts {orig[o.name][0]:5d} -> {len(o.data.vertices):5d}  AO avg {ao[:,0].mean():.2f}  edge {(ms[:,1]>0.5).mean():.2f}  cavity {(ms[:,2]>0.5).mean():.2f}'
          f'  bevel faces {bevel_faces[o.name].mean():.2f}  G>0 corners {(ms[:,1]>0.01).mean():.2f}  B>0 corners {(ms[:,2]>0.01).mean():.2f}')

# 3. 輸出
# 骨架末端的 _end 骨頭（原檔就有的葉節點）不當成變形骨頭輸出：原檔的 skin cluster 沒有它們，
# 多了的話 Unity 的 bindposes 數量會對不上（wolf3：25 → 33），Prefab 裡的 SkinnedMeshRenderer 就不能直接換 mesh
for a in [o for o in bpy.data.objects if o.type == 'ARMATURE']:
    for b in a.data.bones:
        if b.name.endswith('_end'): b.use_deform = False
bpy.ops.export_scene.fbx(filepath=dst, use_selection=False, object_types={'ARMATURE', 'MESH'}, add_leaf_bones=False,
                         bake_anim=False, mesh_smooth_type='OFF', use_mesh_modifiers=True, colors_type='LINEAR',
                         use_armature_deform_only=True, apply_unit_scale=True, apply_scale_options='FBX_SCALE_NONE')
print('EXPORTED', dst)
