using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 兩根蠟燭燭火之間的一條淡淡發光絲線，配合箭頭一起看平衡：
    ///   兩手同高、姿勢穩定 → 線是水平的，暖金色、穩定發亮
    ///   一邊低、兩邊不一樣高或聳肩 → 線跟著傾斜，顏色變暗變紅、輕輕閃爍
    /// 只有兩根蠟燭都拿在手上而且都亮著才出現。由 Candle 自動建立，不需要放進場景。
    /// </summary>
    [DefaultExecutionOrder(110)]
    public class CandleThread : MonoBehaviour
    {
        const int Segments = 20;

        public float width = 0.006f;
        [Tooltip("線中間自然垂下多少（公尺）")]
        public float sag = 0.025f;
        public Color calmColor = new Color(1f, 0.82f, 0.45f, 0.85f);
        public Color strainColor = new Color(0.95f, 0.38f, 0.28f, 0.35f);
        public float fadeSpeed = 4f;

        static CandleThread instance;
        LineRenderer line;
        float alpha, strain;

        public static void Ensure()
        {
            if (instance != null) return;
            instance = new GameObject("CandleThread").AddComponent<CandleThread>();
        }

        void OnDestroy() { if (instance == this) instance = null; }

        void Awake()
        {
            line = gameObject.AddComponent<LineRenderer>();
            line.positionCount = Segments + 1;
            line.useWorldSpace = true;
            line.widthMultiplier = width;
            line.numCapVertices = 4;
            line.textureMode = LineTextureMode.Stretch;
            line.alignment = LineAlignment.View;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            var template = Resources.Load<Material>("TextOccluded");
            if (template != null) line.sharedMaterial = new Material(template) { name = "CandleThread", mainTexture = GlowTexture() };
            line.enabled = false;
        }

        void LateUpdate()
        {
            Candle l = Candle.HeldBy(SidePosture.Side.Left), r = Candle.HeldBy(SidePosture.Side.Right);
            var game = LanternGame.Instance;
            bool show = game != null && l != null && r != null && l.Lit && r.Lit &&
                        (game.CurrentState == LanternGame.State.Calibrating || game.CurrentState == LanternGame.State.Walking);

            float target = 0f;
            if (show)
            {
                var p = l.posture != null ? l.posture : r.posture;
                if (p != null)
                {
                    float m = 0f;
                    foreach (SidePosture.Side s in new[] { SidePosture.Side.Left, SidePosture.Side.Right })
                        m = Mathf.Max(m, Mathf.Max(p.ArmRatio(s), p.ShrugRatio(s)));
                    target = Mathf.Clamp01((m - p.deadZone) / (1f - p.deadZone));
                }
            }
            strain = Mathf.MoveTowards(strain, target, 3f * Time.deltaTime);
            alpha = Mathf.MoveTowards(alpha, show ? 1f : 0f, fadeSpeed * Time.deltaTime);
            line.enabled = alpha > 0.001f && l != null && r != null;
            if (!line.enabled) return;

            Vector3 a = Flame(l), b = Flame(r);
            float t = Time.time;
            float wobble = Mathf.Sin(t * 1.3f) * 0.004f;
            for (int i = 0; i <= Segments; i++)
            {
                float u = i / (float)Segments;
                float droop = 4f * u * (1f - u) * (sag + wobble);
                // 不穩時線輕輕抖動
                float jitter = strain * 0.006f * Mathf.Sin(t * 23f + u * 17f) * Mathf.Sin(u * Mathf.PI);
                line.SetPosition(i, Vector3.Lerp(a, b, u) + Vector3.down * (droop + jitter));
            }

            Color c = Color.Lerp(calmColor, strainColor, strain);
            float flicker = 1f - strain * 0.45f * (0.5f + 0.5f * Mathf.Sin(t * 14f) * Mathf.Sin(t * 5.3f));
            float breathe = 0.9f + 0.1f * Mathf.Sin(t * 2f);
            c.a *= alpha * flicker * breathe;
            line.startColor = line.endColor = c;
            line.widthMultiplier = width * (1f - 0.3f * strain);
        }

        static Vector3 Flame(Candle c) =>
            (c.flamePivot != null ? c.flamePivot.position : c.transform.position) + Vector3.down * 0.01f;

        /// <summary>橫向柔光：中間亮、兩邊淡出。</summary>
        static Texture2D GlowTexture()
        {
            const int H = 32;
            var tex = new Texture2D(4, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "ThreadGlow" };
            var px = new Color32[4 * H];
            for (int y = 0; y < H; y++)
            {
                float v = (y + 0.5f) / H * 2f - 1f;
                byte a = (byte)(Mathf.Clamp01(Mathf.Exp(-v * v * 5f) * 1.1f) * 255f);
                for (int x = 0; x < 4; x++) px[y * 4 + x] = new Color32(255, 255, 255, a);
            }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }
    }
}
