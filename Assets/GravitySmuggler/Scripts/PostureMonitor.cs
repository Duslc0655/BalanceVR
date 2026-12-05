using UnityEngine;

namespace GravitySmuggler
{
    /// <summary>
    /// 用頭顯與兩隻手把的相對位置估算代償動作。
    /// 校正時記錄玩家「正確姿勢」的基準，之後只看偏離基準多少，所以身高、手長不同都適用。
    /// </summary>
    public class PostureMonitor : MonoBehaviour
    {
        public enum Compensation { None, Shrug, ShoulderHike, LateralLean, ForwardBend }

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
        [Tooltip("頭部側傾幾度也算側彎")]
        public float headRollThreshold = 12f;
        [Tooltip("頭往前靠近托盤多少算前彎")]
        public float forwardBendThreshold = 0.10f;
        [Range(0f, 0.9f), Tooltip("低於門檻這個比例的偏移視為正常晃動")]
        public float deadZone = 0.45f;
        [Tooltip("數值平滑，避免追蹤雜訊誤觸")]
        public float smoothing = 10f;

        public bool IsCalibrated { get; private set; }
        public bool HandsTracked { get; private set; }

        /// <summary>0 = 姿勢完美，1 = 剛好達門檻，&gt;1 = 超過。</summary>
        public float CompensationLevel { get; private set; }
        public Compensation Dominant { get; private set; }

        public float ShrugRatio { get; private set; }
        public float HikeRatio { get; private set; }
        public float LeanRatio { get; private set; }
        public float BendRatio { get; private set; }

        float baseHeadToHandsY, baseHandsDiffY, baseLateral, baseForward;
        float sShrug, sHike, sLean, sBend;

        void Awake() => AutoFind();

        public void AutoFind()
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            if (leftHand == null) leftHand = FindDeep(transform.root, "Left Controller");
            if (rightHand == null) rightHand = FindDeep(transform.root, "Right Controller");
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        bool HandsValid()
        {
            if (leftHand == null || rightHand == null || head == null) return false;
            // 手把沒追蹤到時通常會停在原點附近
            return (leftHand.position - rightHand.position).sqrMagnitude > 0.0025f &&
                   leftHand.localPosition.sqrMagnitude > 0.0001f &&
                   rightHand.localPosition.sqrMagnitude > 0.0001f;
        }

        void Measure(out float headToHandsY, out float handsDiffY, out float lateral, out float forward)
        {
            Vector3 mid = (leftHand.position + rightHand.position) * 0.5f;
            Vector3 fwd = BodyForward();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 d = head.position - mid;
            headToHandsY = d.y;
            handsDiffY = leftHand.position.y - rightHand.position.y;
            lateral = Vector3.Dot(d, right);
            forward = -Vector3.Dot(d, fwd); // 托盤在頭前方多遠
        }

        /// <summary>
        /// 身體朝向：用左右手連線的垂直方向，不受轉頭影響。沒有手把時退回頭的朝向。
        /// </summary>
        public Vector3 BodyForward()
        {
            if (leftHand != null && rightHand != null)
            {
                Vector3 across = Vector3.ProjectOnPlane(rightHand.position - leftHand.position, Vector3.up);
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

        public bool Calibrate()
        {
            AutoFind();
            HandsTracked = HandsValid();
            if (!HandsTracked) { IsCalibrated = head != null; return IsCalibrated; }
            Measure(out baseHeadToHandsY, out baseHandsDiffY, out baseLateral, out baseForward);
            sShrug = sHike = sLean = sBend = 0f;
            IsCalibrated = true;
            return true;
        }

        void Update()
        {
            // 校正前也更新，讓托盤一開始就放在手上，不會在校正那一刻從頭前方瞬移到手上而晃動
            HandsTracked = HandsValid();
            if (!IsCalibrated || head == null) { CompensationLevel = 0f; Dominant = Compensation.None; return; }

            float shrug = 0f, hike = 0f, lean = 0f, bend = 0f;

            float roll = Mathf.Abs(Mathf.DeltaAngle(0f, head.eulerAngles.z));
            float rollRatio = roll / headRollThreshold;

            if (HandsTracked)
            {
                Measure(out float hy, out float diff, out float lat, out float fw);
                shrug = Mathf.Max(0f, baseHeadToHandsY - hy) / shrugThreshold;
                hike = Mathf.Abs(diff - baseHandsDiffY) / shoulderHikeThreshold;
                lean = Mathf.Max(Mathf.Abs(lat - baseLateral) / lateralLeanThreshold, rollRatio);
                bend = Mathf.Max(0f, baseForward - fw) / forwardBendThreshold;
            }
            else
            {
                lean = rollRatio;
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
