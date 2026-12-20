using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ForestLantern
{
    /// <summary>
    /// 柔和跟隨視線的結算卡片（不是黏在臉上，比較不暈）。走路時不顯示，讓玩家專心看燭火和風景。
    /// 抵達終點：米白和紙卡片、朱紅細框，大標題「成功！」，三個條件各配一朵花（達成就亮）、同行精靈。
    /// 失敗：上方「阿…你失衡了」標題圖，下面寫原因。卡片下方是圓角按鈕（手把射線點，或按 A／B）。
    /// 字型用遊戲內建的粉圓（TextMeshPro，任何距離都清楚）。
    /// </summary>
    public class ForestHud : MonoBehaviour
    {
        public LanternGame game;
        public TMP_Text text;
        [Tooltip("（舊版面板，已改用卡片，可留空）")]
        public Renderer panel;
        [Tooltip("（舊版外框，已改用卡片，可留空）")]
        public Renderer frame;
        [Tooltip("三朵花，各對應一個條件")]
        public Renderer[] flowers;
        public float distance = 1.3f;
        public float heightOffset = -0.05f;
        public float followSpeed = 2.5f;
        [Header("結算頁")]
        public float resultDistance = 1.5f;
        public float resultHeight = 0.12f;
        [Tooltip("結算頁文字放大倍率")]
        public float resultTextScale = 1.5f;
        [Tooltip("卡片在文字四周留白（公尺）")]
        public Vector2 cardPadding = new Vector2(0.08f, 0.06f);
        [Header("失敗標題圖")]
        [Tooltip("失敗畫面上方的標題圖（「阿…你失衡了」），留空時從 Resources/FailTitle 讀取")]
        public Texture2D failTitle;
        [Tooltip("標題圖的寬度（公尺）")]
        public float failTitleWidth = 0.75f;

        static readonly Color ink = new Color(0.23f, 0.16f, 0.11f);
        static readonly Color paperCol = new Color(0.98f, 0.95f, 0.88f, 0.97f);
        static readonly Color vermilion = new Color(0.75f, 0.27f, 0.18f);
        static readonly Color flowerOn = new Color(1f, 0.58f, 0.72f);
        static readonly Color flowerOff = new Color(0.62f, 0.58f, 0.56f);

        SpriteRenderer failTitleRenderer;
        float failTitleHeight;
        Vector3 textBaseScale;
        bool finishedLayout;

        readonly StringBuilder sb = new StringBuilder();
        MaterialPropertyBlock mpb;
        Transform cam;

        // 卡片（世界座標的 UI，1 單位 = 1 公釐）
        Canvas cardCanvas;
        RectTransform cardRect;
        const float CanvasScale = 0.001f;
        static Sprite paperSprite, buttonSprite;

        void Start()
        {
            mpb = new MaterialPropertyBlock();
            if (text != null)
            {
                ForestFonts.Apply(text, ForestFonts.Ui);
                text.color = ink;
                textBaseScale = text.transform.localScale;
            }
            if (panel != null) panel.enabled = false;
            if (frame != null) frame.enabled = false;
            BuildCard();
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
            bool showFlowers = false;
            bool[] met = null;
            switch (game.CurrentState)
            {
                case LanternGame.State.Finished:
                    // 成功：大標題，三個條件各配一朵花（行首留兩格給花），加上這關一起走的精靈
                    showFlowers = true;
                    met = new[] { game.StatuesLit >= game.StatueTotal, game.TotalEpisodes <= game.compensationLimit, game.SteadyFlame };
                    sb.AppendLine("<size=72><color=#bf4530><b>成功！</b></color></size>");
                    sb.AppendLine("<size=34><color=#8a6a55>第 " + game.levelNumber + " 關　" + game.levelTitle + "</color></size>");
                    sb.AppendLine("<size=38>　　點亮三座石像（" + game.StatuesLit + " / " + game.StatueTotal + "）</size>");
                    sb.AppendLine("<size=38>　　代償不超過 " + game.compensationLimit + " 次（這次 " + game.TotalEpisodes + " 次）</size>");
                    sb.AppendLine("<size=38>　　燭火一路保持旺盛</size>");
                    sb.Append("<size=34><color=#bf4530>同行精靈</color>　" + (string.IsNullOrEmpty(game.LitSpiritNames) ? "這次沒有精靈同行" : game.LitSpiritNames) + "</size>");
                    break;

                case LanternGame.State.Failed:
                    if (failTitleRenderer == null) sb.AppendLine("<size=60><color=#bf4530><b>燭火熄滅了</b></color></size>");
                    sb.Append("<size=38>" + game.FailReason + "</size>");
                    if (!string.IsNullOrEmpty(game.LitSpiritNames))
                        sb.Append("\n<size=32><color=#bf4530>剛剛陪你的精靈</color>　" + game.LitSpiritNames + "</size>");
                    break;
            }
            string s = sb.ToString();
            if (text.text != s) text.text = s;
            bool show = s.Length > 0;
            if (text.gameObject.activeSelf != show) text.gameObject.SetActive(show);
            if (cardCanvas != null && cardCanvas.gameObject.activeSelf != show) cardCanvas.gameObject.SetActive(show);
            if (show) FitCard(showFlowers);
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
                    bool on = showFlowers && i < 3;
                    if (flowers[i].gameObject.activeSelf != on) flowers[i].gameObject.SetActive(on);
                    if (!on) continue;
                    bool ok = met != null && met[i];
                    flowers[i].GetPropertyBlock(mpb);
                    Color c = ok ? flowerOn : flowerOff;
                    mpb.SetColor("_BaseColor", c); mpb.SetColor("_Color", c);
                    flowers[i].SetPropertyBlock(mpb);
                    flowers[i].transform.localRotation = Quaternion.Euler(0f, 0f, ok ? Time.time * 20f : 0f);
                    flowers[i].transform.localScale = Vector3.one * (ok ? 0.075f : 0.055f);
                }
        }

        float panelTop, panelBottom;

        /// <summary>卡片大小跟著文字；花排在三個條件那幾行的行首。</summary>
        void FitCard(bool placeFlowers)
        {
            text.ForceMeshUpdate();
            Bounds b = text.textBounds;
            Transform tt = text.transform;
            Vector3 center = tt.localPosition + Vector3.Scale(b.center, tt.localScale);
            Vector3 size = Vector3.Scale(b.size, tt.localScale);
            Vector2 card = new Vector2(size.x + cardPadding.x * 2f, size.y + cardPadding.y * 2f);
            if (cardRect != null)
            {
                cardRect.localPosition = new Vector3(center.x, center.y, 0.008f);
                cardRect.sizeDelta = card / CanvasScale;
            }
            panelTop = center.y + card.y * 0.5f + 0.02f;
            panelBottom = center.y - card.y * 0.5f;

            if (!placeFlowers || flowers == null) return;
            var info = text.textInfo;
            for (int i = 0; i < flowers.Length && i < 3; i++)
            {
                if (flowers[i] == null) continue;
                int li = 2 + i;
                if (li >= info.lineCount) break;
                var line = info.lineInfo[li];
                // 行首兩個全形空白的中間
                var first = info.characterInfo[line.firstCharacterIndex];
                float em = Mathf.Max(0.01f, first.xAdvance - first.origin);   // 一個全形空白的寬度
                Vector3 p = new Vector3(first.origin + em, (line.ascender + line.descender) * 0.5f, 0f);
                flowers[i].transform.localPosition = tt.localPosition + Vector3.Scale(p, tt.localScale) + new Vector3(0f, 0f, -0.01f);
            }
        }

        /// <summary>失敗畫面的標題圖，放在卡片正上方。</summary>
        void BuildFailTitle()
        {
            if (failTitle == null) failTitle = Resources.Load<Texture2D>("FailTitle");
            if (failTitle == null) return;
            var go = new GameObject("FailTitle");
            go.transform.SetParent(transform, false);
            failTitleRenderer = go.AddComponent<SpriteRenderer>();
            failTitleRenderer.sortingOrder = 2;
            float ppu = failTitle.width / Mathf.Max(0.05f, failTitleWidth);
            failTitleRenderer.sprite = Sprite.Create(failTitle, new Rect(0f, 0f, failTitle.width, failTitle.height), new Vector2(0.5f, 0.5f), ppu);
            failTitleHeight = failTitle.height / ppu;
            go.SetActive(false);
        }

        void BuildCard()
        {
            var go = new GameObject("Card");
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * CanvasScale;
            cardCanvas = go.AddComponent<Canvas>();
            cardCanvas.renderMode = RenderMode.WorldSpace;
            cardCanvas.sortingOrder = -1;   // 在文字和花後面
            cardRect = (RectTransform)go.transform;
            var img = go.AddComponent<Image>();
            img.sprite = PaperSprite();
            img.type = Image.Type.Sliced;
            img.color = paperCol;
            img.raycastTarget = false;
            go.SetActive(false);
        }

        // ---------------------------------------------------------------- 按鈕（手把射線點選，也可按 A／B）

        Canvas canvas;
        Button retryButton, nextButton;
        TMP_Text nextLabel;

        void BuildButtons()
        {
            var go = new GameObject("ResultButtons");
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * CanvasScale;
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = Camera.main;
            canvas.sortingOrder = 3;
            ((RectTransform)go.transform).sizeDelta = new Vector2(640f, 120f);
            go.AddComponent<GraphicRaycaster>();
            var tdr = System.Type.GetType("UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster, Unity.XR.Interaction.Toolkit");
            if (tdr != null) go.AddComponent(tdr);

            retryButton = MakeButton(go.transform, "Retry", "再走一次", new Vector2(-150f, 0f), new Color(0.47f, 0.43f, 0.4f), out _);
            nextButton = MakeButton(go.transform, "Next", "下個步道", new Vector2(150f, 0f), vermilion, out nextLabel);
            retryButton.onClick.AddListener(() => { Haptics.PulseBoth(0.3f, 0.08f); if (game != null) game.Restart(); });
            nextButton.onClick.AddListener(() => { Haptics.PulseBoth(0.3f, 0.08f); if (game != null) game.NextLevel(); });
            canvas.gameObject.SetActive(false);
        }

        Button MakeButton(Transform parent, string name, string label, Vector2 pos, Color color, out TMP_Text labelText)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(260f, 92f);
            rt.anchoredPosition = pos;
            var img = go.AddComponent<Image>();
            img.sprite = ButtonSprite();
            img.type = Image.Type.Sliced;
            img.color = color;
            var btn = go.AddComponent<Button>();
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.18f, 1.12f, 1.05f);
            cb.selectedColor = Color.white;
            cb.pressedColor = new Color(0.78f, 0.74f, 0.72f);
            cb.fadeDuration = 0.08f;
            btn.colors = cb;
            // 手把射線指到按鈕上時輕輕震一下
            var trig = go.AddComponent<UnityEngine.EventSystems.EventTrigger>();
            var enter = new UnityEngine.EventSystems.EventTrigger.Entry { eventID = UnityEngine.EventSystems.EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ => Haptics.PulseBoth(0.12f, 0.03f));
            trig.triggers.Add(enter);

            var tgo = new GameObject("Label");
            tgo.transform.SetParent(go.transform, false);
            var trt = tgo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = trt.offsetMax = Vector2.zero;
            var t = tgo.AddComponent<TextMeshProUGUI>();
            ForestFonts.Apply(t, ForestFonts.Ui);
            t.text = label;
            t.alignment = TextAlignmentOptions.Center;
            t.fontSize = 40;
            t.color = new Color(1f, 0.97f, 0.9f);
            t.raycastTarget = false;
            labelText = t;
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
            rt.anchoredPosition = success ? new Vector2(-150f, 0f) : Vector2.zero;
            // 放在卡片正下方
            canvas.transform.localPosition = new Vector3(0f, panelBottom - 0.07f, -0.005f);
            HandPoint();
        }

        // ---------------------------------------------------------------- 手部追蹤：用手指按鈕
        // 從肩膀往捏合點拉一條看不見的線，指到哪個按鈕就有游標；手指快捏起來＝選擇（按鈕變亮），捏起來＝按下去。

        Image[] cursors;
        Button[] hovered = new Button[2];
        SidePosture handPosture;

        void HandPoint()
        {
            if (cursors == null)
            {
                cursors = new Image[2];
                for (int i = 0; i < 2; i++)
                {
                    var go = new GameObject("HandCursor" + i, typeof(RectTransform));
                    go.transform.SetParent(canvas.transform, false);
                    var img = go.AddComponent<Image>();
                    img.sprite = ButtonSprite();
                    img.type = Image.Type.Sliced;
                    img.color = new Color(1f, 0.97f, 0.88f, 0.9f);
                    img.raycastTarget = false;
                    img.rectTransform.sizeDelta = new Vector2(26f, 26f);
                    go.SetActive(false);
                    cursors[i] = img;
                }
            }
            if (handPosture == null) handPosture = FindAnyObjectByType<SidePosture>();
            var cam = Camera.main;
            Transform space = handPosture != null ? handPosture.Space : null;
            for (int i = 0; i < 2; i++)
            {
                Button now = null;
                bool showCursor = false;
                if (cam != null && space != null && HandTracking.TryGetPinchPoint(i, out Vector3 local))
                {
                    Vector3 tip = space.TransformPoint(local);
                    Transform h = cam.transform;
                    Vector3 flatRight = Vector3.ProjectOnPlane(h.right, Vector3.up).normalized;
                    Vector3 shoulder = h.position + Vector3.down * 0.18f + flatRight * (i == 0 ? -0.17f : 0.17f);
                    var ray = new Ray(shoulder, (tip - shoulder).normalized);
                    var plane = new Plane(canvas.transform.forward, canvas.transform.position);
                    if (plane.Raycast(ray, out float dist) && dist > 0f)
                    {
                        Vector3 hit = ray.GetPoint(dist);
                        var crt = (RectTransform)canvas.transform;
                        Vector2 p = crt.InverseTransformPoint(hit);
                        if (crt.rect.Contains(p))
                        {
                            showCursor = true;
                            cursors[i].rectTransform.anchoredPosition = p;
                            foreach (var b in new[] { retryButton, nextButton })
                            {
                                if (b == null || !b.gameObject.activeInHierarchy) continue;
                                var brt = (RectTransform)b.transform;
                                if (brt.rect.Contains((Vector2)brt.InverseTransformPoint(hit))) now = b;
                            }
                        }
                    }
                }
                if (cursors[i].gameObject.activeSelf != showCursor) cursors[i].gameObject.SetActive(showCursor);
                if (showCursor) cursors[i].transform.SetAsLastSibling();

                var pinch = HandTracking.State(i);
                Button sel = pinch != HandTracking.Pinch.Open ? now : null;   // 快捏起來才算「選擇」
                if (sel != hovered[i])
                {
                    if (hovered[i] != null && hovered[i] != hovered[1 - i]) hovered[i].targetGraphic.CrossFadeColor(Color.white, 0.08f, true, true);
                    if (sel != null) sel.targetGraphic.CrossFadeColor(sel.colors.highlightedColor, 0.08f, true, true);
                    hovered[i] = sel;
                }
                if (sel != null && HandTracking.ClosedThisFrame(i))
                {
                    sel.targetGraphic.CrossFadeColor(sel.colors.pressedColor, 0.05f, true, true);
                    hovered[i] = null;
                    sel.onClick.Invoke();
                }
                if (cursors[i].gameObject.activeSelf)
                    cursors[i].rectTransform.sizeDelta = Vector2.one * (pinch == HandTracking.Pinch.Closed ? 18f : pinch == HandTracking.Pinch.Near ? 22f : 28f);
            }
        }

        // ---------------------------------------------------------------- 程式畫的圓角圖（九宮格，可任意拉長）

        /// <summary>米白和紙：圓角、淡淡的紙纖維、內圈一條朱紅細線。</summary>
        static Sprite PaperSprite()
        {
            if (paperSprite != null) return paperSprite;
            const int N = 128, R = 28;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "HudPaper" };
            var px = new Color32[N * N];
            var rnd = new System.Random(7);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float d = RoundRect(x + 0.5f, y + 0.5f, N, N, R);           // 負 = 在裡面
                    float a = Mathf.Clamp01(0.5f - d);
                    float fiber = 0.97f + (float)rnd.NextDouble() * 0.03f;
                    Color c = new Color(fiber, fiber, fiber, a);
                    // 內圈朱紅細線（離邊 10px）
                    float line = Mathf.Clamp01(1.5f - Mathf.Abs(d + 10f));
                    c = Color.Lerp(c, new Color(0.78f, 0.3f, 0.2f, a), line * 0.9f);
                    px[y * N + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply();
            paperSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(40, 40, 40, 40));
            return paperSprite;
        }

        /// <summary>按鈕：圓角膠囊（白色，用 Image 顏色上色），底部一點陰影。</summary>
        static Sprite ButtonSprite()
        {
            if (buttonSprite != null) return buttonSprite;
            const int N = 96, R = 40;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "HudButton" };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float d = RoundRect(x + 0.5f, y + 0.5f, N, N, R);
                    float a = Mathf.Clamp01(0.5f - d);
                    float shade = y < 14 ? 0.82f : 1f;   // 下緣稍暗，像有厚度
                    px[y * N + x] = new Color(shade, shade, shade, a);
                }
            tex.SetPixels32(px);
            tex.Apply();
            buttonSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(44, 44, 44, 44));
            return buttonSprite;
        }

        static float RoundRect(float x, float y, int w, int h, float r)
        {
            float qx = Mathf.Abs(x - w * 0.5f) - (w * 0.5f - r - 1f);
            float qy = Mathf.Abs(y - h * 0.5f) - (h * 0.5f - r - 1f);
            return new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }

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
