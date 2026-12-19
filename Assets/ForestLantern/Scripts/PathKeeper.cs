using Unity.XR.CoreUtils;
using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 空氣牆：玩家的頭離參道中心線超過 halfWidth 就把整個 XR Origin 推回來。
    /// 用搖桿移動或真的在房間裡走都有效（碰撞體擋不住真的走路，所以用這個）。
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class PathKeeper : MonoBehaviour
    {
        [Tooltip("參道中心線（每隔約 1 公尺一個點）")]
        public Vector3[] points;
        [Tooltip("離中心線最遠可以走多遠（公尺）")]
        public float halfWidth = 2.0f;
        public XROrigin origin;

        Transform head;

        void LateUpdate()
        {
            if (points == null || points.Length < 2) return;
            if (origin == null) origin = FindAnyObjectByType<XROrigin>();
            if (origin == null) return;
            if (head == null) head = origin.Camera != null ? origin.Camera.transform : null;
            if (head == null) return;

            Vector3 p = head.position; p.y = 0f;
            Vector3 closest = points[0];
            float best = float.MaxValue;
            for (int i = 0; i + 1 < points.Length; i++)
            {
                Vector3 a = points[i], b = points[i + 1];
                a.y = b.y = 0f;
                Vector3 ab = b - a;
                float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
                Vector3 c = a + ab * t;
                float d = (p - c).sqrMagnitude;
                if (d < best) { best = d; closest = c; }
            }
            Vector3 off = p - closest;
            float dist = off.magnitude;
            if (dist <= halfWidth || dist < 1e-4f) return;

            Vector3 push = -off / dist * (dist - halfWidth);
            var cc = origin.GetComponent<CharacterController>();
            bool ccOn = cc != null && cc.enabled;
            if (ccOn) cc.enabled = false;
            origin.transform.position += push;
            if (ccOn) cc.enabled = true;
        }
    }
}
