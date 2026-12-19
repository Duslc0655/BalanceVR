using UnityEngine;
using UnityEngine.XR;

namespace ForestLantern
{
    /// <summary>
    /// 一隻手上的蠟燭。只看這一側的代償：這側聳肩或歪身，這側的火苗就晃；代償太久，火會慢慢變小然後熄掉。
    /// 姿勢回正一下子，森林裡的螢火會幫你把燈重新點起來（不罰、不重來，治癒系）。
    /// </summary>
    public class Candle : MonoBehaviour
    {
        public SidePosture posture;
        public SidePosture.Side side;

        [Header("模型")]
        [Tooltip("火苗的支點（燭芯），火苗本體往 +Y 長")]
        public Transform flamePivot;
        public Renderer flameOuter;
        public Renderer flameCore;
        public Light flameLight;
        public Renderer flameHalo;
        public ParticleSystem smoke;
        public ParticleSystem relightSparkles;

        [Header("拿法")]
        [Tooltip("蠟燭底座在手把上方多高")]
        public float holdHeight = 0.07f;
        [Tooltip("沒追蹤到手把時，蠟燭放在頭前方（左右用 x 正負）")]
        public Vector3 headFallbackOffset = new Vector3(0.2f, -0.45f, 0.35f);
        [Tooltip("手腕傾斜超過幾度，火苗開始被晃")]
        public float tiltTolerance = 18f;

        [Header("火苗物理")]
        public float stiffness = 45f;
        public float damping = 6f;
        public float accelerationGain = 3.5f;
        [Tooltip("代償時火苗亂抖的強度")]
        public float compensationShake = 700f;
        public float windGain = 30f;
        public float maxSway = 35f;

        [Header("火力")]
        [Tooltip("代償程度 1 時，幾秒會把火從滿燒到熄")]
        public float secondsToExtinguish = 4f;
        [Tooltip("姿勢回正後，火力每秒恢復多少（0~1）")]
        public float recoverPerSecond = 0.35f;
        [Tooltip("熄掉之後，這側姿勢要好好維持幾秒才重新點燃")]
        public float relightHold = 2f;
        [Tooltip("代償超過這個秒數才算一次代償（太短的抖動不算）")]
        public float episodeMinSeconds = 0.4f;

        public float Life { get; private set; } = 1f;
        public float Sway { get; private set; }
        public bool Lit { get; private set; } = true;
        public float RelightProgress { get; private set; }
        /// <summary>這一趟火力最低到多少（評分用）。</summary>
        public float MinLife { get; private set; } = 1f;
        /// <summary>手腕歪掉超過容許角度多少（0 = 沒歪），和蠟燭現在的「上方」方向，給提示箭頭用。</summary>
        public float TiltExcess { get; private set; }
        public Vector3 TiltUp { get; private set; } = Vector3.up;
        /// <summary>風把火苗吹得太歪、正在扣火力。</summary>
        public bool WindDraining { get; private set; }

        // 統計
        public int Extinguishes { get; private set; }
        public int Episodes { get; private set; }
        public float CompSeconds { get; private set; }
        public float ShrugSeconds { get; private set; }
        public float LeanSeconds { get; private set; }
        public float BendSeconds { get; private set; }

        Vector2 angle, velocity;
        Vector3 lastPos, lastVel;
        float episodeTimer, hapticTimer, relightTimer, flickerSeed;
        bool inEpisode;
        int settleFrames = 3;
        MaterialPropertyBlock mpb;
        float baseLightIntensity;
        Vector3 outerScale, coreScale;

        static readonly Color warm = new Color(1f, 0.62f, 0.22f);
        static readonly Color hot = new Color(1f, 0.95f, 0.75f);

        void Start()
        {
            mpb = new MaterialPropertyBlock();
            flickerSeed = Random.value * 50f;
            if (flameLight != null) baseLightIntensity = flameLight.intensity;
            if (flameOuter != null) outerScale = flameOuter.transform.localScale;
            if (flameCore != null) coreScale = flameCore.transform.localScale;
            lastPos = transform.position;
            var arrow = new GameObject(name + "_BalanceArrow").AddComponent<BalanceArrow>();
            arrow.candle = this;
        }

