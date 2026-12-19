using UnityEngine;

namespace ForestLantern
{
    /// <summary>終點的石燈籠：抵達時燈慢慢亮起，森林精靈從光裡出現，飄在燈籠旁邊看著玩家。</summary>
    public class GoalShrine : MonoBehaviour
    {
        public Renderer lanternWindow;
        public Light lanternLight;
        public Renderer halo;
        public Transform spirit;
        public ParticleSystem sparkles;
        public float lightUpTime = 2f;
        public float spiritDelay = 1.2f;
        public float lanternIntensity = 3f;

        float timer = -1f;
        Vector3 spiritScale, spiritHome;
        MaterialPropertyBlock mpb;
        static readonly Color off = new Color(0.25f, 0.22f, 0.2f);
        static readonly Color on = new Color(1f, 0.78f, 0.45f);

        void Start()
        {
            mpb = new MaterialPropertyBlock();
            if (spirit != null) { spiritScale = spirit.localScale; spiritHome = spirit.position; }
            ResetShrine();
        }

        public void ResetShrine()
        {
            timer = -1f;
            if (mpb == null) mpb = new MaterialPropertyBlock();
            SetWindow(off);
            if (lanternLight != null) { lanternLight.intensity = 0f; lanternLight.enabled = false; }
            if (halo != null) halo.enabled = false;
            if (spirit != null) spirit.gameObject.SetActive(false);
        }

        public void LightUp(LanternGame game)
        {
            timer = 0f;
            if (lanternLight != null) lanternLight.enabled = true;
            if (halo != null) halo.enabled = true;
            if (sparkles != null) sparkles.Play();
        }

        void Update()
        {
            if (timer < 0f) return;
            timer += Time.deltaTime;
            float t = Mathf.Clamp01(timer / lightUpTime);
            float e = t * t * (3f - 2f * t);
            SetWindow(Color.Lerp(off, on, e));
            if (lanternLight != null) lanternLight.intensity = lanternIntensity * e * (1f + Mathf.Sin(Time.time * 7f) * 0.04f);

            if (spirit == null) return;
            float s = Mathf.Clamp01((timer - spiritDelay) / 1.5f);
            if (s <= 0f) return;
            if (!spirit.gameObject.activeSelf) spirit.gameObject.SetActive(true);
            float pop = s < 1f ? Mathf.Sin(s * Mathf.PI * 0.5f) * (1f + 0.12f * Mathf.Sin(s * Mathf.PI)) : 1f;
            spirit.localScale = spiritScale * pop;
            spirit.position = spiritHome + Vector3.up * (Mathf.Sin(Time.time * 1.4f) * 0.06f + (1f - s) * -0.3f);
            // 轉向玩家
            var cam = Camera.main;
            if (cam != null)
            {
                Vector3 to = Vector3.ProjectOnPlane(cam.transform.position - spirit.position, Vector3.up);
                if (to.sqrMagnitude > 0.01f)
                    spirit.rotation = Quaternion.Slerp(spirit.rotation, Quaternion.LookRotation(to.normalized, Vector3.up), 1f - Mathf.Exp(-3f * Time.deltaTime));
            }
        }

        void SetWindow(Color c)
        {
            if (lanternWindow == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();
            lanternWindow.GetPropertyBlock(mpb);
            mpb.SetColor("_BaseColor", c); mpb.SetColor("_Color", c);
            mpb.SetColor("_EmissionColor", c * 2f);
            lanternWindow.SetPropertyBlock(mpb);
        }
    }
}
