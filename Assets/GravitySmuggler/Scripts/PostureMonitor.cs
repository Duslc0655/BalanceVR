using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using XRControllerDevice = UnityEngine.InputSystem.XR.XRController;

namespace GravitySmuggler
{
    /// <summary>
    /// 用頭顯與兩隻手把的相對位置估算代償動作。
    /// Quest 3S 只追蹤頭顯和兩隻手把，沒有軀幹資料，所以：
    ///   聳肩     = 雙手相對頭部上升（或頭往托盤低下）
    ///   單側聳肩 = 左右手高度差改變
    ///   側彎     = 頭相對雙手中點左右偏移、或頭部側傾
    ///   前彎     = 頭往前靠近托盤
    /// 校正時記錄玩家「正確姿勢」的基準，之後只看偏離基準多少，所以身高、手長不同都適用。
    /// </summary>
    public class PostureMonitor : MonoBehaviour
    {
        public enum Compensation { None, Shrug, ShoulderHike, LateralLean, ForwardBend }
        public enum Source { None, Headset, Simulator }

        [Header("追蹤點（留空會自動在 XR Origin 裡找）")]
        public Transform head;
        public Transform leftHand;
        public Transform rightHand;

        [Header("門檻（治療師可依患者調整，單位：公尺／度）")]
        [Tooltip("雙手相對頭部上升多少算聳肩（或頭往托盤低下）")]
        public float shrugThreshold = 0.06f;
        [Tooltip("左右手高度差改變多少算單側聳肩")]
        public float shoulderHikeThreshold = 0.05f;
        [Tooltip("頭相對托盤左右偏移多少算側彎")]
        public float lateralLeanThreshold = 0.08f;
        [Tooltip("頭部側傾（相對校正時）幾度也算側彎")]
        public float headRollThreshold = 12f;
        [Tooltip("頭往前靠近托盤多少算前彎")]
        public float forwardBendThreshold = 0.10f;
        [Range(0f, 0.9f), Tooltip("低於門檻這個比例的偏移視為正常晃動")]
        public float deadZone = 0.45f;
        [Tooltip("數值平滑，避免追蹤雜訊誤觸")]
        public float smoothing = 10f;

        [Header("追蹤")]
        [Tooltip("手把短暫失去追蹤（被身體擋住、移出頭顯鏡頭視野）時，沿用最後姿勢多久才改成只看頭部")]
        public float trackingLossGrace = 0.5f;

        [Header("鍵盤測試（沒戴頭顯時）")]
        [Tooltip("沒有實體頭顯時，按住 F1~F4 模擬聳肩／單側聳肩／側彎／前彎")]
        public bool keyboardSimulation = true;
        public float simShrug = 0.09f, simHike = 0.08f, simLean = 0.13f, simBend = 0.15f;

        public bool IsCalibrated { get; private set; }
        public bool HandsTracked { get; private set; }
        /// <summary>這一幀兩隻手把都有真的追蹤到（不含寬限期沿用的姿勢）。</summary>
        public bool HandsLive { get; private set; }
        public Source TrackingSource { get; private set; }
        public bool SimulatingKey { get; private set; }

        /// <summary>托盤用的手把位置／旋轉（失去追蹤時是寬限期內沿用的姿勢）。</summary>
        public Vector3 LeftPos => ToWorld(lPos);
        public Vector3 RightPos => ToWorld(rPos);
        public Quaternion LeftRot => ToWorld(lRot);
        public Quaternion RightRot => ToWorld(rRot);

        /// <summary>0 = 姿勢完美，1 = 剛好達門檻，&gt;1 = 超過。</summary>
        public float CompensationLevel { get; private set; }
        public Compensation Dominant { get; private set; }

        public float ShrugRatio { get; private set; }
        public float HikeRatio { get; private set; }
        public float LeanRatio { get; private set; }
        public float BendRatio { get; private set; }

        float baseHeadToHandsY, baseHandsDiffY, baseLateral, baseForward, baseRoll;
        float sShrug, sHike, sLean, sBend;
        float lostTimer;
        // 手把姿勢存在 XR Origin（手把的父物件）座標系，搖桿移動時寬限期的姿勢也跟著走
        Vector3 lPos, rPos;
        Quaternion lRot = Quaternion.identity, rRot = Quaternion.identity;
        Transform space;

        void Awake() => AutoFind();

