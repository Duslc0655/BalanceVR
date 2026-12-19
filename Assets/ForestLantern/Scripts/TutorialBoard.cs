using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 入口右邊的兩顆石頭。大石頭（磐座）寫關卡名稱和目標，旁邊的小石頭寫操作方式和開始倒數。
    /// 文字在執行時依石面大小自動放大，留一圈邊、盡量佔滿石面。平常遊玩畫面上不會有任何文字。
    /// </summary>
    public class TutorialBoard : MonoBehaviour
    {
        public LanternGame game;

        [Header("大石頭")]
        public TextMesh title;
        public TextMesh body;
        [Tooltip("包住標題和內文的節點，整塊縮放置中")]
        public Transform mainBlock;
        [Tooltip("大石頭可以寫字的範圍（寬、高，公尺），已扣掉留邊")]
        public Vector2 mainArea = new Vector2(2f, 1.2f);

        [Header("小石頭")]
        public TextMesh controls;
        public TextMesh status;
        public Transform controlsBlock;
        public Vector2 controlsArea = new Vector2(0.9f, 0.62f);

        [Tooltip("操作說明最後一行（風的提醒，沒有就空白）")]
        public string hint = "";

        bool? lastHeadset;
        int fitFrames;   // 字型換好後前幾個 frame 文字網格才會更新，所以多量幾次

        void Start()
        {
            var font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft JhengHei", "Microsoft YaHei", "Noto Sans CJK TC", "Noto Sans CJK SC", "Noto Sans CJK JP", "PingFang TC", "Arial" }, 64);
            foreach (var t in new[] { title, body, controls, status })
            {
                if (t == null || font == null) continue;
                t.font = font;
                t.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            }
        }

        string controlsBase = "";

        void Update()
        {
            if (game == null) return;

            bool headset = SidePosture.HeadsetActive;
            string st;
            if (game.CurrentState == LanternGame.State.Calibrating)
                st = !string.IsNullOrEmpty(game.CalibrationHint) ? game.CalibrationHint
                    : "站直不動 " + Mathf.CeilToInt((1f - game.CalibrationProgress) * game.autoCalibrateHold) + " 秒開始";
            else st = "往左轉，沿著道路走";

            if (controls != null && lastHeadset != headset)
            {
                lastHeadset = headset;
                controlsBase = headset
                    ? "左搖桿　走路\n右搖桿　轉向\nA　開始　B　重來"
                    : "WASD　走路\nEnter　開始\nBackspace　重來\nF1～F5　模擬代償";
                if (!string.IsNullOrEmpty(hint)) controlsBase += "\n" + hint;
                fitFrames = 0;
            }
            if (fitFrames < 12)
            {
                fitFrames++;
                if (controls != null)
                {
                    controls.text = controlsBase + "\n<color=#9e2e1f>站直不動 3 秒開始</color>";   // 用最長的字排版
                    Fit(controlsBlock, controlsArea);
                }
                Fit(mainBlock, mainArea);
                return;
            }
            if (controls != null) controls.text = controlsBase + "\n<color=#9e2e1f>" + st + "</color>";
        }

        /// <summary>重來時呼叫（石頭一直都在，不用做事）。</summary>
        public void ResetBoard() { }

        /// <summary>把一整塊文字等比放大到剛好塞進 area，並置中。</summary>
        static void Fit(Transform block, Vector2 area)
        {
            if (block == null) return;
            block.localScale = Vector3.one;
            block.localPosition = Vector3.zero;
            var rs = block.GetComponentsInChildren<MeshRenderer>();
            bool any = false;
            Bounds b = default;
            var parent = block.parent;
            foreach (var r in rs)
            {
                var tm = r.GetComponent<TextMesh>();
                if (tm == null || string.IsNullOrEmpty(tm.text)) continue;
                // 文字自己的範圍，八個角換算到石面座標
                var lb = r.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 pnt = parent.InverseTransformPoint(r.transform.TransformPoint(corner));
                    pnt.z = 0f;
                    if (!any) { b = new Bounds(pnt, Vector3.zero); any = true; } else b.Encapsulate(pnt);
                }
            }
            if (!any || b.size.x < 1e-4f || b.size.y < 1e-4f) return;
            float s = Mathf.Min(area.x / b.size.x, area.y / b.size.y) * 0.92f;
            block.localScale = Vector3.one * s;
            // 縮放後把內容中心移回原點（石面中心）
            Vector3 c = b.center * s;
            block.localPosition = new Vector3(-c.x, -c.y, 0f);
        }
    }
}
