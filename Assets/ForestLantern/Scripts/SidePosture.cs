using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using XRControllerDevice = UnityEngine.InputSystem.XR.XRController;

namespace ForestLantern
{
    /// <summary>
    /// 肩膀復健的姿勢判定（左右分開）。Quest 3S 只有頭顯和兩隻手把，所以：
    ///   手臂高度 = 把蠟燭抬到「眼睛高度往下 targetBelowEye」（約胸口高度，比肩低一點）並保持住，太低或太高都算偏離
    ///   兩邊一樣高 = 左右手高度差超過 unevenTolerance，離目標比較遠的那隻手要修正
    /// 頭只影響視角：轉頭、低頭、歪頭都不會扣火力。目標高度用這一關看過的「最高眼睛高度」（站直時的身高）
    /// 往下 targetBelowEye 算，低頭看蠟燭也不會讓目標跟著往下跑。
    /// （歪身、前彎的偵測靠頭的位置，依需求已不計入代償，只保留數值給之後參考。）
    /// </summary>
    public class SidePosture : MonoBehaviour
    {
        public enum Side { Left = 0, Right = 1 }
        public enum Kind { None, Shrug, Lean, Bend, Low, High, Uneven }

        [Header("追蹤點（留空會自動在 XR Origin 裡找）")]
        public Transform head;
        public Transform leftHand;
        public Transform rightHand;

        [Header("手臂高度（治療師可依患者調整，單位：公尺）")]
        [Tooltip("目標手部高度：眼睛高度往下多少。0.45 約胸口高度（比肩低一點，手臂往前抬約 60～70 度，展示版）；0.25 約與肩同高")]
        public float targetBelowEye = 0.45f;
        [Tooltip("手偏離目標高度多少算「到門檻」（低於門檻 deadZone 比例內不扣火）")]
        public float heightTolerance = 0.12f;
        [Tooltip("左右手高度差多少算「到門檻」")]
        public float unevenTolerance = 0.08f;

        [Header("身體門檻（單位：公尺／度）")]
        [Tooltip("上半身追蹤：肩膀比出發時抬高多少算聳肩（公尺）")]
        public float shrugThreshold = 0.035f;
        [Tooltip("有 Quest 上半身追蹤時，直接用肩膀高度判斷聳肩；沒有就只用手把高度")]
        public bool useBodyTracking = true;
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
        [Tooltip("電腦上兩手預設在目標高度。按住 F1 左手放太低、F2 右手放太低、F6 左手抬太高、F7 右手抬太高、F8／F9 左／右肩聳起來")]
        public bool keyboardSimulation = true;

        public bool IsCalibrated { get; private set; }
        public bool HandsTracked { get; private set; }
        public bool HandsLive { get; private set; }
        public bool SimulatingKey { get; private set; }
        /// <summary>這一幀有用到上半身追蹤（肩膀）。</summary>
        public bool BodyTracked { get; private set; }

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
        /// <summary>這隻手臂高度的偏離比例（1 = 剛好達門檻），和該往哪修正：+1 往上、-1 往下、0 不用動。</summary>
        public float ArmRatio(Side s) => armRatio[(int)s];
        public int ArmDir(Side s) => armDir[(int)s];
        /// <summary>這隻手現在離目標高度多少（公尺，正 = 太高）。</summary>
        public float ArmError(Side s) => armErr[(int)s];
        /// <summary>兩手都在目標高度附近、而且一樣高（出發條件）。</summary>
        public bool ArmsReady => armRatio[0] <= deadZone && armRatio[1] <= deadZone;
        public float LeanRatio(Side s) => s == Side.Left ? sLeanL : sLeanR;
        public float BendRatio => sBend;

        float baseHeadToL, baseHeadToR, baseLateral, baseForward, baseRoll;
        readonly Quaternion[] baseHandRot = { Quaternion.identity, Quaternion.identity };
        float sShrugL, sShrugR, sLeanL, sLeanR, sBend;
        readonly float[] armRatio = new float[2];
        readonly int[] armDir = new int[2];
        readonly float[] armErr = new float[2];
        readonly Kind[] armKind = new Kind[2];
        float eyeRef = float.NegativeInfinity;
        float baseShoulderL, baseShoulderR;
        float mouseOffL, mouseOffR;   // 電腦測試：滾輪調出來的手高度偏移（公尺）
        bool shoulderBase;
        /// <summary>目前用來算目標高度的站姿眼睛高度（XR Origin 座標）。</summary>
        public float StandingEye => eyeRef;
        float lostTimer;
        Transform space;
        /// <summary>手把／手部追蹤座標所在的 Camera Offset。</summary>
        public Transform Space => space;

