using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using XRControllerDevice = UnityEngine.InputSystem.XR.XRController;

namespace ForestLantern
{
    /// <summary>
    /// 左右分開偵測代償。Quest 3S 只有頭顯和兩隻手把，所以：
    ///   某側聳肩 = 那隻手相對頭部上升（肩膀往耳朵提）
    ///   某側歪身 = 頭往那側偏移，或頭往那側側傾
    ///   前彎     = 頭往前靠近蠟燭（兩側都算）
    /// 校正那一刻的姿勢當作「正確姿勢」，之後只看偏離多少，所以身高、手長、站姿或坐姿都適用。
    /// </summary>
    public class SidePosture : MonoBehaviour
    {
        public enum Side { Left = 0, Right = 1 }
        public enum Kind { None, Shrug, Lean, Bend }

        [Header("追蹤點（留空會自動在 XR Origin 裡找）")]
        public Transform head;
        public Transform leftHand;
        public Transform rightHand;

        [Header("門檻（治療師可依患者調整，單位：公尺／度）")]
        [Tooltip("某隻手相對頭部上升多少算那側聳肩")]
        public float shrugThreshold = 0.05f;
        [Tooltip("頭往某側偏移多少算歪向那側")]
        public float leanThreshold = 0.07f;
        [Tooltip("頭往某側側傾幾度也算歪向那側")]
        public float headRollThreshold = 10f;
        [Tooltip("頭往前靠近蠟燭多少算前彎")]
        public float bendThreshold = 0.10f;
        [Range(0f, 0.9f), Tooltip("低於門檻這個比例的偏移視為正常晃動")]
        public float deadZone = 0.4f;
        [Tooltip("數值平滑，避免追蹤雜訊誤觸")]
        public float smoothing = 8f;
        [Tooltip("手把短暫失去追蹤時，沿用最後姿勢幾秒")]
        public float trackingLossGrace = 0.5f;

        [Header("鍵盤測試（沒戴頭顯時）")]
        [Tooltip("按住 F1 左聳肩、F2 右聳肩、F3 往左歪、F4 往右歪、F5 前彎")]
        public bool keyboardSimulation = true;

        public bool IsCalibrated { get; private set; }
        public bool HandsTracked { get; private set; }
        public bool HandsLive { get; private set; }
        public bool SimulatingKey { get; private set; }

        readonly float[] level = new float[2];
        readonly Kind[] kind = new Kind[2];
        readonly Vector3[] handPos = new Vector3[2];
        readonly Quaternion[] handRot = { Quaternion.identity, Quaternion.identity };

        /// <summary>0 = 姿勢很好，1 = 剛好達門檻，&gt;1 = 超過。</summary>
        public float Level(Side s) => level[(int)s];
        public Kind KindOf(Side s) => kind[(int)s];
        public Vector3 HandPos(Side s) => space != null ? space.TransformPoint(handPos[(int)s]) : handPos[(int)s];
        public Quaternion HandRot(Side s) => space != null ? space.rotation * handRot[(int)s] : handRot[(int)s];
        public Quaternion BaseHandRot(Side s) => baseHandRot[(int)s];
        /// <summary>這側聳肩、歪身，以及前彎的偏離比例（1 = 剛好達門檻），給平衡提示箭頭用。</summary>
        public float ShrugRatio(Side s) => s == Side.Left ? sShrugL : sShrugR;
        public float LeanRatio(Side s) => s == Side.Left ? sLeanL : sLeanR;
        public float BendRatio => sBend;

        float baseHeadToL, baseHeadToR, baseLateral, baseForward, baseRoll;
        readonly Quaternion[] baseHandRot = { Quaternion.identity, Quaternion.identity };
        float sShrugL, sShrugR, sLeanL, sLeanR, sBend;
        float lostTimer;
        Transform space;

        void Awake() => AutoFind();