        public void AutoFind()
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            if (leftHand == null) leftHand = FindDeep(transform.root, "Left Controller");
            if (rightHand == null) rightHand = FindDeep(transform.root, "Right Controller");
            if (leftHand == null || rightHand == null)
            {
                // 玩家物件和 XR Origin 是兄弟物件，往整個場景找
                var origin = FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
                if (origin != null)
                {
                    if (leftHand == null) leftHand = FindDeep(origin.transform, "Left Controller");
                    if (rightHand == null) rightHand = FindDeep(origin.transform, "Right Controller");
                }
            }
            if (leftHand != null) space = leftHand.parent;
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        Vector3 ToWorld(Vector3 p) => space != null ? space.TransformPoint(p) : p;
        Quaternion ToWorld(Quaternion q) => space != null ? space.rotation * q : q;

        /// <summary>
        /// 有實體頭顯（Quest Link／Quest 本機）在跑。OpenXR 載入成功就算：
        /// 編輯器按 Play 時 isDeviceActive 要等頭顯戴上、畫面送出後才會變 true，可能晚好幾秒。
        /// 沒接頭顯時 OpenXR 會初始化失敗，activeLoader 是 null。
        /// </summary>
        public static bool HeadsetActive
        {
            get
            {
                if (XRSettings.isDeviceActive) return true;
                var gs = UnityEngine.XR.Management.XRGeneralSettings.Instance;
                return gs != null && gs.Manager != null && gs.Manager.activeLoader != null;
            }
        }

        /// <summary>
        /// 讀 Input System 的追蹤狀態。實體頭顯和 XR 模擬器的手把都是 XRController，都有 isTracked。
        /// 找不到裝置時退回舊的啟發式判斷（手把停在原點附近 = 沒追蹤）。
        /// </summary>
        bool ControllerTracked(XRControllerDevice device, Transform t)
        {
            if (t == null) return false;
            if (device != null && device.added) return device.isTracked.isPressed;
            return t.localPosition.sqrMagnitude > 0.0001f;
        }

        void UpdateTracking()
        {
            TrackingSource = HeadsetActive ? Source.Headset
                           : (XRControllerDevice.leftHand != null || XRControllerDevice.rightHand != null) ? Source.Simulator
                           : Source.None;

            bool live = head != null &&
                        ControllerTracked(XRControllerDevice.leftHand, leftHand) &&
                        ControllerTracked(XRControllerDevice.rightHand, rightHand) &&
                        (leftHand.position - rightHand.position).sqrMagnitude > 0.0025f;
            HandsLive = live;

            if (live)
            {
                if (space == null) space = leftHand.parent;
                lPos = Local(leftHand.position); rPos = Local(rightHand.position);
                lRot = LocalRot(leftHand.rotation); rRot = LocalRot(rightHand.rotation);
                lostTimer = 0f;
                HandsTracked = true;
            }
            else
            {
                lostTimer += Time.deltaTime;
                if (!HandsTracked || lostTimer > trackingLossGrace) HandsTracked = false;
            }
        }

        Vector3 Local(Vector3 w) => space != null ? space.InverseTransformPoint(w) : w;
        Quaternion LocalRot(Quaternion w) => space != null ? Quaternion.Inverse(space.rotation) * w : w;

        void Measure(out float headToHandsY, out float handsDiffY, out float lateral, out float forward)
        {
            Vector3 l = LeftPos, r = RightPos;
            Vector3 mid = (l + r) * 0.5f;
            Vector3 fwd = BodyForward();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 d = head.position - mid;
            headToHandsY = d.y;
            handsDiffY = l.y - r.y;
            lateral = Vector3.Dot(d, right);
            forward = -Vector3.Dot(d, fwd); // 托盤在頭前方多遠
        }

