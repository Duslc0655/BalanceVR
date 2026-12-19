using UnityEngine;
using UnityEngine.UI;

namespace ForestLantern
{
    /// <summary>
    /// 蠟燭上方的平衡提示箭頭（只有箭頭、不寫字）：這側姿勢跑掉時才淡淡出現，指向該修正的方向；擺正就消失。
    ///   聳肩 → 往下（肩膀放下）
    ///   歪身 → 指回身體中間
    ///   前彎 → 往上（抬頭挺直）
    ///   手腕歪 → 指向把蠟燭扶正的方向
    /// 由 Candle 在 Start 時自動建立，不需要放進場景。
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class BalanceArrow : MonoBehaviour
    {
        public Candle candle;
        [Tooltip("箭頭在燭芯上方多高（公尺）")]
        public float heightAboveCandle = 0.2f;
        [Tooltip("箭頭大小（公尺）")]
        public float arrowSize = 0.07f;
        public Color color = new Color(0.62f, 0.95f, 1f, 1f);
        [Tooltip("淡入淡出速度")]
        public float fadeSpeed = 6f;

        Canvas canvas;
        CanvasGroup group;
        RectTransform arrowRt;
        Image arrowImg;
        Transform cam;
        float alpha;
        Vector3 lastDir = Vector3.down;

        const float CanvasScale = 0.001f;

        static Sprite arrowSprite;

        void Start()
        {
            gameObject.layer = 0;
            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 5;
            transform.localScale = Vector3.one * CanvasScale;
            ((RectTransform)transform).sizeDelta = new Vector2(200f, 200f);
            group = gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;

            float px = arrowSize / CanvasScale;
            var ago = new GameObject("Arrow");
            ago.transform.SetParent(transform, false);
            arrowRt = ago.AddComponent<RectTransform>();
            arrowRt.sizeDelta = new Vector2(px, px);
            arrowImg = ago.AddComponent<Image>();
            arrowImg.sprite = ArrowSprite();
            arrowImg.color = color;
            arrowImg.raycastTarget = false;
        }

        void LateUpdate()
        {
            if (candle == null) { Destroy(gameObject); return; }
            if (canvas == null) return;
            if (cam == null && Camera.main != null) cam = Camera.main.transform;
            if (cam == null) return;

            bool show = Decide(out Vector3 dir, out float severity);
            if (show) lastDir = dir;
            float target = show ? Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(severity)) : 0f;
            alpha = Mathf.MoveTowards(alpha, target, fadeSpeed * Time.deltaTime);
            group.alpha = alpha;
            if (alpha <= 0.001f) return;

            // 放在燭火上方，面向玩家
            Vector3 basePos = (candle.flamePivot != null ? candle.flamePivot.position : candle.transform.position) + Vector3.up * heightAboveCandle;
            Vector3 look = basePos - cam.position;
            if (look.sqrMagnitude < 1e-4f) look = cam.forward;
            transform.SetPositionAndRotation(basePos, Quaternion.LookRotation(look, Vector3.up));

            // 把世界方向投影到面板上，決定箭頭在畫面裡指哪
            Vector3 right = transform.right, up = transform.up;
            Vector2 d2 = new Vector2(Vector3.Dot(lastDir, right), Vector3.Dot(lastDir, up));
            if (d2.sqrMagnitude < 0.04f) d2 = Vector2.up;
            d2.Normalize();
            float ang = Mathf.Atan2(d2.y, d2.x) * Mathf.Rad2Deg;
            arrowRt.localRotation = Quaternion.Euler(0f, 0f, ang);
            // 沿著箭頭方向輕輕推動，像在提醒「往這邊」
            float bob = (Mathf.Sin(Time.time * 5f) * 0.5f + 0.5f) * 12f;
            arrowRt.anchoredPosition = d2 * bob;
        }

        bool Decide(out Vector3 dir, out float severity)
        {
            dir = Vector3.zero; severity = 0f;
            var game = LanternGame.Instance;
            if (game == null || game.CurrentState != LanternGame.State.Walking) return false;
            var p = candle.posture;
            if (p == null || !p.IsCalibrated) return false;
            if (!candle.Lit || !candle.Held) return false;

            var side = candle.side;
            float lv = p.Level(side);
            Vector3 fwd = p.BodyForward();
            Vector3 bodyRight = Vector3.Cross(Vector3.up, fwd).normalized;
            if (lv > 0f)
            {
                severity = lv;
                switch (p.KindOf(side))
                {
                    case SidePosture.Kind.Shrug:
                        dir = Vector3.down; return true;
                    case SidePosture.Kind.Lean:
                        // 往左歪就指回右邊，往右歪就指回左邊
                        dir = side == SidePosture.Side.Left ? bodyRight : -bodyRight; return true;
                    case SidePosture.Kind.Bend:
                        dir = Vector3.up; return true;
                }
            }
            if (candle.TiltExcess > 0.05f)
            {
                // 蠟燭往哪邊倒，就指向反方向把它扶正
                Vector3 h = Vector3.ProjectOnPlane(candle.TiltUp, Vector3.up);
                dir = h.sqrMagnitude > 1e-4f ? -h.normalized : Vector3.up;
                severity = candle.TiltExcess;
                return true;
            }
            return false;
        }

        /// <summary>程式畫一個朝右的圓角箭頭（白色本體＋深色描邊），不需要貼圖檔。</summary>
        static Sprite ArrowSprite()
        {
            if (arrowSprite != null) return arrowSprite;
            const int N = 128;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "BalanceArrow" };
            Vector2[] poly =
            {
                new Vector2(14, 52), new Vector2(72, 52), new Vector2(72, 22), new Vector2(116, 64),
                new Vector2(72, 106), new Vector2(72, 76), new Vector2(14, 76)
            };
            var px = new Color32[N * N];
            Color body = Color.white, rim = new Color(0.08f, 0.12f, 0.2f, 1f);
            const float rimW = 5f;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    float d = SignedDistance(p, poly); // 負 = 在裡面
                    Color c;
                    if (d < -rimW) c = body;
                    else if (d < -rimW + 1f) c = Color.Lerp(body, rim, d + rimW);
                    else if (d < 0f) c = rim;
                    else c = new Color(rim.r, rim.g, rim.b, Mathf.Clamp01(1f - d));
                    px[y * N + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply();
            arrowSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
            return arrowSprite;
        }

        static float SignedDistance(Vector2 p, Vector2[] poly)
        {
            float best = float.MaxValue;
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                Vector2 a = poly[j], b = poly[i];
                Vector2 ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                best = Mathf.Min(best, (p - (a + ab * t)).magnitude);
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside ? -best : best;
        }
    }
}
