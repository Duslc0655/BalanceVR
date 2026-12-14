using UnityEngine;

namespace GravitySmuggler
{
    /// <summary>
    /// 托盤跟著雙手中點，液面用彈簧阻尼模擬晃動。
    /// 代償越嚴重，液體額外抖動越大；晃動超過上限就觸發警報。
    /// </summary>
    public class TrayLiquid : MonoBehaviour
    {
        public PostureMonitor posture;
        public Transform liquidSurface;
        public Renderer liquidRenderer;

        [Header("沒追蹤到手把時，托盤放在頭前方這個位置")]
        public Vector3 headFallbackOffset = new Vector3(0f, -0.45f, 0.4f);

        [Header("液體物理")]
        public float springStiffness = 60f;
        public float damping = 5f;
        [Tooltip("托盤加速度造成的晃動")]
        public float accelerationGain = 6f;
        [Tooltip("托盤傾斜被放大多少倍反映在液面")]
        public float tiltGain = 1.4f;
        [Tooltip("代償造成的劇烈抖動強度")]
        public float compensationShake = 900f;
        [Tooltip("液面角度到這裡 = 晃動 100%")]
        public float maxSloshAngle = 22f;
        [Tooltip("晃動超過 100% 持續多久觸發警報")]
        public float spillTime = 0.35f;

        [Header("手把震動")]
        [Tooltip("晃動超過這個比例開始震動提醒，越接近警報震越強")]
        [Range(0f, 1f)] public float hapticWarnLevel = 0.6f;

        public float SloshLevel { get; private set; }

        Vector2 angle, velocity;
        Vector3 lastPos, lastVel;
        float overTimer, hapticTimer;
        Color calm = new Color(0.2f, 0.9f, 0.5f, 0.85f);
        Color danger = new Color(1f, 0.15f, 0.1f, 0.9f);
        MaterialPropertyBlock mpb;

        void Start()
        {
            lastPos = transform.position;
            mpb = new MaterialPropertyBlock();
        }

        [Tooltip("一幀超過這個秒數視為卡頓：不計加速度，避免誤觸警報")]
        public float hitchDeltaTime = 0.1f;
        const float PhysicsStep = 1f / 120f;
        int settleFrames;

        public void ResetLiquid()
        {
            // 先把托盤放到現在的手上（重生／傳送後位置已改變），再記錄基準，避免下一幀算出巨大加速度
            if (posture != null) PlaceTray();
            angle = velocity = Vector2.zero;
            lastVel = Vector3.zero;
            lastPos = transform.position;
            overTimer = 0f;
            settleFrames = 3;
        }

        void LateUpdate()
        {
            if (posture == null) return;
            float rawDt = Mathf.Max(Time.deltaTime, 1e-4f);
            PlaceTray();

            // 托盤加速度（世界座標轉托盤局部）。卡頓或剛重設時不計，瞬移不該算成晃動
            Vector3 vel = (transform.position - lastPos) / rawDt;
            Vector3 acc = Vector3.ClampMagnitude((vel - lastVel) / rawDt, 30f);
            if (settleFrames > 0 || rawDt > hitchDeltaTime)
            {
                if (settleFrames > 0) settleFrames--;
                vel = Vector3.zero;
                acc = Vector3.zero;
            }
            lastPos = transform.position; lastVel = vel;
            Vector3 localAcc = transform.InverseTransformDirection(acc);
            float dt = Mathf.Min(rawDt, hitchDeltaTime);

            // 托盤本身的傾斜
            Vector3 up = transform.up;
            float tiltX = Vector3.SignedAngle(Vector3.up, Vector3.ProjectOnPlane(up, transform.right), transform.right);
            float tiltZ = Vector3.SignedAngle(Vector3.up, Vector3.ProjectOnPlane(up, transform.forward), transform.forward);

            Vector2 target = new Vector2(tiltX, tiltZ) * tiltGain
                           + new Vector2(localAcc.z, -localAcc.x) * accelerationGain;

            float comp = posture.CompensationLevel;
            Vector2 shake = Random.insideUnitCircle * compensationShake * comp * comp;

            // 固定小步長積分：幀率低或掉幀時彈簧也不會發散
            int steps = Mathf.Max(1, Mathf.CeilToInt(dt / PhysicsStep));
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                Vector2 force = -springStiffness * (angle - target) - damping * velocity + shake;
                velocity += force * h;
                angle += velocity * h;
            }
            angle = Vector2.ClampMagnitude(angle, maxSloshAngle * 1.6f);

            if (liquidSurface != null)
                liquidSurface.localRotation = Quaternion.Euler(angle.x, 0f, angle.y);

            SloshLevel = angle.magnitude / maxSloshAngle;

            if (liquidRenderer != null)
            {
                if (mpb == null) mpb = new MaterialPropertyBlock();
                liquidRenderer.GetPropertyBlock(mpb);
                Color c = Color.Lerp(calm, danger, Mathf.Clamp01(SloshLevel));
                mpb.SetColor("_BaseColor", c);
                mpb.SetColor("_Color", c);
                liquidRenderer.SetPropertyBlock(mpb);
            }

            var gm = GameManager.Instance;
            if (gm != null && gm.CurrentState == GameManager.State.Running && SloshLevel > hapticWarnLevel)
            {
                hapticTimer -= dt;
                if (hapticTimer <= 0f)
                {
                    float t = Mathf.InverseLerp(hapticWarnLevel, 1f, SloshLevel);
                    Haptics.Pulse(Mathf.Lerp(0.1f, 0.7f, t), 0.06f);
                    hapticTimer = 0.12f;
                }
            }
            else hapticTimer = 0f;

            if (SloshLevel >= 1f) overTimer += dt; else overTimer = 0f;
            if (overTimer >= spillTime && GameManager.Instance != null)
            {
                overTimer = 0f;
                GameManager.Instance.TriggerAlarm("液體晃動過大（" + PostureMonitor.Label(posture.Dominant) + "）");
            }
        }

        void PlaceTray()
        {
            var p = posture;
            if (p.HandsTracked && p.leftHand != null && p.rightHand != null)
            {
                // 用 PostureMonitor 整理過的手把姿勢：手把短暫失去追蹤時沿用最後姿勢，托盤不會亂跳
                Vector3 l = p.LeftPos, r = p.RightPos;
                Vector3 mid = (l + r) * 0.5f;
                Vector3 across = r - l;
                Vector3 fwd = p.BodyForward();
                // 左右手高度差 = 托盤側傾
                Vector3 side = Vector3.ProjectOnPlane(across, fwd);
                if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(Vector3.up, fwd);
                Vector3 up = Vector3.Cross(fwd, side.normalized);
                // 雙手平均俯仰 = 托盤前後傾
                // 減掉校正時的握把角度：每個人自然握手把的角度不同，站好時托盤要是水平的
                float pitch = Mathf.DeltaAngle(p.BaseHandPitch, p.HandPitch());
                Quaternion rot = Quaternion.LookRotation(fwd, up) * Quaternion.Euler(Mathf.Clamp(pitch, -35f, 35f) * 0.5f, 0f, 0f);
                transform.SetPositionAndRotation(mid + fwd * 0.08f, rot);
            }
            else if (p.head != null)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(p.head.forward, Vector3.up).normalized;
                if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                Vector3 pos = p.head.position + fwd * headFallbackOffset.z + Vector3.up * headFallbackOffset.y + right * headFallbackOffset.x;
                float roll = Mathf.DeltaAngle(0f, p.head.eulerAngles.z);
                transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(0f, 0f, roll));
            }
        }
    }
}