        public void ResetCandle()
        {
            Place();
            Life = 1f; MinLife = 1f; Lit = true; angle = velocity = Vector2.zero;
            lastPos = transform.position; lastVel = Vector3.zero; settleFrames = 3;
            Extinguishes = Episodes = 0; CompSeconds = ShrugSeconds = LeanSeconds = BendSeconds = 0f;
            inEpisode = false; episodeTimer = 0f; relightTimer = 0f; RelightProgress = 0f;
            SetFlameVisible(true);
        }

        bool Playing => LanternGame.Instance != null && LanternGame.Instance.CurrentState == LanternGame.State.Walking;

        void LateUpdate()
        {
            if (posture == null) return;
            float rawDt = Mathf.Max(Time.deltaTime, 1e-4f);
            float dt = Mathf.Min(rawDt, 0.1f);
            Quaternion tilt = Place();

            // 手的加速度
            Vector3 vel = (transform.position - lastPos) / rawDt;
            Vector3 acc = Vector3.ClampMagnitude((vel - lastVel) / rawDt, 25f);
            if (settleFrames > 0 || rawDt > 0.1f) { settleFrames = Mathf.Max(0, settleFrames - 1); vel = acc = Vector3.zero; }
            lastPos = transform.position; lastVel = vel;

            float comp = posture.Level(side);
            var wind = Wind.Instance;
            Vector3 windVec = wind != null ? wind.Vector : Vector3.zero;
            float gustWalk = wind != null ? wind.WalkingInGust : 0f;

            // 火苗永遠往上；手的加速度讓它往反方向倒，風把它往風的方向吹
            Vector3 push = -acc * accelerationGain + windVec * windGain;
            float tiltDeg = Quaternion.Angle(Quaternion.identity, tilt);
            float tiltExcess = Mathf.Max(0f, tiltDeg - tiltTolerance) / 20f;
            TiltExcess = tiltExcess;
            TiltUp = tilt * Vector3.up;
            Vector2 target = new Vector2(push.z, -push.x);
            float shakeAmt = compensationShake * (comp * comp + tiltExcess * 0.3f + gustWalk * 0.8f);
            Vector2 shake = Random.insideUnitCircle * shakeAmt;

            const float step = 1f / 120f;
            int steps = Mathf.Max(1, Mathf.CeilToInt(dt / step));
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                Vector2 f = -stiffness * (angle - target) - damping * velocity + shake;
                velocity += f * h;
                angle += velocity * h;
            }
            angle = Vector2.ClampMagnitude(angle, maxSway);
            Sway = angle.magnitude / maxSway;

            if (Playing) UpdateLife(dt, comp, gustWalk, tiltExcess);
            UpdateVisual(dt, comp);
        }

        void UpdateLife(float dt, float comp, float gustWalk, float tiltExcess)
        {
            // 統計代償
            if (comp > 0f)
            {
                CompSeconds += dt;
                switch (posture.KindOf(side))
                {
                    case SidePosture.Kind.Shrug: ShrugSeconds += dt; break;
                    case SidePosture.Kind.Lean: LeanSeconds += dt; break;
                    case SidePosture.Kind.Bend: BendSeconds += dt; break;
                }
                episodeTimer += dt;
                if (!inEpisode && episodeTimer >= episodeMinSeconds) { inEpisode = true; Episodes++; }
            }
            else { episodeTimer = 0f; inEpisode = false; }

            float drain = Mathf.Clamp(comp, 0f, 2f) + gustWalk * 1.5f + Mathf.Clamp01(tiltExcess - 1f) * 0.5f;
            var w = Wind.Instance;
            float windDrain = w != null ? w.SwayDrain(Sway) : 0f;
            WindDraining = windDrain > 0f;
            drain += windDrain;

            if (Lit) MinLife = Mathf.Min(MinLife, Life);
            if (Lit)
            {
                if (drain > 0f) Life -= drain / secondsToExtinguish * dt;
                else Life = Mathf.Min(1f, Life + recoverPerSecond * dt);

                if (drain > 0f)
                {
                    hapticTimer -= dt;
                    if (hapticTimer <= 0f)
                    {
                        Pulse(Mathf.Lerp(0.08f, 0.5f, 1f - Life), 0.05f);
                        hapticTimer = Mathf.Lerp(0.5f, 0.15f, 1f - Life);
                    }
                }

                if (Life <= 0f)
                {
                    Life = 0f; Lit = false; Extinguishes++; relightTimer = 0f;
                    SetFlameVisible(false);
                    if (smoke != null) smoke.Play();
                    Pulse(0.6f, 0.25f);
                    LanternGame.Instance?.OnCandleOut(this);
                }
            }
            else
            {
                relightTimer = drain <= 0f ? relightTimer + dt : 0f;
                RelightProgress = Mathf.Clamp01(relightTimer / relightHold);
                if (relightTimer >= relightHold)
                {
                    Lit = true; Life = 0.6f; RelightProgress = 0f;
                    SetFlameVisible(true);
                    if (relightSparkles != null) relightSparkles.Play();
                    Pulse(0.3f, 0.1f);
                    LanternGame.Instance?.OnCandleRelit(this);
                }
            }
        }

