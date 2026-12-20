using UnityEngine;
using UnityEngine.UI;

namespace ForestLantern
{
    /// <summary>
    /// 教玩家「按住握把鍵拿蠟燭」的 2D 操作提示：蠟燭上方浮一個手把側面小圖，手指一下一下按握把鍵、按下時發光。
    /// 玩家走近桌子（或手靠近蠟燭）才出現；那隻手第一次拿起蠟燭後就不再出現（換關也不會）。
    /// 圖是程式畫的，不需要貼圖檔。由 ForestLevelBuilder 放在每根蠟燭旁。
    /// </summary>
    public class GripHint : MonoBehaviour
    {
        public Candle candle;
        [Tooltip("大廳用：沒有蠟燭時，提示浮在這個東西上方（例如放硬幣的桌子），還沒拿過硬幣才出現")]
        public Transform target;
        [Tooltip("大廳用：給「手離桌子多近」判定的玩家姿勢")]
        public SidePosture posture;
        public SidePosture.Side side;
        [Tooltip("提示浮在蠟燭上方多高（公尺）")]
        public float height = 0.2f;
        [Tooltip("頭離蠟燭多近（水平，公尺）才出現")]
        public float showDistance = 1.4f;
        [Tooltip("或手離蠟燭多近（公尺）也出現")]
        public float handDistance = 0.45f;
        [Tooltip("圖示大小（公尺）")]
        public float size = 0.12f;
        [Tooltip("按一下的週期（秒）")]
        public float period = 1.1f;
        public Color glowColor = new Color(1f, 0.82f, 0.35f, 1f);

        static readonly bool[] learned = new bool[2];
        static Sprite bodySprite, buttonSprite, ringSprite, fingerSprite;

        const float Px = 200f;   // 面板寬（畫布單位）

        CanvasGroup group;
        RectTransform button, ring, finger;
        Image buttonImg, ringImg;
        // 手部追蹤（沒拿手把）時改成「食指和拇指捏起來」的圖示
        RectTransform controllerRoot, pinchRoot, pinchIndex, pinchThumb, pinchRing;
        Image pinchRingImg;
        Transform cam;
        float alpha;

        void Start()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 6;
            var rt = (RectTransform)transform;
            rt.sizeDelta = new Vector2(Px, Px);
            transform.localScale = Vector3.one * (size / Px);
            group = gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;

            controllerRoot = Group("Controller");
            pinchRoot = Group("Pinch");
            parentForMake = pinchRoot;
            pinchRing = Make("PinchRing", RingSprite(), Vector2.zero, new Vector2(70f, 70f), out pinchRingImg);
            pinchRingImg.color = new Color(glowColor.r, glowColor.g, glowColor.b, 0f);
            pinchIndex = Make("Index", FingerSprite(), Vector2.zero, new Vector2(110f, 34f), out _);
            pinchThumb = Make("Thumb", FingerSprite(), Vector2.zero, new Vector2(84f, 38f), out _);
            pinchRoot.gameObject.SetActive(false);
            parentForMake = controllerRoot;

            // 手把側面：握把鍵在左手手把的右側、右手手把的左側（手指從內側扣）
            float mirror = side == SidePosture.Side.Left ? 1f : -1f;
            ring = Make("Ring", RingSprite(), new Vector2(26f * mirror, -12f), new Vector2(70f, 70f), out ringImg);
            ringImg.color = new Color(glowColor.r, glowColor.g, glowColor.b, 0f);
            Make("Body", BodySprite(), Vector2.zero, new Vector2(Px, Px), out var bodyImg);
            if (mirror < 0f) bodyImg.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
            button = Make("GripButton", ButtonSprite(), new Vector2(26f * mirror, -12f), new Vector2(22f, 44f), out buttonImg);
            finger = Make("Finger", FingerSprite(), new Vector2(66f * mirror, -12f), new Vector2(56f, 28f), out _);
            if (mirror < 0f) finger.localScale = new Vector3(-1f, 1f, 1f);
        }

        Transform parentForMake;

        RectTransform Group(string n)
        {
            var go = new GameObject(n, typeof(RectTransform));
            go.transform.SetParent(transform, false);
            var r = (RectTransform)go.transform;
            r.sizeDelta = new Vector2(Px, Px);
            return r;
        }

        RectTransform Make(string n, Sprite s, Vector2 pos, Vector2 sz, out Image img)
        {
            var go = new GameObject(n);
            go.transform.SetParent(parentForMake != null ? parentForMake : transform, false);
            var r = go.AddComponent<RectTransform>();
            r.sizeDelta = sz;
            r.anchoredPosition = pos;
            img = go.AddComponent<Image>();
            img.sprite = s;
            img.raycastTarget = false;
            return r;
        }

