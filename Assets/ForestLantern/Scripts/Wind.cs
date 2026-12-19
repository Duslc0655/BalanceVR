using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 關卡的風。第一關 None，第二關 Breeze（一直有的小風），第三關 Gusts（偶爾來一陣大風）。
    /// 大風來之前會先有預兆（樹葉沙沙聲、螢火蟲被吹歪），玩家要停下來站穩；大風中還在走，火苗會被吹得很厲害。
    /// </summary>
    public class Wind : MonoBehaviour
    {
        public enum Mode { None, Breeze, Gusts }
        public enum Phase { Calm, Warning, Gust }

        public static Wind Instance { get; private set; }

        public Mode mode = Mode.None;
        [Tooltip("風吹來的方向（世界座標，水平）")]
        public Vector3 direction = Vector3.right;

        [Header("小風")]
        [Range(0f, 1f)] public float breezeStrength = 0.25f;
        public float breezeVariation = 0.15f;

        [Header("大風")]
        public Vector2 gustInterval = new Vector2(14f, 24f);
        public float warningTime = 3f;
        public float gustDuration = 4f;
        [Range(0f, 2f)] public float gustStrength = 1f;

        [Header("大風時要停下來")]
        [Tooltip("頭部水平速度超過這個值（公尺／秒）算還在走")]
        public float stillSpeed = 0.15f;

        [Header("平衡要求")]
        [Tooltip("火苗晃動超過這個比例（0~1）就開始耗火力；1 = 不會。只在有風、不是大風時算（大風看有沒有停下來）")]
        [Range(0f, 1f)] public float swayTolerance = 1f;
        public float swayDrainGain = 2f;

        public Phase CurrentPhase { get; private set; } = Phase.Calm;
        /// <summary>0~1 預兆進度，給 HUD 和音效。</summary>
        public float WarningProgress { get; private set; }
        public float Strength { get; private set; }
        public Vector3 Vector => direction.normalized * Strength;
        public int GustCount { get; private set; }
        /// <summary>這次大風裡玩家有沒有在走。</summary>
        public bool MovedDuringGust { get; private set; }
        public int GustsHeldStill { get; private set; }

        float timer, gustTimer, noiseSeed;
        Transform head;
        Vector3 lastHead;

        void Awake()
        {
            Instance = this;
            noiseSeed = Random.value * 100f;
            ScheduleNext();
        }

        void ScheduleNext() => timer = Random.Range(gustInterval.x, gustInterval.y);

        public float HeadSpeed { get; private set; }

        void Update()
        {
            if (head == null && Camera.main != null) { head = Camera.main.transform; lastHead = head.position; }
            if (head != null)
            {
                Vector3 d = head.position - lastHead; d.y = 0f;
                float spd = d.magnitude / Mathf.Max(Time.deltaTime, 1e-4f);
                HeadSpeed = Mathf.Lerp(HeadSpeed, spd, 1f - Mathf.Exp(-6f * Time.deltaTime));
                lastHead = head.position;
            }

            float n = Mathf.PerlinNoise(noiseSeed, Time.time * 0.3f) - 0.5f;
            switch (mode)
            {
                case Mode.None:
                    Strength = 0f; CurrentPhase = Phase.Calm; break;
                case Mode.Breeze:
                    Strength = Mathf.Max(0f, breezeStrength + n * 2f * breezeVariation); CurrentPhase = Phase.Calm; break;
                case Mode.Gusts:
                    UpdateGusts(n); break;
            }
        }

        void UpdateGusts(float n)
        {
            var game = LanternGame.Instance;
            bool playing = game == null || game.CurrentState == LanternGame.State.Walking;
            float baseline = Mathf.Max(0f, breezeStrength + n * 2f * breezeVariation * Mathf.Clamp01(breezeStrength * 4f));
            switch (CurrentPhase)
            {
                case Phase.Calm:
                    Strength = baseline;
                    if (playing) timer -= Time.deltaTime;
                    if (timer <= 0f) { CurrentPhase = Phase.Warning; gustTimer = warningTime; }
                    break;
                case Phase.Warning:
                    gustTimer -= Time.deltaTime;
                    WarningProgress = 1f - gustTimer / warningTime;
                    Strength = Mathf.Lerp(baseline, gustStrength * 0.35f, WarningProgress);
                    if (gustTimer <= 0f)
                    {
                        CurrentPhase = Phase.Gust; gustTimer = gustDuration; GustCount++; MovedDuringGust = false;
                    }
                    break;
                case Phase.Gust:
                    gustTimer -= Time.deltaTime;
                    float t = 1f - gustTimer / gustDuration;
                    Strength = gustStrength * (0.75f + 0.25f * Mathf.Sin(t * Mathf.PI)) + n * 0.2f;
                    if (HeadSpeed > stillSpeed) MovedDuringGust = true;
                    if (gustTimer <= 0f)
                    {
                        if (!MovedDuringGust) GustsHeldStill++;
                        CurrentPhase = Phase.Calm; WarningProgress = 0f; ScheduleNext();
                    }
                    break;
            }
        }

        /// <summary>大風時還在走的話，火苗額外受的力（0~1）。</summary>
        /// <summary>有風時燭火晃太大要耗的火力（每秒，跟代償同單位）。</summary>
        public float SwayDrain(float sway) =>
            Strength > 0.01f && CurrentPhase != Phase.Gust ? Mathf.Max(0f, sway - swayTolerance) * swayDrainGain : 0f;

        public float WalkingInGust => CurrentPhase == Phase.Gust ? Mathf.Clamp01((HeadSpeed - stillSpeed) / 0.4f) : 0f;
    }
}
