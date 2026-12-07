using UnityEngine;
using UnityEngine.Rendering;

namespace DivaExMachina.Sky
{
    /// <summary>
    /// 環境粒子：讓空氣「看得見」。掛在場景裡任何一個物件上就好（建議跟 MoonSkyController 放一起）。
    /// 播放時自己建兩組粒子，跟著主攝影機走：
    ///
    /// 1. 浮游粒子（孢子、灰塵）：攝影機周圍一個箱子裡慢慢飄，被風帶著走，加一點亂流。
    ///    顏色 = 霧色往陽光色靠，太陽越亮越偏陽光色；離鏡頭太近的會淡掉，不會糊在鏡頭上。
    /// 2. 地面薄霧：貼著地面、很淡的大片霧團，慢慢旋轉、隨風漂。顏色跟 RenderSettings.fogColor 走，
    ///    所以換地域、晝夜變化時會自動跟著變。用柔和粒子（Soft Particles），跟地面、牆交界不會有硬邊。
    ///
    /// 粒子是世界座標：攝影機移動時粒子留在原地。粒子數量固定、一開始就鋪滿，不靠生成：
    /// 離攝影機超過範圍的，從對面繞回來（像無限重複的格子），靠近範圍邊緣的淡出，所以跑多快都一樣多、看不到跳動。
    /// 地面薄霧是格子加抖動的均勻分布（不是隨機一團一團），每團各自往下找地面，取最低的靜態碰撞體，霧會積在最低處。
    /// 貼圖和材質都在程式裡產生，不需要另外的資產。
    ///
    /// 注意：
    /// · 柔和粒子需要 URP Asset 開 Depth Texture（SSAO 開著的話通常已經有）。沒開的話霧團跟地面交界會是硬邊。
    /// · 建置（Build）時 Shader.Find 找得到 URP 的 Particles/Unlit 才會正常；如果建置版看不到粒子，
    ///   把 "Universal Render Pipeline/Particles/Unlit" 加到 Graphics Settings 的 Always Included Shaders。
    /// </summary>
    [DisallowMultipleComponent]
    public class AmbientParticles : MonoBehaviour
    {
        [Header("跟隨")]
        [Tooltip("留空 = Camera.main")]
        public Camera targetCamera;
        [Tooltip("找地面高度用的圖層（地面薄霧貼著地面）。")]
        public LayerMask groundMask = ~0;

        [Header("風")]
        [Tooltip("風向與風速（公尺 / 秒），兩組粒子共用。")]
        public Vector3 wind = new Vector3(0.35f, 0.04f, 0.15f);

        [Header("浮游粒子（孢子、灰塵）")]
        public bool motes = true;
        [Tooltip("攝影機周圍同時存在幾顆。")]
        [Min(0)] public int moteCount = 900;
        [Tooltip("攝影機周圍的範圍（公尺）。粒子在這個箱子裡循環：從一邊飄出去就從另一邊回來，所以不管跑多快都一樣多。")]
        public Vector3 moteArea = new Vector3(36f, 14f, 36f);
        public Vector2 moteSize = new Vector2(0.025f, 0.07f);
        [Tooltip("亂流強度（公尺 / 秒）。")]
        [Min(0)] public float moteTurbulence = 0.25f;
        [Tooltip("粒子本身的顏色，會再乘上霧色 / 陽光色。")]
        public Color moteTint = new Color(1f, 0.97f, 0.85f, 0.75f);
        [Tooltip("0 = 完全用霧色，1 = 完全用陽光色。")]
        [Range(0, 1)] public float moteSunInfluence = 0.6f;

        [Header("地面薄霧")]
        public bool groundMist = true;
        [Tooltip("攝影機周圍的範圍（公尺，水平）。霧團在這個範圍裡循環，邊緣淡出。")]
        [Min(10f)] public float mistRange = 110f;
        [Tooltip("霧團的間距（公尺）。越小越密、越像一整片。")]
        [Min(2f)] public float mistSpacing = 6f;
        public Vector2 mistSize = new Vector2(14f, 22f);
        [Tooltip("霧團中心離地的高度（公尺）。霧團有一半埋在地下，柔和粒子會把它淡掉，看起來像貼地的一層。")]
        public Vector2 mistHeight = new Vector2(0.2f, 1.2f);
        [Tooltip("每一團的不透明度。很多團疊在一起，所以要很低。沼澤可以高一點，沙漠接近 0。")]
        [Range(0, 0.3f)] public float mistOpacity = 0.035f;
        [Tooltip("霧團顏色 = 霧色 × 這個值。")]
        [Min(0)] public float mistBrightness = 1.05f;
        [Tooltip("霧團跟地面、牆交界多遠開始變淡（公尺）。")]
        [Min(0.01f)] public float mistSoftDistance = 2.5f;