        void LateUpdate()
        {
            if ((candle == null && target == null) || group == null) return;
            if (cam == null && Camera.main != null) cam = Camera.main.transform;
            if (candle != null && candle.Held) learned[(int)side] = true;
            if (cam == null) return;

            Vector3 c = candle != null ? candle.transform.position : target.position;
            Vector3 d = cam.position - c; d.y = 0f;
            bool near = d.magnitude < showDistance;
            var p = candle != null ? candle.posture : posture;
            if (!near && p != null && p.HandsTracked)
                near = Vector3.Distance(p.HandPos(SidePosture.Side.Left), c) < handDistance ||
                       Vector3.Distance(p.HandPos(SidePosture.Side.Right), c) < handDistance;

            bool show;
            if (candle != null)
            {
                var game = LanternGame.Instance;
                show = near && !learned[(int)side] && game != null &&
                       game.CurrentState == LanternGame.State.Calibrating && candle.Hold == Candle.HoldState.Resting;
            }
            else
            {
                var lobby = LobbyGame.Instance;
                show = near && !Coin.EverGrabbed && (lobby == null || !lobby.Started);
            }
            alpha = Mathf.MoveTowards(alpha, show ? 1f : 0f, 3f * Time.deltaTime);
            group.alpha = alpha;
            if (alpha <= 0.001f) return;

            Vector3 pos = c + Vector3.up * (height + Mathf.Sin(Time.time * 1.6f) * 0.006f);
            Vector3 look = pos - cam.position;
            if (look.sqrMagnitude < 1e-4f) look = cam.forward;
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look, Vector3.up));

            // 一按一放：前 45% 按著
            float ph = Mathf.Repeat(Time.time / period, 1f);
            float press = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(ph < 0.45f ? ph / 0.12f : 1f - (ph - 0.45f) / 0.12f));
            float mirror = side == SidePosture.Side.Left ? 1f : -1f;

            bool pinchMode = HandTracking.Any;
            if (pinchRoot.gameObject.activeSelf != pinchMode) pinchRoot.gameObject.SetActive(pinchMode);
            if (controllerRoot.gameObject.activeSelf == pinchMode) controllerRoot.gameObject.SetActive(!pinchMode);
            if (pinchMode)
            {
                // 食指從右上、拇指從右下，指尖在中間碰在一起再張開
                float open = 1f - press;
                Vector2 tip = new Vector2(-20f * mirror, 0f);
                float ia = (28f + 22f * open) * mirror, ta = (-34f - 22f * open) * mirror;
                float gap = 4f + 26f * open;
                pinchIndex.localRotation = Quaternion.Euler(0f, 0f, mirror > 0f ? ia : 180f + ia);
                pinchIndex.anchoredPosition = tip + (Vector2)(Quaternion.Euler(0f, 0f, ia) * new Vector2(55f * mirror, 0f)) + new Vector2(0f, gap * 0.5f);
                pinchThumb.localRotation = Quaternion.Euler(0f, 0f, mirror > 0f ? ta : 180f + ta);
                pinchThumb.anchoredPosition = tip + (Vector2)(Quaternion.Euler(0f, 0f, ta) * new Vector2(42f * mirror, 0f)) - new Vector2(0f, gap * 0.5f);
                pinchRing.anchoredPosition = tip;
                float pp = Mathf.Repeat(ph, 0.45f) / 0.45f;
                pinchRing.localScale = Vector3.one * (0.5f + 0.7f * pp);
                var pc = glowColor; pc.a = press * (1f - pp) * 0.9f;
                pinchRingImg.color = pc;
                return;
            }
            finger.anchoredPosition = new Vector2((66f - 12f * press) * mirror, -12f);
            button.anchoredPosition = new Vector2((26f - 5f * press) * mirror, -12f);
            buttonImg.color = Color.Lerp(Color.white, glowColor, press);
            float pulse = Mathf.Repeat(ph, 0.45f) / 0.45f;
            ring.localScale = Vector3.one * (0.6f + 0.7f * pulse);
            var rc = glowColor; rc.a = press * (1f - pulse) * 0.9f;
            ringImg.color = rc;
        }

        // ---------- 程式畫的圖 ----------

        static Sprite BodySprite()
        {
            if (bodySprite != null) return bodySprite;
            // 手把側面：上面一圈追蹤環，下面握柄
            return bodySprite = Draw(128, 128, (x, y) =>
            {
                float grip = RoundBox(x - 56f, y - 54f, 20f, 40f, 18f);
                float ringD = Mathf.Max(Circle(x - 60f, y - 100f, 24f), -Circle(x - 60f, y - 100f, 14f));
                return Mathf.Min(grip, ringD);
            }, Color.white, new Color(0.15f, 0.17f, 0.25f, 1f), 4f);
        }

        static Sprite ButtonSprite()
        {
            if (buttonSprite != null) return buttonSprite;
            return buttonSprite = Draw(32, 64, (x, y) => RoundBox(x - 16f, y - 32f, 12f, 28f, 10f),
                Color.white, new Color(0.15f, 0.17f, 0.25f, 1f), 4f);
        }

        static Sprite FingerSprite()
        {
            if (fingerSprite != null) return fingerSprite;
            // 往左伸的手指（指尖在左）
            return fingerSprite = Draw(128, 64, (x, y) => RoundBox(x - 64f, y - 32f, 60f, 26f, 26f),
                new Color(1f, 0.86f, 0.74f, 1f), new Color(0.45f, 0.3f, 0.25f, 1f), 5f);
        }

        static Sprite RingSprite()
        {
            if (ringSprite != null) return ringSprite;
            const int N = 64;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "GripRing" };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(N / 2f, N / 2f));
                    float a = Mathf.Clamp01(1f - Mathf.Abs(r - 26f) / 5f);
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            return ringSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        }

        static float Circle(float x, float y, float r) => Mathf.Sqrt(x * x + y * y) - r;

        static float RoundBox(float x, float y, float hx, float hy, float r)
        {
            float qx = Mathf.Abs(x) - hx + r, qy = Mathf.Abs(y) - hy + r;
            float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
            return outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }

        static Sprite Draw(int w, int h, System.Func<float, float, float> sdf, Color fill, Color rim, float rimW)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float d = sdf(x + 0.5f, y + 0.5f);
                    Color c;
                    if (d < -rimW) c = fill;
                    else if (d < -rimW + 1f) c = Color.Lerp(fill, rim, d + rimW);
                    else if (d < 0f) c = rim;
                    else c = new Color(rim.r, rim.g, rim.b, Mathf.Clamp01(1f - d));
                    px[y * w + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
