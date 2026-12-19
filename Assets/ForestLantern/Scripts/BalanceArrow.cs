using UnityEngine;
using UnityEngine.UI;

namespace ForestLantern
{
    /// <summary>
    /// 平衡提示箭頭（只有箭頭、不寫字），姿勢跑掉時才淡淡出現，修正好就消失。
    /// 手的箭頭（每根蠟燭上方一個）：手太低 → 往上；手太高 → 往下；兩手不一樣高 → 離目標遠的那隻手往另一隻對齊。
    ///   拿起蠟燭後、出發前就會提示，帶玩家把手抬到肩膀高度。
    /// 身體的箭頭（視線正前方下面一個）：身體往左歪 → 指向右；往右歪 → 指向左；往前彎 → 往上（抬頭挺直）。
    /// 由 Candle 在 Start 時自動建立，不需要放進場景。
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class BalanceArrow : MonoBehaviour
    {
        public Candle candle;
        [Tooltip("勾起來 = 身體箭頭（放在視線前方），不跟蠟燭")]
        public bool bodyArrow;
        public SidePosture posture;
        [Tooltip("身體箭頭離眼睛多遠、往下多少（公尺）")]
        public float bodyDistance = 0.8f;
        public float bodyBelowEye = 0.18f;

        public static BalanceArrow Body { get; private set; }

        /// <summary>每個場景建立一次身體箭頭。</summary>
        public static void EnsureBody(SidePosture p)
        {
            if (Body != null || p == null) return;
            var a = new GameObject("BodyBalanceArrow").AddComponent<BalanceArrow>();
            a.bodyArrow = true;
            a.posture = p;
            a.arrowSize = 0.09f;
            a.color = new Color(1f, 0.85f, 0.55f, 1f);
            Body = a;
        }

        void OnDestroy() { if (Body == this) Body = null; }
        [Tooltip("箭頭在燭芯上方多高（公尺）")]
        public float heightAboveCandle = 0.04f;
        [Tooltip("箭頭放在蠟燭外側多遠（公尺），不擋住燭火")]
        public float sideOffset = 0.11f;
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
            if (!bodyArrow && candle == null) { Destroy(gameObject); return; }
            if (canvas == null) return;
            if (cam == null && Camera.main != null) cam = Camera.main.transform;
            if (cam == null) return;

            bool show = Decide(out Vector3 dir, out float severity);
            if (show) lastDir = dir;
            float target = show ? Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(severity)) : 0f;
            alpha = Mathf.MoveTowards(alpha, target, fadeSpeed * Time.deltaTime);
            group.alpha = alpha;
            if (alpha <= 0.001f) return;

            // 手的箭頭放在燭火上方；身體箭頭放在視線正前方偏下。都面向玩家
            Vector3 basePos;
            if (bodyArrow)
            {
                Vector3 f = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
                if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
                basePos = cam.position + f.normalized * bodyDistance - Vector3.up * bodyBelowEye;
            }
            else
            {
                // 放在燭火的外側（左手蠟燭放左邊、右手放右邊），跟燭火差不多高
                Vector3 flame = candle.flamePivot != null ? candle.flamePivot.position : candle.transform.position;
                Vector3 camRight = Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized;
                float sx = candle.side == SidePosture.Side.Left ? -1f : 1f;
                basePos = flame + Vector3.up * heightAboveCandle + camRight * sideOffset * sx;
            }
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
            if (game == null) return false;
            var st = game.CurrentState;
            if (bodyArrow) return DecideBody(game, out dir, out severity);

            // 手的箭頭：拿著蠟燭時（出發前也提示），手臂高度不對才出現
            if (st != LanternGame.State.Walking && st != LanternGame.State.Calibrating) return false;
            var p = candle.posture;
            if (p == null || !candle.Held || !candle.Lit) return false;
            int d = p.ArmDir(candle.side);
            if (d == 0) return false;
            dir = d > 0 ? Vector3.up : Vector3.down;
            severity = (p.ArmRatio(candle.side) - p.deadZone) / (1f - p.deadZone);
            return true;
        }

        bool DecideBody(LanternGame game, out Vector3 dir, out float severity)
        {
            dir = Vector3.zero; severity = 0f;
            var p = posture;
            if (game.CurrentState != LanternGame.State.Walking || p == null || !p.IsCalibrated) return false;
            float dz = p.deadZone;
            float l = p.LeanRatio(SidePosture.Side.Left), r = p.LeanRatio(SidePosture.Side.Right), b = p.BendRatio;
            Vector3 fwd = p.BodyForward();
            Vector3 bodyRight = Vector3.Cross(Vector3.up, fwd).normalized;
            float m = Mathf.Max(l, Mathf.Max(r, b));
            if (m <= dz) return false;
            if (m == b) dir = Vector3.up;                 // 往前彎 → 抬頭挺直
            else if (m == l) dir = bodyRight;             // 往左歪 → 回到右邊
            else dir = -bodyRight;                        // 往右歪 → 回到左邊
            severity = (m - dz) / (1f - dz);
            return true;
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
