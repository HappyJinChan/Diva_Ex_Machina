using System;
using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// HordeBoneBaker 的輸出：骨頭貼圖和每個 clip 在貼圖裡的位置。
    /// 雜兵 prefab 上的 HordeAnimationAuthoring 引用它，bake 成 HordeAnimClipsBlob。
    /// </summary>
    [CreateAssetMenu(menuName = "Diva Ex Machina/Horde/Anim Set", fileName = "HordeAnimSet")]
    public class HordeAnimSet : ScriptableObject
    {
        [Serializable]
        public class Clip
        {
            public string name;
            public int startRow;
            public int frameCount;
            public float frameRate = 30f;
            public bool loop;
        }

        public Texture2D boneTexture;
        public int boneCount;
        public Clip[] clips = Array.Empty<Clip>();

        [Header("Clip roles（clips 的索引，-1 = 沒有）")]
        public int idleClip = -1;
        public int runClip = -1;
        public int attackClip = -1;
        public int staggerClip = -1;

        [Tooltip("Run clip 以 1 倍速播放時對應的移動速度（公尺/秒）。")]
        [Min(0.1f)] public float runSpeed = 6f;
    }
}
