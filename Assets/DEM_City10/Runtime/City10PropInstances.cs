// Diva Ex Machina - 10 m 積木城市：道具（PR- 素材包道具）用 GPU 實例化畫（2026-11-20）。
// 以前道具跟建築合併成同一個網格，一棟可進入的工廠頂點九成以上是道具；材質雖然勾了 Enable GPU Instancing，
// 但整棟只有一個網格，實例化根本沒用上。現在 City10Baker 只把外殼合併，道具改成每種一份網格資產 + 每一件的矩陣，
// 由這個元件同一種道具一次畫完（Graphics.RenderMeshInstanced，一批最多 1023 件）。
// 道具照 100 m 的格子分組：只畫鏡頭 drawDistance 以內的格子（遠處的房間被牆和樓板擋住，只看得到外殼）。
// 沒有碰撞（道具本來就不進碰撞網格）。
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DivaExMachina.City10
{
    [ExecuteAlways]
    public class City10PropInstances : MonoBehaviour
    {
        [Serializable]
        public class PropType
        {
            public Mesh mesh;
            public Material[] materials;        // 一個子網格一個材質
        }

        [Serializable]
        public class Batch
        {
            public int type;
            public int cell;
            public List<Matrix4x4> local = new List<Matrix4x4>();   // 相對這個物件的矩陣（Unity 座標）
        }

        [Serializable]
        public class Cell
        {
            public Bounds bounds;               // 這一格道具的範圍（相對這個物件）
        }

        public List<PropType> types = new List<PropType>();
        public List<Cell> cells = new List<Cell>();
        public List<Batch> batches = new List<Batch>();

        [Tooltip("只畫鏡頭這個距離（公尺）以內的道具格子")]
        [Min(10f)] public float drawDistance = 400f;
        public ShadowCastingMode shadows = ShadowCastingMode.On;

        const int MaxPerCall = 1023;
        Matrix4x4[][] world;                    // 每一批的世界矩陣（物件不動，算一次）
        Bounds[] cellWorld;
        Matrix4x4 builtFor;

        public int Count
        {
            get { int n = 0; foreach (var b in batches) n += b.local.Count; return n; }
        }

        // 每支攝影機要畫之前（遊戲畫面、Scene 視窗都算）才送出實例化繪製，所以編輯器裡不播放也看得到，
        // 而且每支攝影機各自依距離挑格子。
        void OnEnable() { world = null; RenderPipelineManager.beginCameraRendering += Draw; }
        void OnDisable() { RenderPipelineManager.beginCameraRendering -= Draw; }

        void Rebuild()
        {
            var L = transform.localToWorldMatrix;
            builtFor = L;
            world = new Matrix4x4[batches.Count][];
            for (int i = 0; i < batches.Count; i++)
            {
                var src = batches[i].local;
                var dst = new Matrix4x4[src.Count];
                for (int k = 0; k < src.Count; k++) dst[k] = L * src[k];
                world[i] = dst;
            }
            cellWorld = new Bounds[cells.Count];
            for (int c = 0; c < cells.Count; c++) cellWorld[c] = TransformBounds(L, cells[c].bounds);
        }

        static Bounds TransformBounds(Matrix4x4 m, Bounds b)
        {
            var c = m.MultiplyPoint3x4(b.center);
            var e = b.extents;
            var ax = m.GetColumn(0) * e.x; var ay = m.GetColumn(1) * e.y; var az = m.GetColumn(2) * e.z;
            var ext = new Vector3(Mathf.Abs(ax.x) + Mathf.Abs(ay.x) + Mathf.Abs(az.x),
                                  Mathf.Abs(ax.y) + Mathf.Abs(ay.y) + Mathf.Abs(az.y),
                                  Mathf.Abs(ax.z) + Mathf.Abs(ay.z) + Mathf.Abs(az.z));
            return new Bounds(c, ext * 2f);
        }

        void Draw(ScriptableRenderContext ctx, Camera cam)
        {
            if (batches.Count == 0 || cam == null) return;
            if (cam.cameraType != CameraType.Game && cam.cameraType != CameraType.SceneView) return;
            if (world == null || world.Length != batches.Count || transform.localToWorldMatrix != builtFor) Rebuild();
            var eye = cam.transform.position;
            float d2 = drawDistance * drawDistance;
            for (int i = 0; i < batches.Count; i++)
            {
                var bt = batches[i];
                if (bt.type < 0 || bt.type >= types.Count) continue;
                var pt = types[bt.type];
                if (pt.mesh == null || world[i].Length == 0) continue;
                var cb = cellWorld[bt.cell];
                if (cb.SqrDistance(eye) > d2) continue;
                for (int s = 0; s < pt.mesh.subMeshCount && s < pt.materials.Length; s++)
                {
                    if (pt.materials[s] == null) continue;
                    var rp = new RenderParams(pt.materials[s])
                    {
                        camera = cam,
                        worldBounds = cb,
                        shadowCastingMode = shadows,
                        receiveShadows = true,
                        layer = gameObject.layer,
                    };
                    for (int start = 0; start < world[i].Length; start += MaxPerCall)
                        Graphics.RenderMeshInstanced(rp, pt.mesh, s, world[i], Mathf.Min(MaxPerCall, world[i].Length - start), start);
                }
            }
        }
    }
}
