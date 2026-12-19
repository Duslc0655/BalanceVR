using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace ForestLantern
{
    /// <summary>
    /// 柔和跟隨視線的資訊面板（不是黏在臉上，比較不暈）。走路時只在需要時出現一句提示，讓玩家專心看燭火和風景。
    /// 抵達終點後顯示精靈卡片：花朵、練到的部位、姿勢評語、和上次比較。
    /// </summary>
    public class ForestHud : MonoBehaviour
    {
        public LanternGame game;
        public TextMesh text;
        public Renderer panel;
        [Tooltip("面板外圈的朱紅色框")]
        public Renderer frame;
        [Tooltip("三朵花，依序點亮")]
        public Renderer[] flowers;
        public float distance = 1.3f;
        public float heightOffset = -0.05f;
        public float followSpeed = 2.5f;
        [Header("結算頁")]
        public float resultDistance = 1.5f;
        public float resultHeight = 0.12f;
        [Tooltip("結算頁文字放大倍率")]
        public float resultTextScale = 1.5f;
        [Header("失敗標題圖")]
        [Tooltip("失敗畫面上方的標題圖（「阿…你失衡了」），留空時從 Resources/FailTitle 讀取")]
        public Texture2D failTitle;
        [Tooltip("標題圖的寬度（公尺）")]
        public float failTitleWidth = 0.75f;

        SpriteRenderer failTitleRenderer;
        float failTitleHeight;

        Vector3 textBaseScale;
        bool finishedLayout;

        readonly StringBuilder sb = new StringBuilder();
        MaterialPropertyBlock mpb;
        Transform cam;
        static readonly Color flowerOn = new Color(1f, 0.62f, 0.75f);
        static readonly Color flowerOff = new Color(0.35f, 0.33f, 0.36f);

        void Start()
        {
            mpb = new MaterialPropertyBlock();
            if (text != null)
            {
                var font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft JhengHei", "Microsoft YaHei", "Noto Sans CJK TC", "Noto Sans CJK SC", "Noto Sans CJK JP", "PingFang TC", "Arial" }, 48);
                if (font != null)
                {
                    text.font = font;
                    text.GetComponent<MeshRenderer>().sharedMaterial = TextDepth.For(font);
                }
            }
            if (text != null) textBaseScale = text.transform.localScale;
            BuildButtons();
            BuildFailTitle();
            Follow(true);
        }

        void LateUpdate()
        {
            if (game == null || text == null) return;
            bool fin = game.CurrentState == LanternGame.State.Finished || game.CurrentState == LanternGame.State.Failed;
            if (fin != finishedLayout)
            {
                finishedLayout = fin;
                text.transform.localScale = textBaseScale * (fin ? resultTextScale : 1f);
            }
            Follow(false);

            sb.Clear();
            bool showPanel = true;
            bool showFlowers = false;
            switch (game.CurrentState)
            {
                case LanternGame.State.Calibrating:
                    // 開場說明在起點的立札上，這裡不顯示
                    showPanel = false;
                    break;

                case LanternGame.State.Walking:
                    // 遊玩時保持畫面乾淨：只看燭火、石像和精靈，不顯示文字
                    showPanel = false;
                    break;

                case LanternGame.State.Finished:
                    // 成功：三朵花各對應一個條件，加上這關一起走的精靈
                    showFlowers = true;
                    sb.AppendLine("<b>成功！　第 " + game.levelNumber + " 關　" + game.levelTitle + "</b>");
                    sb.AppendLine("<size=38>" + Check(game.StatuesLit >= game.StatueTotal) + " 點亮三座石像（" + game.StatuesLit + " / " + game.StatueTotal + "）</size>");
                    sb.AppendLine("<size=38>" + Check(game.TotalEpisodes <= game.compensationLimit) + " 代償不超過 " + game.compensationLimit + " 次（這次 " + game.TotalEpisodes + " 次）</size>");
                    sb.AppendLine("<size=38>" + Check(game.SteadyFlame) + " 燭火一路保持旺盛</size>");
                    sb.AppendLine("<size=38><color=#b0452f>同行精靈</color>　" + (string.IsNullOrEmpty(game.LitSpiritNames) ? "這次沒有精靈同行" : game.LitSpiritNames) + "</size>");
                    break;

                case LanternGame.State.Failed:
                    if (failTitleRenderer == null) sb.AppendLine("<b>燭火熄滅了</b>");
                    sb.AppendLine("<size=36>" + game.FailReason + "</size>");
                    if (!string.IsNullOrEmpty(game.LitSpiritNames))
                        sb.AppendLine("<size=34><color=#b0452f>剛剛陪你的精靈</color>　" + game.LitSpiritNames + "</size>");
                    break;
            }
            text.text = sb.ToString();
            if (panel != null) panel.enabled = showPanel && sb.Length > 0;
            if (frame != null) frame.enabled = showPanel && sb.Length > 0;
            FitPanel();
            UpdateButtons();
            if (failTitleRenderer != null)
            {
                bool showTitle = game.CurrentState == LanternGame.State.Failed;
                if (failTitleRenderer.gameObject.activeSelf != showTitle) failTitleRenderer.gameObject.SetActive(showTitle);
                if (showTitle)
                    failTitleRenderer.transform.localPosition = new Vector3(0f, panelTop + failTitleHeight * 0.5f, -0.005f);
            }

            if (flowers != null)
                for (int i = 0; i < flowers.Length; i++)
                {
                    if (flowers[i] == null) continue;
                    flowers[i].gameObject.SetActive(showFlowers);
                    if (!showFlowers) continue;
                    if (mpb == null) mpb = new MaterialPropertyBlock();
                    flowers[i].GetPropertyBlock(mpb);
                    Color c = i < game.Flowers ? flowerOn : flowerOff;
                    mpb.SetColor("_BaseColor", c); mpb.SetColor("_Color", c);
                    flowers[i].SetPropertyBlock(mpb);
                    flowers[i].transform.localRotation = Quaternion.Euler(0f, 0f, i < game.Flowers ? Time.time * 20f : 0f);
                }
        }

        float panelTop, panelBottom;

        /// <summary>面板大小跟著文字，花朵排在面板上緣。</summary>
        void FitPanel()
        {
            var tr = text.GetComponent<MeshRenderer>();
            if (tr == null) return;
            Bounds b = tr.localBounds;
            Transform tt = text.transform;
            Vector3 center = tt.localPosition + Vector3.Scale(b.center, tt.localScale);
            Vector3 size = Vector3.Scale(b.size, tt.localScale);
            if (panel != null)
            {
                panel.transform.localPosition = new Vector3(center.x, center.y, 0.01f);
                panel.transform.localScale = new Vector3(size.x + 0.1f, size.y + 0.08f, 1f);
            }
            if (frame != null)
            {
                frame.transform.localPosition = new Vector3(center.x, center.y, 0.012f);
                frame.transform.localScale = new Vector3(size.x + 0.14f, size.y + 0.12f, 1f);
            }
            panelTop = center.y + size.y * 0.5f + 0.03f;
            panelBottom = center.y - size.y * 0.5f - 0.06f;
            if (flowers != null)
                for (int i = 0; i < flowers.Length; i++)
                    if (flowers[i] != null)
                        flowers[i].transform.localPosition = new Vector3((i - (flowers.Length - 1) * 0.5f) * 0.13f, panelTop + 0.07f, 0f);
        }

        /// <summary>失敗畫面的標題圖，放在面板正上方。</summary>
        void BuildFailTitle()
        {
            if (failTitle == null) failTitle = Resources.Load<Texture2D>("FailTitle");
            if (failTitle == null) return;
            var go = new GameObject("FailTitle");
            go.transform.SetParent(transform, false);
            failTitleRenderer = go.AddComponent<SpriteRenderer>();
            float ppu = failTitle.width / Mathf.Max(0.05f, failTitleWidth);
            failTitleRenderer.sprite = Sprite.Create(failTitle, new Rect(0f, 0f, failTitle.width, failTitle.height), new Vector2(0.5f, 0.5f), ppu);
            failTitleHeight = failTitle.height / ppu;
            go.SetActive(false);
        }

        // ---------------------------------------------------------------- 按鈕（手把射線點選，也可按 A／B）

        Canvas canvas;
        Button retryButton, nextButton;
        Text nextLabel;
        Font uiFont;

        void BuildButtons()
        {
            uiFont = text != null ? text.font : null;
            var go = new GameObject("ResultButtons");
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * 0.001f;
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = Camera.main;
            ((RectTransform)go.transform).sizeDelta = new Vector2(640f, 120f);
            go.AddComponent<GraphicRaycaster>();
            var tdr = System.Type.GetType("UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster, Unity.XR.Interaction.Toolkit");
            if (tdr != null) go.AddComponent(tdr);

            retryButton = MakeButton(go.transform, "Retry", "再走一次", new Vector2(-160f, 0f), new Color(0.45f, 0.42f, 0.4f), out _);
            nextButton = MakeButton(go.transform, "Next", "下個步道", new Vector2(160f, 0f), new Color(0.78f, 0.27f, 0.18f), out nextLabel);
            retryButton.onClick.AddListener(() => { if (game != null) game.Restart(); });
            nextButton.onClick.AddListener(() => { if (game != null) game.NextLevel(); });
            canvas.gameObject.SetActive(false);
        }

        Button MakeButton(Transform parent, string name, string label, Vector2 pos, Color color, out Text labelText)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(280f, 100f);
            rt.anchoredPosition = pos;
            var img = go.AddComponent<Image>();
            img.color = color;
            var btn = go.AddComponent<Button>();
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.15f, 1.15f, 1.15f);
            cb.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            btn.colors = cb;

            var tgo = new GameObject("Label");
            tgo.transform.SetParent(go.transform, false);
            var trt = tgo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = trt.offsetMax = Vector2.zero;
            labelText = tgo.AddComponent<Text>();
            labelText.text = label;
            labelText.alignment = TextAnchor.MiddleCenter;
            labelText.fontSize = 46;
            labelText.color = new Color(1f, 0.97f, 0.9f);
            labelText.font = uiFont != null ? uiFont : Font.CreateDynamicFontFromOSFont("Arial", 46);
            labelText.raycastTarget = false;
            return btn;
        }

        void UpdateButtons()
        {
            if (canvas == null) return;
            var st = game.CurrentState;
            bool show = st == LanternGame.State.Finished || st == LanternGame.State.Failed;
            if (canvas.gameObject.activeSelf != show) canvas.gameObject.SetActive(show);
            if (!show) return;
            if (canvas.worldCamera == null) canvas.worldCamera = Camera.main;
            bool success = st == LanternGame.State.Finished;
            nextButton.gameObject.SetActive(success);
            if (nextLabel != null) nextLabel.text = game.HasNextLevel ? "下個步道" : "回到第一條";
            var rt = (RectTransform)retryButton.transform;
            rt.anchoredPosition = success ? new Vector2(-160f, 0f) : Vector2.zero;
            // 放在面板正下方
            canvas.transform.localPosition = new Vector3(0f, panelBottom - 0.08f, -0.005f);
        }

        static string FormatTime(float t) => Mathf.FloorToInt(t / 60f) + ":" + Mathf.FloorToInt(t % 60f).ToString("00");

        static string Check(bool ok) => ok ? "<color=#d0506e>●</color>" : "<color=#b4aaa2>○</color>";

        static string Wrap(string s, int width)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= width) return s;
            var w = new StringBuilder();
            int n = 0;
            foreach (char ch in s)
            {
                w.Append(ch);
                n++;
                if (n >= width && (ch == '。' || ch == '，' || ch == '；')) { w.Append('\n'); n = 0; }
            }
            return w.ToString().TrimEnd('\n');
        }

        void Follow(bool snap)
        {
            if (cam == null && Camera.main != null) cam = Camera.main.transform;
            if (cam == null) return;
            Vector3 fwd = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.01f) fwd = transform.forward;
            fwd.Normalize();
            bool fin = game != null && (game.CurrentState == LanternGame.State.Finished || game.CurrentState == LanternGame.State.Failed);
            Vector3 target = cam.position + fwd * (fin ? resultDistance : distance) + Vector3.up * (fin ? resultHeight : heightOffset);
            Quaternion rot = Quaternion.LookRotation(fwd, Vector3.up);
            float k = snap ? 1f : 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, target, k), Quaternion.Slerp(transform.rotation, rot, k));
        }
    }
}
