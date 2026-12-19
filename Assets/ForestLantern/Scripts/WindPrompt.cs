using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 起風時在視野上方淡淡出現一行提示：「起風了　站立不動／保持蠟燭穩定」。
    /// 風停了就淡出。這是遊玩中唯一會出現的文字。
    /// </summary>
    public class WindPrompt : MonoBehaviour
    {
        public TextMesh text;
        public Renderer panel;
        public float distance = 1.6f;
        [Tooltip("在視線上方多高（公尺）")]
        public float height = 0.42f;
        public float followSpeed = 4f;
        public float fadeSpeed = 3f;

        Transform cam;
        float alpha;
        Color textCol, panelCol;
        MaterialPropertyBlock mpb;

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
                textCol = text.color;
            }
            if (panel != null && panel.sharedMaterial != null && panel.sharedMaterial.HasProperty("_BaseColor"))
                panelCol = panel.sharedMaterial.GetColor("_BaseColor");
            alpha = 0f;
            Apply();
            Follow(true);
        }

        void LateUpdate()
        {
            var wind = Wind.Instance;
            var game = LanternGame.Instance;
            bool show = wind != null && game != null && game.CurrentState == LanternGame.State.Walking
                        && (wind.CurrentPhase == Wind.Phase.Warning || wind.CurrentPhase == Wind.Phase.Gust);
            alpha = Mathf.MoveTowards(alpha, show ? 1f : 0f, fadeSpeed * Time.deltaTime);
            Follow(false);
            Apply();
        }

        void Apply()
        {
            bool on = alpha > 0.01f;
            if (text != null)
            {
                text.gameObject.SetActive(on);
                text.color = new Color(textCol.r, textCol.g, textCol.b, textCol.a * alpha);
            }
            if (panel != null)
            {
                panel.enabled = on;
                if (on)
                {
                    if (mpb == null) mpb = new MaterialPropertyBlock();
                    panel.GetPropertyBlock(mpb);
                    mpb.SetColor("_BaseColor", new Color(panelCol.r, panelCol.g, panelCol.b, panelCol.a * alpha));
                    panel.SetPropertyBlock(mpb);
                }
            }
        }

        void Follow(bool snap)
        {
            if (cam == null && Camera.main != null) cam = Camera.main.transform;
            if (cam == null) return;
            Vector3 fwd = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.01f) fwd = transform.forward;
            fwd.Normalize();
            Vector3 target = cam.position + fwd * distance + Vector3.up * height;
            Quaternion rot = Quaternion.LookRotation(target - cam.position, Vector3.up);
            float k = snap ? 1f : 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, target, k), Quaternion.Slerp(transform.rotation, rot, k));
        }
    }
}
