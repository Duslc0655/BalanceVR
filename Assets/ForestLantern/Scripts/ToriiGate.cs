using Unity.XR.CoreUtils;
using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 入口鳥居的空氣牆：
    ///   還沒開始（沒拿蠟燭）→ 不能穿過鳥居走進步道
    ///   開始後一穿過鳥居 → 不能再往回走出鳥居
    /// 跟 PathKeeper 一樣直接推 XR Origin，搖桿移動和真的走路都擋得住。
    /// </summary>
    [DefaultExecutionOrder(1001)]
    public class ToriiGate : MonoBehaviour
    {
        [Tooltip("離鳥居多遠就擋住（公尺）")]
        public float margin = 0.35f;
        public XROrigin origin;

        Transform head;
        bool passed;

        void LateUpdate()
        {
            if (origin == null) origin = FindAnyObjectByType<XROrigin>();
            if (origin == null) return;
            if (head == null) head = origin.Camera != null ? origin.Camera.transform : null;
            var game = LanternGame.Instance;
            if (head == null || game == null) return;

            // 正 = 鳥居裡面（步道那側）
            float d = Vector3.Dot(head.position - transform.position, transform.forward);
            float limitMin = float.NegativeInfinity, limitMax = float.PositiveInfinity;
            switch (game.CurrentState)
            {
                case LanternGame.State.Calibrating:
                    passed = false;
                    limitMax = -margin;
                    break;
                case LanternGame.State.Walking:
                    if (d > margin) passed = true;
                    if (passed) limitMin = margin;
                    break;
                default:
                    if (passed) limitMin = margin;
                    break;
            }
            float target = Mathf.Clamp(d, limitMin, limitMax);
            if (Mathf.Approximately(target, d)) return;

            var cc = origin.GetComponent<CharacterController>();
            bool ccOn = cc != null && cc.enabled;
            if (ccOn) cc.enabled = false;
            origin.transform.position += transform.forward * (target - d);
            if (ccOn) cc.enabled = true;
        }
    }
}
