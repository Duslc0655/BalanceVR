using System.Text;
using UnityEngine;

namespace GravitySmuggler
{
    /// <summary>頭顯前方的資訊面板與穩定度條。</summary>
    public class Hud : MonoBehaviour
    {
        public PostureMonitor posture;
        public TrayLiquid tray;
        public TextMesh text;
        public Transform barFill;
        public Renderer barRenderer;

        MaterialPropertyBlock mpb;
        readonly StringBuilder sb = new StringBuilder();

        void Start()
        {
            mpb = new MaterialPropertyBlock();
            if (text != null)
            {
                var font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft JhengHei", "Microsoft YaHei", "Noto Sans CJK TC", "Noto Sans CJK SC", "PingFang TC", "Arial" }, 48);
                if (font != null)
                {
                    text.font = font;
                    text.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                }
            }
        }

        void LateUpdate()
        {
            var gm = GameManager.Instance;
            if (gm == null || text == null) return;

            sb.Clear();
            switch (gm.CurrentState)
            {
                case GameManager.State.WaitingCalibration:
                    sb.AppendLine("<b>重力走私客</b>");
                    sb.AppendLine("站直、雙手平端托盤（手把在胸前）");
                    sb.AppendLine("保持不動 " + Mathf.CeilToInt((1f - gm.CalibrationProgress) * gm.autoCalibrateHold) + " 秒，或按 A / Enter 校正");
                    break;
                case GameManager.State.Running:
                    sb.AppendLine("警報 " + gm.AlarmCount + "   時間 " + gm.RunTime.ToString("F0") + "s   正確姿勢 " + (gm.CleanRatio * 100f).ToString("F0") + "%");
                    sb.AppendLine(posture.CompensationLevel > 0f ? "!! " + PostureMonitor.Label(posture.Dominant) + "！液體在晃" : "姿勢穩定");
                    if (!posture.HandsTracked) sb.AppendLine("（沒偵測到手把，只用頭部判斷）");
                    break;
                case GameManager.State.Alarm:
                    sb.AppendLine("<color=#ff4040><b>警報！</b></color>");
                    sb.AppendLine(gm.LastAlarmReason);
                    sb.AppendLine("回到檢查點…");
                    break;
                case GameManager.State.Finished:
                    sb.AppendLine("<b>走私成功！</b>");
                    sb.AppendLine("時間 " + gm.RunTime.ToString("F1") + "s   警報 " + gm.AlarmCount + " 次");
                    sb.AppendLine("正確姿勢 " + (gm.CleanRatio * 100f).ToString("F0") + "%");
                    sb.AppendLine("聳肩 " + gm.CompSeconds[PostureMonitor.Compensation.Shrug].ToString("F0") + "s  單側 " + gm.CompSeconds[PostureMonitor.Compensation.ShoulderHike].ToString("F0") +
                                  "s  側彎 " + gm.CompSeconds[PostureMonitor.Compensation.LateralLean].ToString("F0") + "s  前彎 " + gm.CompSeconds[PostureMonitor.Compensation.ForwardBend].ToString("F0") + "s");
                    sb.AppendLine("按 B / Backspace 重來");
                    break;
            }
            text.text = sb.ToString();

            if (barFill != null && tray != null)
            {
                float v = Mathf.Clamp01(tray.SloshLevel);
                barFill.localScale = new Vector3(Mathf.Max(0.001f, v), 1f, 1f);
                barFill.localPosition = new Vector3((v - 1f) * 0.5f, 0f, barFill.localPosition.z);
                if (barRenderer != null)
                {
                    barRenderer.GetPropertyBlock(mpb);
                    Color c = Color.Lerp(new Color(0.2f, 0.9f, 0.4f), new Color(1f, 0.2f, 0.1f), v);
                    mpb.SetColor("_BaseColor", c); mpb.SetColor("_Color", c);
                    barRenderer.SetPropertyBlock(mpb);
                }
            }
        }
    }
}