        private ParticleSystem _motes, _mist;
        private Material _moteMat, _mistMat;
        private static Texture2D s_DotTex, s_PuffTex;
        private ParticleSystem.Particle[] _moteBuf, _mistBuf;
        private Vector3[] _mistBase;      // 每團的世界位置（不含風飄的位移）
        private float[] _mistY;            // 每團所在地面的高度（往下打射線，取最低的靜態碰撞體 = 真正的地面，橋下也找得到）
        private Vector3 _mistDrift;        // 風累積的位移

        private static readonly RaycastHit[] s_Hits = new RaycastHit[16];
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        // ------------------------------------------------------------------ 建立

        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            Build();
        }

        private void OnDisable()
        {
            if (_motes != null) Destroy(_motes.gameObject);
            if (_mist != null) Destroy(_mist.gameObject);
            if (_moteMat != null) Destroy(_moteMat);
            if (_mistMat != null) Destroy(_mistMat);
            _motes = _mist = null;
        }

        private void Build()
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null)
            {
                Debug.LogWarning("[AmbientParticles] 找不到 URP Particles/Unlit，粒子沒有建立。");
                return;
            }

            if (motes && moteCount > 0)
            {
                _moteMat = MakeMaterial(shader, DotTexture(), soft: false, softFar: 0f, camNear: 0.3f, camFar: 1.2f);
                _motes = MakeSystem("Ambient Motes", _moteMat, moteCount);

                var vel = _motes.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
                vel.x = wind.x; vel.y = wind.y; vel.z = wind.z;
                var noise = _motes.noise; noise.enabled = true;
                noise.strength = moteTurbulence; noise.frequency = 0.35f; noise.scrollSpeed = 0.15f;
                noise.quality = ParticleSystemNoiseQuality.Low; noise.octaveCount = 1;
                _motes.GetComponent<ParticleSystemRenderer>().maxParticleSize = 0.05f;

                // 一開始就把整個箱子填滿，之後只循環，不再生成
                Vector3 c = CameraPos();
                _moteBuf = new ParticleSystem.Particle[moteCount];
                for (int i = 0; i < moteCount; i++)
                {
                    var p = new ParticleSystem.Particle
                    {
                        position = c + Vector3.Scale(new Vector3(Random.value - 0.5f, Random.value - 0.5f, Random.value - 0.5f), moteArea),
                        startSize = Random.Range(moteSize.x, moteSize.y),
                        startLifetime = 1e6f,
                        remainingLifetime = 1e6f,
                        startColor = Color.white,
                        randomSeed = (uint)Random.Range(1, int.MaxValue),
                    };
                    _moteBuf[i] = p;
                }
                _motes.SetParticles(_moteBuf, moteCount);
                _motes.Play();
            }

            if (groundMist)
            {
                _mistMat = MakeMaterial(shader, PuffTexture(), soft: true, softFar: mistSoftDistance, camNear: 1.0f, camFar: 6f);
                // 格子 + 抖動：分布均勻，不會一團一團的；間距比霧團小很多，疊起來是一整片
                int n = Mathf.Max(1, Mathf.CeilToInt(mistRange / mistSpacing));
                int count = n * n;
                _mist = MakeSystem("Ground Mist", _mistMat, count);
                var r = _mist.GetComponent<ParticleSystemRenderer>();
                r.maxParticleSize = 3f;          // 大片霧團靠近鏡頭時不要被螢幕大小限制縮小
                r.sortMode = ParticleSystemSortMode.Distance;

                Vector3 c = CameraPos();
                _mistBuf = new ParticleSystem.Particle[count];
                _mistBase = new Vector3[count];
                _mistY = new float[count];
                _mistDrift = Vector3.zero;
                int k = 0;
                for (int ix = 0; ix < n; ix++)
                for (int iz = 0; iz < n; iz++, k++)
                {
                    float x = c.x + (ix + 0.5f + (Random.value - 0.5f) * 0.9f) * mistSpacing - mistRange * 0.5f;
                    float z = c.z + (iz + 0.5f + (Random.value - 0.5f) * 0.9f) * mistSpacing - mistRange * 0.5f;
                    _mistBase[k] = new Vector3(x, Random.Range(mistHeight.x, mistHeight.y), z);
                    _mistY[k] = float.NaN;
                    _mistBuf[k] = new ParticleSystem.Particle
                    {
                        position = new Vector3(x, c.y, z),
                        startSize = Random.Range(mistSize.x, mistSize.y),
                        rotation = Random.Range(0f, 360f),
                        angularVelocity = Random.Range(-3f, 3f),
                        startLifetime = 1e6f,
                        remainingLifetime = 1e6f,
                        startColor = Color.white,
                        randomSeed = (uint)Random.Range(1, int.MaxValue),
                    };
                }
                _mist.SetParticles(_mistBuf, count);
                _mist.Play();
            }
        }

        private ParticleSystem MakeSystem(string name, Material mat, int maxParticles)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.startSpeed = 0f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Shape;
            main.maxParticles = maxParticles;
            main.startLifetime = 1e6f;
            var em = ps.emission; em.enabled = false;   // 不靠生成，粒子由這個元件自己擺放、循環
            var sh = ps.shape; sh.enabled = false;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return ps;
        }

        // 照 URP 的 ParticlesUnlit 面板會設的東西設定（半透明、Alpha 混合、可選柔和粒子、鏡頭附近淡出）
        private static Material MakeMaterial(Shader shader, Texture tex, bool soft, float softFar, float camNear, float camFar)
        {
            var m = new Material(shader) { name = "AmbientParticles (Runtime)", hideFlags = HideFlags.DontSave };
            m.SetTexture("_BaseMap", tex);
            m.SetColor(BaseColorId, Color.white);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)RenderQueue.Transparent;
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");

            if (soft)
            {
                m.SetFloat("_SoftParticlesEnabled", 1f);
                m.SetFloat("_SoftParticlesNearFadeDistance", 0f);
                m.SetFloat("_SoftParticlesFarFadeDistance", softFar);
                m.SetVector("_SoftParticleFadeParams", new Vector4(0f, 1f / Mathf.Max(softFar, 0.01f), 0f, 0f));
                m.EnableKeyword("_SOFTPARTICLES_ON");
            }

            m.SetFloat("_CameraFadingEnabled", 1f);
            m.SetFloat("_CameraNearFadeDistance", camNear);
            m.SetFloat("_CameraFarFadeDistance", camFar);
            m.SetVector("_CameraFadeParams", new Vector4(camNear, 1f / Mathf.Max(camFar - camNear, 0.01f), 0f, 0f));
            m.EnableKeyword("_FADING_ON");
            return m;
        }

        // ------------------------------------------------------------------ 每幀

        private Vector3 CameraPos()
        {
            var cam = targetCamera != null ? targetCamera : Camera.main;
            return cam != null ? cam.transform.position : transform.position;
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            var cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;
            Vector3 c = cam.transform.position;

            if (_motes != null) WrapMotes(c);
            if (_mist != null) WrapMist(c);
            UpdateColors();
        }

        // 浮游粒子：位置照常模擬（風 + 亂流），超出攝影機周圍的箱子就從對面繞回來；靠近箱子邊緣的淡出，繞回來時看不到跳動
        private void WrapMotes(Vector3 c)
        {
            int n = _motes.GetParticles(_moteBuf);
            Vector3 half = moteArea * 0.5f;
            for (int i = 0; i < n; i++)
            {
                Vector3 rel = _moteBuf[i].position - c;
                rel.x = Wrap(rel.x, moteArea.x); rel.y = Wrap(rel.y, moteArea.y); rel.z = Wrap(rel.z, moteArea.z);
                _moteBuf[i].position = c + rel;
                float e = Mathf.Min(Edge(rel.x, half.x), Mathf.Min(Edge(rel.y, half.y), Edge(rel.z, half.z)));
                _moteBuf[i].startColor = new Color(1f, 1f, 1f, e);
                _moteBuf[i].remainingLifetime = 1e6f;
            }
            _motes.SetParticles(_moteBuf, n);
        }

        // 地面薄霧：每團有自己的世界位置，跟著風慢慢飄；離攝影機超過半個範圍就繞到對面，並重新找那裡的地面高度
        private void WrapMist(Vector3 c)
        {
            _mistDrift += new Vector3(wind.x, 0f, wind.z) * (0.6f * Time.deltaTime);
            int n = Mathf.Min(_mist.GetParticles(_mistBuf), _mistBase.Length);
            float half = mistRange * 0.5f;
            int rays = 0;
            for (int i = 0; i < n; i++)
            {
                Vector3 b = _mistBase[i];
                float x = b.x + _mistDrift.x, z = b.z + _mistDrift.z;
                float wx = Wrap(x - c.x, mistRange), wz = Wrap(z - c.z, mistRange);
                if (Mathf.Abs(wx - (x - c.x)) > 0.01f || Mathf.Abs(wz - (z - c.z)) > 0.01f)
                {
                    _mistBase[i].x += wx - (x - c.x);
                    _mistBase[i].z += wz - (z - c.z);
                    _mistY[i] = float.NaN;
                }
                float px = c.x + wx, pz = c.z + wz;
                // 每幀最多打 64 條射線，避免一開始全部一起打
                if (float.IsNaN(_mistY[i]) && rays < 64) { _mistY[i] = GroundY(px, pz, c.y); rays++; }
                float gy = float.IsNaN(_mistY[i]) ? c.y - 1.6f : _mistY[i];
                _mistBuf[i].position = new Vector3(px, gy + b.y, pz);
                float e = Mathf.Min(Edge(wx, half), Edge(wz, half));
                _mistBuf[i].startColor = new Color(1f, 1f, 1f, float.IsNaN(_mistY[i]) ? 0f : e);
                _mistBuf[i].remainingLifetime = 1e6f;
            }
            _mist.SetParticles(_mistBuf, n);
        }

        private static float Wrap(float v, float size) => v - size * Mathf.Round(v / size);

        // 離箱子邊緣最後 20% 淡出
        private static float Edge(float v, float half)
        {
            float t = Mathf.Clamp01((half - Mathf.Abs(v)) / (half * 0.2f));
            return t * t * (3f - 2f * t);
        }

        // 從高處往下打射線，取最低的靜態碰撞體（有 Rigidbody 的玩家、敵人不算）：霧積在最低的地面，橋下、坑裡都對
        private float GroundY(float x, float z, float camY)
        {
            Vector3 o = new Vector3(x, camY + 150f, z);
            int n = Physics.RaycastNonAlloc(o, Vector3.down, s_Hits, 400f, groundMask, QueryTriggerInteraction.Ignore);
            float y = float.NaN;
            for (int i = 0; i < n; i++)
            {
                if (s_Hits[i].collider.attachedRigidbody != null) continue;
                if (float.IsNaN(y) || s_Hits[i].point.y < y) y = s_Hits[i].point.y;
            }
            return float.IsNaN(y) ? camY - 1.6f : y;
        }

        private void UpdateColors()
        {
            Color fog = RenderSettings.fogColor;
            Color sunCol = Color.white;
            float sunK = 0f;
            var sun = RenderSettings.sun;
            if (sun != null && sun.isActiveAndEnabled)
            {
                sunCol = sun.color;
                sunK = Mathf.Clamp01(sun.intensity / 2f);
            }

            if (_moteMat != null)
            {
                Color lit = Color.Lerp(fog, sunCol * Mathf.Lerp(0.6f, 1.1f, sunK), moteSunInfluence * sunK);
                Color c = lit * moteTint;
                c.a = moteTint.a;
                _moteMat.SetColor(BaseColorId, c);
            }
            if (_mistMat != null)
            {
                Color c = fog * mistBrightness;
                c.a = mistOpacity;
                _mistMat.SetColor(BaseColorId, c);
            }
        }

        // ------------------------------------------------------------------ 程式產生的貼圖

        private static Texture2D DotTexture()
        {
            if (s_DotTex != null) return s_DotTex;
            const int N = 64;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { name = "AmbientDot", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Exp(-r * r * 5f) * Mathf.Clamp01(1f - r);
                px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            t.SetPixels32(px); t.Apply(true, true);
            return s_DotTex = t;
        }

        // 霧團：幾層數值雜訊 × 圓形衰減，邊緣不規則
        private static Texture2D PuffTexture()
        {
            if (s_PuffTex != null) return s_PuffTex;
            const int N = 128;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { name = "AmbientPuff", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N, v = (y + 0.5f) / N;
                float dx = u * 2f - 1f, dy = v * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float n = 0.5f * Mathf.PerlinNoise(u * 3f + 11.3f, v * 3f + 7.1f)
                        + 0.3f * Mathf.PerlinNoise(u * 7f + 3.7f, v * 7f + 19.2f)
                        + 0.2f * Mathf.PerlinNoise(u * 15f + 23.4f, v * 15f + 5.9f);
                float fall = Mathf.Clamp01(1f - r);
                fall = fall * fall * (3f - 2f * fall);
                float a = Mathf.Clamp01((n - 0.25f) * 1.6f) * fall;
                px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            t.SetPixels32(px); t.Apply(true, true);
            return s_PuffTex = t;
        }
    }
}