        void UpdateVisual(float dt, float comp)
        {
            if (flamePivot != null)
                flamePivot.rotation = Quaternion.Euler(angle.x, 0f, angle.y);

            float t = Time.time * 9f + flickerSeed;
            float flicker = 1f + (Mathf.PerlinNoise(t, 0.3f) - 0.5f) * (0.12f + Sway * 0.6f);
            float size = Mathf.Lerp(0.35f, 1f, Life) * flicker;

            if (flameOuter != null) flameOuter.transform.localScale = new Vector3(outerScale.x * Mathf.Lerp(0.8f, 1f, Life), outerScale.y * size, outerScale.z * Mathf.Lerp(0.8f, 1f, Life));
            if (flameCore != null) flameCore.transform.localScale = coreScale * Mathf.Lerp(0.5f, 1f, Life);
            if (flameHalo != null && Lit) flameHalo.transform.localScale = Vector3.one * 0.16f * Mathf.Lerp(0.5f, 1f, Life) * flicker;
            if (flameLight != null)
                flameLight.intensity = Lit ? baseLightIntensity * Mathf.Lerp(0.3f, 1f, Life) * flicker : 0f;

            if (flameOuter != null && Lit)
            {
                // 火越弱越偏紅
                Color c = Color.Lerp(new Color(1f, 0.35f, 0.15f), warm, Life);
                if (mpb == null) mpb = new MaterialPropertyBlock();
                flameOuter.GetPropertyBlock(mpb);
                mpb.SetColor("_BaseColor", c); mpb.SetColor("_Color", c);
                flameOuter.SetPropertyBlock(mpb);
            }
            if (flameCore != null && Lit)
            {
                if (mpb == null) mpb = new MaterialPropertyBlock();
                flameCore.GetPropertyBlock(mpb);
                mpb.SetColor("_BaseColor", hot); mpb.SetColor("_Color", hot);
                flameCore.SetPropertyBlock(mpb);
            }
        }

        void SetFlameVisible(bool on)
        {
            if (flameOuter != null) flameOuter.enabled = on;
            if (flameCore != null) flameCore.enabled = on;
            if (flameLight != null) flameLight.enabled = on;
            if (flameHalo != null) flameHalo.enabled = on;
        }

        /// <summary>把蠟燭放到手上，回傳手腕相對校正時的傾斜。</summary>
        Quaternion Place()
        {
            var p = posture;
            if (p.HandsTracked)
            {
                Quaternion hand = p.HandRot(side);
                Quaternion tilt = p.IsCalibrated ? hand * Quaternion.Inverse(p.BaseHandRot(side)) : Quaternion.identity;
                // 只保留傾斜（不跟著手轉方向），蠟燭不會整根轉來轉去
                Vector3 up = tilt * Vector3.up;
                Quaternion lean = Quaternion.FromToRotation(Vector3.up, up);
                lean = Quaternion.RotateTowards(Quaternion.identity, lean, 40f);
                Vector3 fwd = p.BodyForward();
                transform.SetPositionAndRotation(p.HandPos(side) + Vector3.up * holdHeight, lean * Quaternion.LookRotation(fwd, Vector3.up));
                return lean;
            }
            if (p.head != null)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(p.head.forward, Vector3.up);
                if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                fwd.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                float sx = side == SidePosture.Side.Left ? -1f : 1f;
                Vector3 pos = p.head.position + fwd * headFallbackOffset.z + Vector3.up * headFallbackOffset.y + right * headFallbackOffset.x * sx;
                transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, Vector3.up));
            }
            return Quaternion.identity;
        }

        void Pulse(float amp, float sec)
        {
            var node = side == SidePosture.Side.Left ? XRNode.LeftHand : XRNode.RightHand;
            Haptics.Pulse(node, amp, sec);
        }
    }
}
