using System.Text;
using UnityEngine;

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
                    text.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                }
            }
            if (text != null) textBaseScale = text.transform.localScale;
            Follow(true);
        }

        void LateUpdate()
        {
            if (game == null || text == null) return;
            bool fin = game.CurrentState == LanternGame.State.Finished;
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
                    // 簡單評分：三朵花各對應一個條件，加上這關一起走的精靈
                    showFlowers = true;
                    sb.AppendLine("<b>第 " + game.levelNumber + " 關　" + game.levelTitle + "</b>");
                    sb.AppendLine("<size=38>" + Check(game.StatuesLit >= game.StatueTotal) + " 點亮三座石像（" + game.StatuesLit + " / " + game.StatueTotal + "）</size>");
                    sb.AppendLine("<size=38>" + Check(game.TotalExtinguishes == 0) + " 燭火一路沒熄</size>");
                    sb.AppendLine("<size=38>" + Check(game.TotalEpisodes <= game.compensationLimit) + " 代償不超過 " + game.compensationLimit + " 次（這次 " + game.TotalEpisodes + " 次）</size>");
                    sb.AppendLine("<size=38><color=#b0452f>同行精靈</color>　" + (string.IsNullOrEmpty(game.LitSpiritNames) ? "這次沒有精靈同行" : game.LitSpiritNames) + "</size>");
                    sb.AppendLine("<size=28><color=#8a7c70>" + (game.HasNextLevel ? "A / Enter 下一關　　" : "") + "B / Backspace 再走一次</color></size>");
                    break;
            }
            text.text = sb.ToString();
            if (panel != null) panel.enabled = showPanel && sb.Length > 0;
            if (frame != null) frame.enabled = showPanel && sb.Length > 0;
            FitPanel();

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

        float panelTop;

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
            if (flowers != null)
                for (int i = 0; i < flowers.Length; i++)
                    if (flowers[i] != null)
                        flowers[i].transform.localPosition = new Vector3((i - (flowers.Length - 1) * 0.5f) * 0.13f, panelTop + 0.07f, 0f);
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
            bool fin = game != null && game.CurrentState == LanternGame.State.Finished;
            Vector3 target = cam.position + fwd * (fin ? resultDistance : distance) + Vector3.up * (fin ? resultHeight : heightOffset);
            Quaternion rot = Quaternion.LookRotation(fwd, Vector3.up);
            float k = snap ? 1f : 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, target, k), Quaternion.Slerp(transform.rotation, rot, k));
        }
    }
}