        void Awake()
        {
            AutoFind();
            if (useBodyTracking && HeadsetActive) _ = BodyTracker.Instance;
        }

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
            // 每隻手：有手部追蹤（沒拿手把）就用手掌，否則用手把
            bool okL = SourcePose(0, XRControllerDevice.leftHand, leftHand, out Vector3 pL, out Quaternion rL);
            bool okR = SourcePose(1, XRControllerDevice.rightHand, rightHand, out Vector3 pR, out Quaternion rR);
            bool live = head != null && okL && okR && (pL - pR).sqrMagnitude > 0.0025f;
            HandsLive = live;
            if (live)
            {
                handPos[0] = pL; handPos[1] = pR;
                handRot[0] = rL; handRot[1] = rR;
                lostTimer = 0f;
                HandsTracked = true;
            }
            else
            {
                lostTimer += Time.deltaTime;
                if (lostTimer > trackingLossGrace) HandsTracked = false;
            }
        }

        /// <summary>這隻手現在是不是用手部追蹤（沒拿手把）。</summary>
        public static bool UsingHand(Side s) => HandTracking.Tracked((int)s);

        bool SourcePose(int i, XRControllerDevice device, Transform t, out Vector3 pos, out Quaternion rot)
        {
            if (space == null && t != null) space = t.parent;
            if (HandTracking.TryGetPalm(i, out pos, out rot))   // 已經是 Camera Offset 座標
            {
                // 手掌的 Y 軸朝手背；轉成跟手把握把一樣（Y 朝上、Z 朝前），蠟燭才會直直拿著
                rot *= Quaternion.Euler(0f, 0f, i == 0 ? -90f : 90f);
                return true;
            }
            pos = Vector3.zero; rot = Quaternion.identity;
            if (!Tracked(device, t)) return false;
            pos = Local(t.position); rot = LocalRot(t.rotation);
            return true;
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
            if (!HandsLive) { reason = "請把兩隻手（或手把）放在頭顯看得到的地方"; return false; }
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
            shoulderBase = false;
            CaptureShoulders();
            if (head == null) return IsCalibrated = false;
            if (HandsTracked)
            {
                Measure(out baseHeadToL, out baseHeadToR, out baseLateral, out baseForward);
                baseHandRot[0] = HandRot(Side.Left);
                baseHandRot[1] = HandRot(Side.Right);
            }
            return IsCalibrated = true;
        }

        /// <summary>出發時的肩膀高度當基準（之後聳肩就是比這個高）。</summary>
        void CaptureShoulders()
        {
            var bt = useBodyTracking && HeadsetActive ? BodyTracker.Instance : null;
            if (bt == null || !bt.Valid) return;
            baseShoulderL = bt.LeftShoulderLift;
            baseShoulderR = bt.RightShoulderLift;
            shoulderBase = true;
        }

