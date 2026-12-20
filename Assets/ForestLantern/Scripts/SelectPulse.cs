using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 手部追蹤「選擇」的提示：手指快要捏起來、手又靠近時，東西會輕輕放大、一跳一跳，表示「捏下去就會拿起這個」。
    /// 每一格都要呼叫 Hover() 才會維持，沒呼叫就自己縮回去。
    /// </summary>
    public class SelectPulse : MonoBehaviour
    {
        Vector3 baseScale;
        int lastHoverFrame = -10;
        float k;

        public static void Hover(Component target)
        {
            if (target == null) return;
            var p = target.GetComponent<SelectPulse>();
            if (p == null) { p = target.gameObject.AddComponent<SelectPulse>(); p.baseScale = target.transform.localScale; }
            p.lastHoverFrame = Time.frameCount;
        }

        /// <summary>拿起來之前先恢復原本大小。</summary>
        public static void Clear(Component target)
        {
            if (target == null) return;
            var p = target.GetComponent<SelectPulse>();
            if (p == null) return;
            p.k = 0f; p.lastHoverFrame = -10;
            target.transform.localScale = p.baseScale;
        }

        void LateUpdate()
        {
            bool on = Time.frameCount - lastHoverFrame <= 1;
            float target = on ? 1f : 0f;
            if (k == 0f && target == 0f) return;
            k = Mathf.MoveTowards(k, target, Time.deltaTime * 6f);
            float s = 1f + k * (0.1f + 0.03f * Mathf.Sin(Time.time * 9f));
            transform.localScale = baseScale * s;
        }
    }
}