        public void AutoFind()
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            var origin = FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
            Transform root = origin != null ? origin.transform : transform.root;
            if (leftHand == null) leftHand = FindDeep(root, "Left Controller");
            if (rightHand == null) rightHand = FindDeep(root, "Right Controller");
            if (leftHand != null) space = leftHand.parent;
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        /// <summary>有實體頭顯（Quest Link／Quest 本機）在跑。</summary>
        public static bool HeadsetActive
        {
            get
            {
                if (XRSettings.isDeviceActive) return true;
                var gs = UnityEngine.XR.Management.XRGeneralSettings.Instance;
                return gs != null && gs.Manager != null && gs.Manager.activeLoader != null;
            }
        }

        static bool Tracked(XRControllerDevice device, Transform t)
        {
            if (t == null) return false;
            if (device != null && device.added) return device.isTracked.isPressed;
            return t.localPosition.sqrMagnitude > 0.0001f;
        }

        void UpdateTracking()
        {
            bool live = head != null &&
                        Tracked(XRControllerDevice.leftHand, leftHand) &&
                        Tracked(XRControllerDevice.rightHand, rightHand) &&
                        (leftHand.position - rightHand.position).sqrMagnitude > 0.0025f;
            HandsLive = live;
            if (live)
            {
                if (space == null) space = leftHand.parent;
                handPos[0] = Local(leftHand.position); handPos[1] = Local(rightHand.position);
                handRot[0] = LocalRot(leftHand.rotation); handRot[1] = LocalRot(rightHand.rotation);
                lostTimer = 0f;
                HandsTracked = true;
            }
            else
            {
                lostTimer += Time.deltaTime;
                if (lostTimer > trackingLossGrace) HandsTracked = false;
            }
        }

        Vector3 Local(Vector3 w) => space != null ? space.InverseTransformPoint(w) : w;
        Quaternion LocalRot(Quaternion w) => space != null ? Quaternion.Inverse(space.rotation) * w : w;