        void Update()
        {
            UpdateTracking();
            float k = 1f - Mathf.Exp(-smoothing * Time.deltaTime);

            // 鍵盤模擬（沒戴頭顯）
            float kLowL = 0f, kLowR = 0f, kLean = 0f, kBend = 0f, kShrugL = 0f, kShrugR = 0f;
            SimulatingKey = false;
            var kb = Keyboard.current;
            bool sim = keyboardSimulation && !HeadsetActive;
            if (sim && kb != null)
            {
                if (kb.f1Key.isPressed) kLowL -= heightTolerance * 1.6f;
                if (kb.f2Key.isPressed) kLowR -= heightTolerance * 1.6f;
                if (kb.f6Key.isPressed) kLowL += heightTolerance * 1.6f;
                if (kb.f7Key.isPressed) kLowR += heightTolerance * 1.6f;
                if (kb.f3Key.isPressed) kLean -= leanThreshold * 1.6f;
                if (kb.f4Key.isPressed) kLean += leanThreshold * 1.6f;
                if (kb.f5Key.isPressed) kBend = bendThreshold * 1.6f;
                if (kb.f8Key.isPressed) kShrugL = 1.6f;
                if (kb.f9Key.isPressed) kShrugR = 1.6f;

                // 滑鼠測試：滾輪調兩手高度（按住 Shift 只動左手、Ctrl 只動右手），滑鼠中鍵兩手回到剛好的高度
                var mouse = Mouse.current;
                if (mouse != null)
                {
                    float wheel = mouse.scroll.ReadValue().y;
                    if (Mathf.Abs(wheel) > 0.01f)
                    {
                        float step = Mathf.Sign(wheel) * 0.025f;
                        bool onlyL = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                        bool onlyR = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
                        if (!onlyR) mouseOffL = Mathf.Clamp(mouseOffL + step, -0.4f, 0.4f);
                        if (!onlyL) mouseOffR = Mathf.Clamp(mouseOffR + step, -0.4f, 0.4f);
                    }
                    if (mouse.middleButton.wasPressedThisFrame) mouseOffL = mouseOffR = 0f;
                }
                kLowL += mouseOffL;
                kLowR += mouseOffR;
                SimulatingKey = Mathf.Abs(kLowL) + Mathf.Abs(kLowR) + Mathf.Abs(kLean) + kBend + kShrugL + kShrugR > 0f;
            }

            // ---- 手臂高度：不用先校正，拿起蠟燭就開始提示
            float errL, errR;
            if (sim || !HandsTracked || head == null)
            {
                // 電腦測試：兩手預設剛好在目標高度，只看按鍵
                errL = kLowL; errR = kLowR;
            }
            else
            {
                // 站直時的眼睛高度：只會往上更新，低頭、彎腰不會讓目標往下
                eyeRef = Mathf.Max(eyeRef, Local(head.position).y);
                float target = eyeRef - targetBelowEye;
                errL = handPos[0].y - target;
                errR = handPos[1].y - target;
            }
            armErr[0] = Mathf.Lerp(armErr[0], errL, k);
            armErr[1] = Mathf.Lerp(armErr[1], errR, k);
            for (int i = 0; i < 2; i++)
            {
                float e = armErr[i];
                armRatio[i] = Mathf.Abs(e) / heightTolerance;
                armDir[i] = e < 0f ? 1 : -1;
                armKind[i] = e < 0f ? Kind.Low : Kind.High;
            }
            // 兩邊不一樣高：離目標比較遠的那隻手往另一隻手的方向修正
            float diff = armErr[0] - armErr[1];
            float uneven = Mathf.Abs(diff) / unevenTolerance;
            int far = Mathf.Abs(armErr[0]) >= Mathf.Abs(armErr[1]) ? 0 : 1;
            if (uneven > armRatio[far])
            {
                armRatio[far] = uneven;
                armKind[far] = Kind.Uneven;
                armDir[far] = (far == 0 ? -diff : diff) > 0f ? 1 : -1;
            }
            for (int i = 0; i < 2; i++) if (armRatio[i] <= deadZone) armDir[i] = 0;

            if (!IsCalibrated || head == null)
            {
                // 還沒出發：只看手臂高度（給箭頭用），不扣火
                level[0] = level[1] = 0f; kind[0] = kind[1] = Kind.None;
                return;
            }

            // ---- 身體：歪身、前彎（和出發時的站姿比）
            float roll = Mathf.DeltaAngle(baseRoll, HeadRoll());
            float leanL, leanR, bend;
            if (HandsTracked && !sim)
            {
                Measure(out float hl, out float hr, out float lat, out float fw);
                float dLat = lat - baseLateral;
                leanL = Mathf.Max(Mathf.Max(0f, -dLat) / leanThreshold, Mathf.Max(0f, -roll) / headRollThreshold);
                leanR = Mathf.Max(Mathf.Max(0f, dLat) / leanThreshold, Mathf.Max(0f, roll) / headRollThreshold);
                bend = Mathf.Max(0f, baseForward - fw) / bendThreshold;
            }
            else
            {
                leanL = Mathf.Max(Mathf.Max(0f, -kLean) / leanThreshold, Mathf.Max(0f, -roll) / headRollThreshold);
                leanR = Mathf.Max(Mathf.Max(0f, kLean) / leanThreshold, Mathf.Max(0f, roll) / headRollThreshold);
                bend = kBend / bendThreshold;
            }

            sLeanL = Mathf.Lerp(sLeanL, leanL, k);
            sLeanR = Mathf.Lerp(sLeanR, leanR, k);
            sBend = Mathf.Lerp(sBend, bend, k);
            // ---- 聳肩：有上半身追蹤就直接看肩膀比出發時抬高多少
            float shL = kShrugL, shR = kShrugR;
            BodyTracked = false;
            var bt = useBodyTracking && !sim ? BodyTracker.Instance : null;
            if (bt != null && bt.Valid)
            {
                if (!shoulderBase) CaptureShoulders();
                shL = Mathf.Max(0f, bt.LeftShoulderLift - baseShoulderL) / shrugThreshold;
                shR = Mathf.Max(0f, bt.RightShoulderLift - baseShoulderR) / shrugThreshold;
                BodyTracked = true;
            }
            sShrugL = Mathf.Lerp(sShrugL, shL, k);
            sShrugR = Mathf.Lerp(sShrugR, shR, k);

            // 頭只影響視角：歪身、前彎不計入（看手臂高度、兩邊一樣高、聳肩）
            Resolve(0, armRatio[0], armKind[0], sShrugL);
            Resolve(1, armRatio[1], armKind[1], sShrugR);
        }

        void Resolve(int i, float arm, Kind armK, float shrug)
        {
            float max = arm; Kind kd = armK;
            if (shrug > max) { max = shrug; kd = Kind.Shrug; }
            level[i] = max <= deadZone ? 0f : (max - deadZone) / (1f - deadZone);
            kind[i] = level[i] > 0f ? kd : Kind.None;
        }

        public static string SideLabel(Side s) => s == Side.Left ? "左" : "右";

        public static string KindLabel(Kind k)
        {
            switch (k)
            {
                case Kind.Shrug: return "聳肩";
                case Kind.Low: return "手太低";
                case Kind.High: return "手太高";
                case Kind.Uneven: return "兩手不一樣高";
                case Kind.Lean: return "歪身";
                case Kind.Bend: return "前彎";
                default: return "穩定";
            }
        }
    }
}
