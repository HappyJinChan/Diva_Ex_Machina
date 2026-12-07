using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;

namespace DEM.Horde
{
    /// <summary>一個 clip 在骨頭貼圖裡的位置。</summary>
    public struct HordeAnimClip
    {
        public int StartRow;
        public int FrameCount;
        public float FrameRate;
        public bool Loop;

        public float Length => FrameCount / FrameRate;
    }

    /// <summary>動畫表（由 HordeAnimSet bake 成 BlobAsset，同一種雜兵共用一份）。</summary>
    public struct HordeAnimClipsBlob
    {
        public BlobArray<HordeAnimClip> Clips;
        public int IdleClip;
        public int RunClip;
        public int AttackClip;
        public int StaggerClip;
        /// <summary>Run clip 以 1 倍速播放時對應的移動速度（公尺/秒），用來讓腳步跟上實際速度。</summary>
        public float RunSpeed;
    }

    /// <summary>每隻雜兵的動畫狀態（在根 entity 上）。</summary>
    public struct HordeAnimator : IComponentData
    {
        public BlobAssetReference<HordeAnimClipsBlob> Clips;
        public int Clip;
        public float Time;
        public int PrevClip;
        public float PrevTime;
        /// <summary>目前 clip 的權重。換動作時從 0 漲到 1，期間跟上一個 clip 交叉淡入。</summary>
        public float Blend;
        /// <summary>溶解進度 0..1（死亡）。</summary>
        public float Dissolve;
    }

    /// <summary>死亡中：不再移動，播 Stagger 並溶解，溶完由 HordeDeathSystem 刪除。</summary>
    public struct HordeDying : IComponentData
    {
        public float Elapsed;
    }

    /// <summary>
    /// 掛在每個實際會畫的 entity 上（每個 LOD × 每個材質各一個），指回雜兵的根 entity。
    /// HordeSpawnSystem 在 prefab 上補；HordeAnimationSystem 從根讀動畫狀態，寫進這裡的材質覆寫。
    /// </summary>
    public struct HordeRenderPart : IComponentData
    {
        public Entity Root;
    }

    /// <summary>覆寫 Armor.shader 的 _HordeAnimA：(目前 clip 列 0, 列 1, 內插, 目前 clip 權重)。</summary>
    [MaterialProperty("_HordeAnimA")]
    public struct HordeAnimA : IComponentData
    {
        public float4 Value;
    }

    /// <summary>覆寫 Armor.shader 的 _HordeAnimB：(上一個 clip 列 0, 列 1, 內插, 溶解進度)。</summary>
    [MaterialProperty("_HordeAnimB")]
    public struct HordeAnimB : IComponentData
    {
        public float4 Value;
    }
}