        /// <summary>身體朝向：左右手連線的垂直方向，不受轉頭影響。沒有手把時用頭的朝向。</summary>
        public Vector3 BodyForward()
        {
            if (HandsTracked)
            {
                Vector3 across = Vector3.ProjectOnPlane(HandPos(Side.Right) - HandPos(Side.Left), Vector3.up);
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

        void Measure(out float headToL, out float headToR, out float lateral, out float forward)
        {
            Vector3 l = HandPos(Side.Left), r = HandPos(Side.Right);
            Vector3 mid = (l + r) * 0.5f;
            Vector3 fwd = BodyForward();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 d = head.position - mid;
            headToL = head.position.y - l.y;
            headToR = head.position.y - r.y;
            lateral = Vector3.Dot(d, right);       // 正 = 頭偏右
            forward = -Vector3.Dot(d, fwd);        // 雙手在頭前方多遠
        }

        /// <summary>頭部側傾角（度），正 = 往右傾。</summary>
        float HeadRoll()
        {
            if (head == null) return 0f;
            return -Mathf.Asin(Mathf.Clamp(head.right.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        public bool ReadyToCalibrate(out string reason)
        {
            reason = "";
            if (head == null) { reason = "找不到頭顯"; return false; }
            if (!HandsLive) { reason = "請把兩隻手把拿在頭顯看得到的地方"; return false; }
            if (Mathf.Abs(HandPos(Side.Left).y - HandPos(Side.Right).y) > 0.06f) { reason = "請讓兩手一樣高"; return false; }
            if (Mathf.Abs(HeadRoll()) > 10f) { reason = "請把頭擺正"; return false; }
            return true;
        }

        public bool Calibrate()
        {
            AutoFind();
            UpdateTracking();
            baseRoll = HeadRoll();
            sShrugL = sShrugR = sLeanL = sLeanR = sBend = 0f;
            if (head == null) return IsCalibrated = false;
            if (HandsTracked)
            {
                Measure(out baseHeadToL, out baseHeadToR, out baseLateral, out baseForward);
                baseHandRot[0] = HandRot(Side.Left);
                baseHandRot[1] = HandRot(Side.Right);
            }
            return IsCalibrated = true;
        }

        void Update()
        {
            UpdateTracking();
            if (!IsCalibrated || head == null)
            {
                level[0] = level[1] = 0f; kind[0] = kind[1] = Kind.None;
                return;
            }

            // 鍵盤模擬
            float kShrugL = 0f, kShrugR = 0f, kLean = 0f, kBend = 0f;
            SimulatingKey = false;
            var kb = Keyboard.current;
            if (keyboardSimulation && !HeadsetActive && kb != null)
            {
                if (kb.f1Key.isPressed) kShrugL = shrugThreshold * 1.6f;
                if (kb.f2Key.isPressed) kShrugR = shrugThreshold * 1.6f;
                if (kb.f3Key.isPressed) kLean -= leanThreshold * 1.6f;
                if (kb.f4Key.isPressed) kLean += leanThreshold * 1.6f;
                if (kb.f5Key.isPressed) kBend = bendThreshold * 1.6f;
                SimulatingKey = kShrugL + kShrugR + Mathf.Abs(kLean) + kBend > 0f;
            }

            float roll = Mathf.DeltaAngle(baseRoll, HeadRoll());
            float shrugL, shrugR, leanL, leanR, bend;
            if (HandsTracked)
            {
                Measure(out float hl, out float hr, out float lat, out float fw);
                shrugL = (Mathf.Max(0f, baseHeadToL - hl) + kShrugL) / shrugThreshold;
                shrugR = (Mathf.Max(0f, baseHeadToR - hr) + kShrugR) / shrugThreshold;
                float dLat = lat - baseLateral + kLean;
                leanL = Mathf.Max(Mathf.Max(0f, -dLat) / leanThreshold, Mathf.Max(0f, -roll) / headRollThreshold);
                leanR = Mathf.Max(Mathf.Max(0f, dLat) / leanThreshold, Mathf.Max(0f, roll) / headRollThreshold);
                bend = (Mathf.Max(0f, baseForward - fw) + kBend) / bendThreshold;
            }
            else
            {
                shrugL = kShrugL / shrugThreshold;
                shrugR = kShrugR / shrugThreshold;
                leanL = Mathf.Max(Mathf.Max(0f, -kLean) / leanThreshold, Mathf.Max(0f, -roll) / headRollThreshold);
                leanR = Mathf.Max(Mathf.Max(0f, kLean) / leanThreshold, Mathf.Max(0f, roll) / headRollThreshold);
                bend = kBend / bendThreshold;
            }

            float k = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
            sShrugL = Mathf.Lerp(sShrugL, shrugL, k);
            sShrugR = Mathf.Lerp(sShrugR, shrugR, k);
            sLeanL = Mathf.Lerp(sLeanL, leanL, k);
            sLeanR = Mathf.Lerp(sLeanR, leanR, k);
            sBend = Mathf.Lerp(sBend, bend, k);

            Resolve(0, sShrugL, sLeanL, sBend);
            Resolve(1, sShrugR, sLeanR, sBend);
        }

        void Resolve(int i, float shrug, float lean, float bend)
        {
            float max = shrug; Kind kd = Kind.Shrug;
            if (lean > max) { max = lean; kd = Kind.Lean; }
            if (bend > max) { max = bend; kd = Kind.Bend; }
            level[i] = max <= deadZone ? 0f : (max - deadZone) / (1f - deadZone);
            kind[i] = level[i] > 0f ? kd : Kind.None;
        }

        public static string SideLabel(Side s) => s == Side.Left ? "左" : "右";

        public static string KindLabel(Kind k)
        {
            switch (k)
            {
                case Kind.Shrug: return "聳肩";
                case Kind.Lean: return "歪身";
                case Kind.Bend: return "前彎";
                default: return "穩定";
            }
        }
    }
}
