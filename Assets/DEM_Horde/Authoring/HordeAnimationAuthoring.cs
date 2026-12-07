using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// 掛在雜兵 prefab 的根上（跟 HordeUnitAuthoring 一起）。把 HordeAnimSet bake 成 BlobAsset，加上 HordeAnimator。
    /// </summary>
    public class HordeAnimationAuthoring : MonoBehaviour
    {
        public HordeAnimSet animSet;

        private class Baker : Baker<HordeAnimationAuthoring>
        {
            public override void Bake(HordeAnimationAuthoring authoring)
            {
                HordeAnimSet set = authoring.animSet;
                if (set == null || set.clips == null || set.clips.Length == 0) return;
                DependsOn(set);

                var builder = new BlobBuilder(Allocator.Temp);
                ref HordeAnimClipsBlob root = ref builder.ConstructRoot<HordeAnimClipsBlob>();
                BlobBuilderArray<HordeAnimClip> clips = builder.Allocate(ref root.Clips, set.clips.Length);
                for (int i = 0; i < set.clips.Length; i++)
                {
                    HordeAnimSet.Clip c = set.clips[i];
                    clips[i] = new HordeAnimClip
                    {
                        StartRow = c.startRow,
                        FrameCount = Mathf.Max(1, c.frameCount),
                        FrameRate = Mathf.Max(1f, c.frameRate),
                        Loop = c.loop,
                    };
                }

                int Fallback(int index) => index >= 0 && index < set.clips.Length ? index : 0;
                root.IdleClip = Fallback(set.idleClip);
                root.RunClip = Fallback(set.runClip);
                root.AttackClip = Fallback(set.attackClip);
                root.StaggerClip = Fallback(set.staggerClip);
                root.RunSpeed = set.runSpeed;

                BlobAssetReference<HordeAnimClipsBlob> blob = builder.CreateBlobAssetReference<HordeAnimClipsBlob>(Allocator.Persistent);
                builder.Dispose();
                AddBlobAsset(ref blob, out _);

                Entity entity = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent(entity, new HordeAnimator
                {
                    Clips = blob,
                    Clip = root.IdleClip,
                    PrevClip = root.IdleClip,
                    Blend = 1f,
                });
            }
        }
    }
}
