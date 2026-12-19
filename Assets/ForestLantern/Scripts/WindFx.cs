using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 讓風「看得到、聽得到」，畫面上不用放任何文字：
    /// 風聲（越大越響）、跟著玩家的白色風線、被吹歪的櫻花瓣和螢火蟲。
    /// 大風前幾秒風聲和風線會慢慢變多，手把輕震一下，提醒玩家停下站穩。
    /// </summary>
    public class WindFx : MonoBehaviour
    {
        public Wind wind;
        [Tooltip("跟著玩家的風線粒子")]
        public ParticleSystem streaks;
        [Tooltip("會被風吹動的粒子（花瓣、螢火蟲）")]
        public ParticleSystem[] blown;
        public float blowGain = 3f;
        public float streakRate = 70f;
        [Range(0f, 1f)] public float maxVolume = 0.55f;

        AudioSource src;
        Transform cam;
        Wind.Phase lastPhase;
        float volume;

        void Start()
        {
            if (wind == null) wind = GetComponent<Wind>();
            src = gameObject.AddComponent<AudioSource>();
            src.clip = MakeWindNoise();
            src.loop = true;
            src.volume = 0f;
            src.spatialBlend = 0f;
            src.Play();
        }

        void Update()
        {
            if (wind == null) wind = Wind.Instance;
            if (wind == null) return;
            if (cam == null && Camera.main != null) cam = Camera.main.transform;

            float s = wind.Strength;
            bool warning = wind.CurrentPhase == Wind.Phase.Warning;
            bool gust = wind.CurrentPhase == Wind.Phase.Gust;

            // 大風預兆：手把輕震兩下
            if (warning && lastPhase != Wind.Phase.Warning) Haptics.PulseBoth(0.2f, 0.25f);
            if (gust && lastPhase != Wind.Phase.Gust) Haptics.PulseBoth(0.35f, 0.3f);
            lastPhase = wind.CurrentPhase;

            // 風聲
            float target = Mathf.Clamp01(s * 0.9f + (warning ? wind.WarningProgress * 0.3f : 0f) + (gust ? 0.25f : 0f)) * maxVolume;
            volume = Mathf.Lerp(volume, target, 1f - Mathf.Exp(-3f * Time.deltaTime));
            if (src != null) { src.volume = volume; src.pitch = 0.75f + Mathf.Clamp01(s) * 0.45f; }

            Vector3 dir = wind.direction.sqrMagnitude > 1e-4f ? wind.direction.normalized : Vector3.right;

            // 風線：跟著玩家
            if (streaks != null)
            {
                if (cam != null) streaks.transform.position = cam.position - dir * 3f + Vector3.down * 0.3f;
                var em = streaks.emission;
                em.rateOverTime = streakRate * Mathf.Max(0f, s - 0.1f) + (gust ? 40f : 0f);
                var vel = streaks.velocityOverLifetime;
                float spd = 4f + s * 6f;
                vel.x = dir.x * spd; vel.y = 0f; vel.z = dir.z * spd;
            }

            // 花瓣和螢火蟲被吹歪
            if (blown != null)
            {
                Vector3 v = dir * s * blowGain;
                foreach (var ps in blown)
                {
                    if (ps == null) continue;
                    var vel = ps.velocityOverLifetime;
                    vel.enabled = true;
                    vel.space = ParticleSystemSimulationSpace.World;
                    vel.x = v.x; vel.y = 0f; vel.z = v.z;
                }
            }
        }

        /// <summary>程序產生的低沉風聲（棕噪音＋緩慢起伏），頭尾交叉淡化才能無縫循環。</summary>
        static AudioClip MakeWindNoise()
        {
            const int rate = 22050;
            const float seconds = 6f;
            int n = (int)(rate * seconds);
            int fade = rate / 2;
            var raw = new float[n + fade];
            var rnd = new System.Random(7);
            float b = 0f, b2 = 0f;
            for (int i = 0; i < raw.Length; i++)
            {
                float white = (float)(rnd.NextDouble() * 2.0 - 1.0);
                b = (b + 0.02f * white) / 1.02f;      // 棕噪音
                b2 += (b - b2) * 0.08f;               // 再柔一點
                float t = (float)i / rate;
                float swell = 0.65f + 0.35f * Mathf.Sin(t * Mathf.PI * 2f / seconds) * Mathf.Sin(t * 1.7f);
                raw[i] = b2 * 9f * swell;
            }
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                data[i] = raw[i];
                if (i < fade)
                {
                    float k = (float)i / fade;
                    data[i] = raw[i] * k + raw[n + i] * (1f - k);
                }
            }
            var clip = AudioClip.Create("wind", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
