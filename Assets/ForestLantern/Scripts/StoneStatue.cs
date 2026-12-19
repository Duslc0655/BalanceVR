using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 石像前的燈台。玩家要自己走過去，把手上還亮著的蠟燭靠近燈芯才點得亮（燈台在胸口高度，不用彎腰）。
    /// 點亮後石像的眼睛亮起，對應的神獸從石像跳下來，在參道上陪玩家走。
    /// </summary>
    public class StoneStatue : MonoBehaviour
    {
        public string spiritName = "稻荷狐";
        [Tooltip("燈台的燈芯：蠟燭火苗靠近這裡就點亮")]
        public Transform wick;
        [Tooltip("水平距離多近算點到（公尺）")]
        public float lightRadius = 0.38f;
        [Tooltip("高度差多少以內算點到（公尺）")]
        public float lightHeight = 0.45f;
        [Tooltip("石像頭頂：神獸從這裡跳出來")]
        public Transform spiritSpawn;
        [Tooltip("神獸跳下來的落點（參道邊）")]
        public Transform spiritLanding;
        public Renderer[] glowParts;
        public Light statueLight;
        public Renderer marker;
        public Renderer halo;
        public Companion spirit;
        public ParticleSystem sparkles;
        public float lightUpTime = 1.2f;
        public float glowIntensity = 2.5f;

        public bool IsLit { get; private set; }

        float timer = -1f;
        MaterialPropertyBlock mpb;
        static readonly Color off = new Color(0.12f, 0.11f, 0.1f);
        static readonly Color on = new Color(1f, 0.8f, 0.5f);

        void Start() => ResetStatue();

        public void ResetStatue()
        {
            IsLit = false; timer = -1f;
            SetGlow(off, 0f);
            if (statueLight != null) { statueLight.intensity = 0f; statueLight.enabled = false; }
            if (marker != null) marker.enabled = true;
            if (halo != null) halo.enabled = false;
            if (spirit != null) spirit.ResetCompanion();
        }

        bool Near(Candle c)
        {
            if (c == null || !c.Lit || c.flamePivot == null || wick == null) return false;
            Vector3 d = c.flamePivot.position - wick.position;
            float dy = Mathf.Abs(d.y); d.y = 0f;
            return d.magnitude < lightRadius && dy < lightHeight;
        }

        void Update()
        {
            if (!IsLit)
            {
                var game = LanternGame.Instance;
                if (game == null || game.CurrentState != LanternGame.State.Walking) return;
                if (Near(game.leftCandle) || Near(game.rightCandle)) Light(game);
                return;
            }
            timer += Time.deltaTime;
            float t = Mathf.Clamp01(timer / lightUpTime);
            float e = t * t * (3f - 2f * t);
            SetGlow(Color.Lerp(off, on, e), e);
            if (statueLight != null) statueLight.intensity = glowIntensity * e * (1f + Mathf.Sin(Time.time * 6f) * 0.05f);
            if (timer > 0.8f && spirit != null && !spirit.IsAwake)
                spirit.AwakenFrom(spiritSpawn != null ? spiritSpawn.position : transform.position + Vector3.up,
                                  spiritLanding != null ? spiritLanding.position : transform.position);
        }

        void Light(LanternGame game)
        {
            IsLit = true; timer = 0f;
            if (statueLight != null) statueLight.enabled = true;
            if (marker != null) marker.enabled = false;
            if (halo != null) halo.enabled = true;
            if (sparkles != null) sparkles.Play();
            game.OnStatueLit(this);
        }

        void SetGlow(Color c, float e)
        {
            if (glowParts == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();
            foreach (var r in glowParts)
            {
                if (r == null) continue;
                r.enabled = e > 0.01f || r.name != "DishFlame";
                r.GetPropertyBlock(mpb);
                mpb.SetColor("_BaseColor", c); mpb.SetColor("_Color", c);
                mpb.SetColor("_EmissionColor", c * 2f);
                r.SetPropertyBlock(mpb);
            }
        }
    }
}
