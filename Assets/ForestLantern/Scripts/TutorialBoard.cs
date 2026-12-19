using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 入口右邊的大石頭（磐座）上寫著操作說明。開場時玩家面對它，
    /// 想再看操作隨時走回來看就好，所以平常畫面上不會有任何文字。
    /// 也支援收起模式（hideAfterDistance &gt; 0：開始走一段後淡出沉進地面）。
    /// </summary>
    public class TutorialBoard : MonoBehaviour
    {
        public LanternGame game;
        public TextMesh title;
        public TextMesh body;
        public TextMesh status;
        [Tooltip("開始後離起點多遠就收起來（公尺）")]
        public float hideAfterDistance = 0f;
        public float hideDuration = 1.6f;
        public ParticleSystem sparkles;
        [Tooltip("說明最後一行（這一關的目標／風的提醒）")]
        public string hint = "點亮路上三座石像";

        Vector3 home;
        float hideT = -1f;
        bool? lastHeadset;
        Color titleCol, bodyCol, statusCol;

        void Start()
        {
            home = transform.position;
            var font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft JhengHei", "Microsoft YaHei", "Noto Sans CJK TC", "Noto Sans CJK SC", "Noto Sans CJK JP", "PingFang TC", "Arial" }, 48);
            foreach (var t in new[] { title, body, status })
            {
                if (t == null || font == null) continue;
                t.font = font;
                t.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            }
            if (title != null) titleCol = title.color;
            if (body != null) bodyCol = body.color;
            if (status != null) statusCol = status.color;
        }

        void Update()
        {
            if (game == null) return;

            if (game.CurrentState == LanternGame.State.Calibrating)
            {
                if (hideT >= 0f || !Visible) Show();
                if (status != null)
                    status.text = !string.IsNullOrEmpty(game.CalibrationHint) ? game.CalibrationHint
                        : "站直不動 " + Mathf.CeilToInt((1f - game.CalibrationProgress) * game.autoCalibrateHold) + " 秒開始";
            }
            else if (game.CurrentState != LanternGame.State.Calibrating && hideT < 0f && Visible)
            {
                if (status != null) status.text = "往左轉，沿參道走";
                var cam = Camera.main;
                if (hideAfterDistance > 0f && cam != null && game.startPoint != null)
                {
                    Vector3 d = cam.transform.position - game.startPoint.position; d.y = 0f;
                    if (d.magnitude > hideAfterDistance) { hideT = 0f; if (sparkles != null) sparkles.Play(); }
                }
            }

            bool headset = SidePosture.HeadsetActive;
            if (body != null && lastHeadset != headset)
            {
                lastHeadset = headset;
                body.text = headset
                    ? "左搖桿　走路\n右搖桿　轉向\nA　開始　　B　重來\n" + hint
                    : "WASD　走路\nEnter　開始　Backspace　重來\nF1~F5　模擬代償\n" + hint;
            }

            if (hideT >= 0f)
            {
                hideT += Time.deltaTime;
                float t = Mathf.Clamp01(hideT / hideDuration);
                float fade = 1f - Mathf.Clamp01(t * 2f);
                SetAlpha(fade);
                float sink = t * t;
                transform.position = home + Vector3.down * sink * 2.2f;
                if (t >= 1f) gameObject.SetActive(false);
            }
        }

        bool Visible => gameObject.activeSelf && transform.position == home;

        void Show()
        {
            hideT = -1f;
            transform.position = home;
            SetAlpha(1f);
        }

        /// <summary>重來時 LanternGame 呼叫，讓立札重新升起。</summary>
        public void ResetBoard()
        {
            gameObject.SetActive(true);
            Show();
        }

        void SetAlpha(float a)
        {
            if (title != null) title.color = new Color(titleCol.r, titleCol.g, titleCol.b, titleCol.a * a);
            if (body != null) body.color = new Color(bodyCol.r, bodyCol.g, bodyCol.b, bodyCol.a * a);
            if (status != null) status.color = new Color(statusCol.r, statusCol.g, statusCol.b, statusCol.a * a);
        }
    }
}