        /// <summary>頭部側傾角（度）：頭的右方向跟水平面的夾角，低頭看托盤時也準。</summary>
        float HeadRoll()
        {
            if (head == null) return 0f;
            return Mathf.Asin(Mathf.Clamp(head.right.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        /// <summary>校正時雙手的平均俯仰角（度），托盤用它當「水平」的基準。</summary>
        public float BaseHandPitch { get; private set; }

        /// <summary>雙手平均俯仰角（度）。</summary>
        public float HandPitch()
        {
            return (Mathf.DeltaAngle(0f, LeftRot.eulerAngles.x) + Mathf.DeltaAngle(0f, RightRot.eulerAngles.x)) * 0.5f;
        }

        /// <summary>
        /// 身體朝向：用左右手連線的垂直方向，不受轉頭影響。沒有手把時退回頭的朝向。
        /// </summary>
        public Vector3 BodyForward()
        {
            if (HandsTracked)
            {
                Vector3 across = Vector3.ProjectOnPlane(RightPos - LeftPos, Vector3.up);
                if (across.sqrMagnitude > 0.01f)
                {
                    Vector3 f = Vector3.Cross(across.normalized, Vector3.up);
                    if (head != null && Vector3.Dot(f, head.forward) < 0f) f = -f;
                    return f.normalized;
                }
            }
            Vector3 hf = head != null ? Vector3.ProjectOnPlane(head.forward, Vector3.up) : Vector3.forward;
            return hf.sqrMagnitude > 1e-4f ? hf.normalized : Vector3.forward;
        }

        /// <summary>校正前檢查：手把要追蹤到、兩手大致等高，才算「站直平端」。</summary>
        public bool ReadyToCalibrate(out string reason)
        {
            reason = "";
            if (head == null) { reason = "找不到頭顯"; return false; }
            if (!HandsLive) { reason = "請把兩隻手把都拿在頭顯看得到的地方"; return false; }
            if (Mathf.Abs(LeftPos.y - RightPos.y) > 0.06f) { reason = "請讓兩手一樣高"; return false; }
            if (Mathf.Abs(HeadRoll()) > 10f) { reason = "請把頭擺正"; return false; }
            return true;
        }

        public bool Calibrate()
        {
            AutoFind();
            UpdateTracking();
            baseRoll = HeadRoll();
            sShrug = sHike = sLean = sBend = 0f;
            if (!HandsTracked) { IsCalibrated = head != null; return IsCalibrated; }
            Measure(out baseHeadToHandsY, out baseHandsDiffY, out baseLateral, out baseForward);
            BaseHandPitch = HandPitch();
            IsCalibrated = true;
            return true;
        }

        void Update()
        {
            // 校正前也更新，讓托盤一開始就放在手上，不會在校正那一刻從頭前方瞬移到手上而晃動
            UpdateTracking();
            if (!IsCalibrated || head == null) { CompensationLevel = 0f; Dominant = Compensation.None; return; }

            float shrug = 0f, hike = 0f, lean = 0f, bend = 0f;

            float roll = Mathf.Abs(Mathf.DeltaAngle(baseRoll, HeadRoll()));
            float rollRatio = roll / headRollThreshold;

            // 鍵盤模擬：沒戴頭顯時按住 F1~F4 假裝做出代償，方便在編輯器測警報流程
            float kShrug = 0f, kHike = 0f, kLean = 0f, kBend = 0f;
            SimulatingKey = false;
            var kb = Keyboard.current;
            if (keyboardSimulation && !HeadsetActive && kb != null)
            {
                if (kb.f1Key.isPressed) kShrug = simShrug;
                if (kb.f2Key.isPressed) kHike = simHike;
                if (kb.f3Key.isPressed) kLean = simLean;
                if (kb.f4Key.isPressed) kBend = simBend;
                SimulatingKey = kShrug + kHike + kLean + kBend > 0f;
            }

            if (HandsTracked)
            {
                Measure(out float hy, out float diff, out float lat, out float fw);
                hy -= kShrug; diff += kHike; lat += kLean; fw -= kBend;
                shrug = Mathf.Max(0f, baseHeadToHandsY - hy) / shrugThreshold;
                hike = Mathf.Abs(diff - baseHandsDiffY) / shoulderHikeThreshold;
                lean = Mathf.Max(Mathf.Abs(lat - baseLateral) / lateralLeanThreshold, rollRatio);
                bend = Mathf.Max(0f, baseForward - fw) / forwardBendThreshold;
            }
            else
            {
                shrug = kShrug / shrugThreshold;
                hike = kHike / shoulderHikeThreshold;
                lean = Mathf.Max(rollRatio, kLean / lateralLeanThreshold);
                bend = kBend / forwardBendThreshold;
            }

            float k = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
            sShrug = Mathf.Lerp(sShrug, shrug, k);
            sHike = Mathf.Lerp(sHike, hike, k);
            sLean = Mathf.Lerp(sLean, lean, k);
            sBend = Mathf.Lerp(sBend, bend, k);

            ShrugRatio = sShrug; HikeRatio = sHike; LeanRatio = sLean; BendRatio = sBend;

            float max = 0f; Dominant = Compensation.None;
            Pick(sShrug, Compensation.Shrug, ref max);
            Pick(sHike, Compensation.ShoulderHike, ref max);
            Pick(sLean, Compensation.LateralLean, ref max);
            Pick(sBend, Compensation.ForwardBend, ref max);

            CompensationLevel = max <= deadZone ? 0f : (max - deadZone) / (1f - deadZone);
            if (CompensationLevel <= 0f) Dominant = Compensation.None;
        }

        void Pick(float v, Compensation c, ref float max)
        {
            if (v > max) { max = v; Dominant = c; }
        }

        public static string Label(Compensation c)
        {
            switch (c)
            {
                case Compensation.Shrug: return "聳肩";
                case Compensation.ShoulderHike: return "單側聳肩";
                case Compensation.LateralLean: return "側彎";
                case Compensation.ForwardBend: return "前彎";
                default: return "穩定";
            }
        }
    }
}
