using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace ForestLantern
{
    /// <summary>
    /// 一隻手上的蠟燭。只看這一側的代償：這側聳肩或歪身，這側的火苗就晃；代償太久，火會慢慢變小然後熄掉。
    /// 姿勢回正一下子，森林裡的螢火會幫你把燈重新點起來（不罰、不重來，治癒系）。
    /// 一開始放在起點身後的供桌上：按住握把鍵拿起來，放開就會掉；走路途中掉到地上，燭火熄滅、算失敗。
    /// 電腦測試（沒戴頭顯）按 G 一次拿起／放下兩根。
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

        public enum HoldState { Resting, Held, Falling, Dropped }
        [Header("拿取")]
        [Tooltip("手把離蠟燭握柄多近（公尺）按握把鍵就能拿起")]
        public float grabRadius = 0.18f;
        [Tooltip("開始前掉了，幾秒後回到桌上")]
        public float returnDelay = 1f;
        public HoldState Hold { get; private set; } = HoldState.Resting;
        public bool Held => Hold == HoldState.Held;
        /// <summary>走路途中掉到地上（失敗原因用）。</summary>
        public bool DroppedOut { get; private set; }
        /// <summary>手腕歪掉超過容許角度多少（0 = 沒歪），和蠟燭現在的「上方」方向，給提示箭頭用。</summary>
        public float TiltExcess { get; private set; }
        public Vector3 TiltUp { get; private set; } = Vector3.up;
        /// <summary>風把火苗吹得太歪、正在扣火力。</summary>
        public bool WindDraining { get; private set; }

        // 統計
        public int Extinguishes { get; private set; }
        public int Episodes { get; private set; }
        public float CompSeconds { get; private set; }
        /// <summary>手臂高度不對（太低、太高或兩邊不一樣高）的秒數。</summary>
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

        static readonly List<Candle> all = new List<Candle>();
        static InputAction gripLeft, gripRight, pcGrab;
        static int inputFrame = -1;
        SidePosture.Side homeSide;
        Vector3 restPos;
        Quaternion restRot;
        float droppedTimer;
        Rigidbody body;
        Collider bodyCollider;
        /// <summary>熄掉那一刻是哪一種姿勢問題（失敗原因用）。</summary>
        public SidePosture.Kind OutKind { get; private set; }

        void Awake()
        {
            restPos = transform.position;
            restRot = transform.rotation;
            homeSide = side;
            // 掉落用的物理：拿著或放在桌上時不動（kinematic、碰撞關掉），放手才交給物理引擎
            body = gameObject.AddComponent<Rigidbody>();
            body.mass = 0.3f;
            body.linearDamping = 0.1f;
            body.angularDamping = 0.3f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.isKinematic = true;
            var cap = gameObject.AddComponent<CapsuleCollider>();
            cap.direction = 1;
            cap.center = new Vector3(0f, 0.01f, 0f);
            cap.height = 0.23f;
            cap.radius = 0.03f;
            bodyCollider = cap;
            bodyCollider.enabled = false;
            if (gripLeft == null)
            {
                gripLeft = new InputAction("GripLeft", InputActionType.Button, "<XRController>{LeftHand}/{GripButton}");
                gripRight = new InputAction("GripRight", InputActionType.Button, "<XRController>{RightHand}/{GripButton}");
                pcGrab = new InputAction("PcGrab", InputActionType.Button, "<Keyboard>/g");
                pcGrab.AddBinding("<Mouse>/leftButton");   // 電腦測試：滑鼠左鍵拿起／放下兩根蠟燭
            }
            gripLeft.Enable(); gripRight.Enable(); pcGrab.Enable();
        }

        void OnEnable() { if (!all.Contains(this)) all.Add(this); }
        void OnDisable() { all.Remove(this); }

        /// <summary>這隻手現在拿著哪根蠟燭（沒有就回傳 null）。</summary>
        public static Candle HeldBy(SidePosture.Side s)
        {
            foreach (var c in all) if (c != null && c.Held && c.side == s) return c;
            return null;
        }

        /// <summary>兩隻手都拿著蠟燭。</summary>
        public static bool BothHeld => HeldBy(SidePosture.Side.Left) != null && HeldBy(SidePosture.Side.Right) != null;

        /// <summary>每個畫面只處理一次：握把鍵（或手部追蹤捏合）拿起／放開，電腦測試按 G。</summary>
        static void ProcessInput(SidePosture posture)
        {
            if (inputFrame == Time.frameCount || posture == null) return;
            inputFrame = Time.frameCount;
            if (!SidePosture.HeadsetActive)
            {
                if (pcGrab.WasPressedThisFrame())
                {
                    bool anyFree = false;
                    foreach (var c in all) if (!c.Held) anyFree = true;
                    foreach (var c in all)
                    {
                        if (anyFree) { if (!c.Held) c.Grab(c.homeSide); }
                        else c.Release();
                    }
                }
                return;
            }
            for (int i = 0; i < 2; i++)
            {
                var s = (SidePosture.Side)i;
                // 手把：按住握把鍵；手部追蹤：食指拇指捏合（快捏起來＝選擇，捏起來＝拿起）
                bool hand = SidePosture.UsingHand(s);
                var pinch = hand ? HandTracking.State(i) : HandTracking.Pinch.Open;
                bool down = (i == 0 ? gripLeft : gripRight).IsPressed() || pinch == HandTracking.Pinch.Closed;
                var held = HeldBy(s);
                if (held != null && !down) { held.Release(); continue; }
                if (held != null || !posture.HandsLive) continue;
                if (!down && pinch != HandTracking.Pinch.Near) continue;
                Vector3 hp = posture.HandPos(s);
                Candle best = null; float bestD = float.MaxValue;
                foreach (var c in all)
                {
                    if (c.Held || c.Hold == HoldState.Falling) continue;
                    float d = Vector3.Distance(hp, c.transform.position - c.transform.up * 0.05f);
                    if (d < c.grabRadius && d < bestD) { best = c; bestD = d; }
                }
                if (best == null) continue;
                if (down) { SelectPulse.Clear(best); best.Grab(s); }
                else SelectPulse.Hover(best);
            }
        }

        void Grab(SidePosture.Side s)
        {
            Freeze();
            side = s;
            Hold = HoldState.Held;
            DroppedOut = false;
            settleFrames = 3;
            Pulse(0.25f, 0.06f);
        }

        void Release()
        {
            if (!Held) return;
            Hold = HoldState.Falling;
            bodyCollider.enabled = true;
            var cc = LanternGame.Instance != null && LanternGame.Instance.origin != null ? LanternGame.Instance.origin.GetComponent<CharacterController>() : null;
            if (cc != null) Physics.IgnoreCollision(bodyCollider, cc);
            body.isKinematic = false;
            body.linearVelocity = Vector3.ClampMagnitude(lastVel, 2.5f);
            body.angularVelocity = Random.onUnitSphere * 2f;
            Pulse(0.15f, 0.05f);
        }

        void OnCollisionEnter(Collision c)
        {
            if (Hold == HoldState.Falling) OnLanded();
        }

        void Freeze()
        {
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            bodyCollider.enabled = false;
        }

        void ReturnToTable()
        {
            Freeze();
            Hold = HoldState.Resting;
            side = homeSide;
            transform.SetPositionAndRotation(restPos, restRot);
            lastPos = restPos; lastVel = Vector3.zero; settleFrames = 3;
            angle = velocity = Vector2.zero;
            if (!Lit) { Lit = true; SetFlameVisible(true); }
            Life = 1f;
            if (relightSparkles != null) relightSparkles.Play();
        }

        /// <summary>落地：走路途中就熄掉、判定失敗；還沒出發就過一下回到桌上。</summary>
        void OnLanded()
        {
            Hold = HoldState.Dropped;
            droppedTimer = 0f;
            Pulse(0.5f, 0.15f);
            if (Playing && Lit)
            {
                Life = 0f; Lit = false; Extinguishes++; DroppedOut = true; OutKind = SidePosture.Kind.None;
                SetFlameVisible(false);
                if (smoke != null) smoke.Play();
                LanternGame.Instance?.OnCandleOut(this);
            }
        }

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
            CandleThread.Ensure();
        }

        /// <summary>重新開始：toTable = true 時蠟燭回到桌上（重來），false 時留在手上（出發）。</summary>
        public void ResetCandle(bool toTable = true)
        {
            if (toTable) { if (body != null) Freeze(); Hold = HoldState.Resting; side = homeSide; }
            DroppedOut = false;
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
            ProcessInput(posture);
            if (Hold == HoldState.Dropped || Hold == HoldState.Falling)
            {
                droppedTimer += dt;
                var gs = LanternGame.Instance != null ? LanternGame.Instance.CurrentState : LanternGame.State.Calibrating;
                // 還沒出發：落地一下子（或掉了太久）就回到桌上
                if (gs == LanternGame.State.Calibrating && droppedTimer >= (Hold == HoldState.Dropped ? returnDelay : 3f)) ReturnToTable();
            }
            else droppedTimer = 0f;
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

            if (Playing && Held) UpdateLife(dt, comp, gustWalk, tiltExcess);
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
                    case SidePosture.Kind.Low:
                    case SidePosture.Kind.High:
                    case SidePosture.Kind.Uneven:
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
                    OutKind = posture.KindOf(side);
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
            switch (Hold)
            {
                case HoldState.Resting:
                    transform.SetPositionAndRotation(restPos, restRot);
                    return Quaternion.identity;
                case HoldState.Dropped:
                    return Quaternion.identity;
                case HoldState.Falling:
                    return Quaternion.identity;
            }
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
