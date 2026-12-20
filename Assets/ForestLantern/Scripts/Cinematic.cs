using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.Video;

namespace ForestLantern
{
    /// <summary>
    /// 投幣後的過場影片：畫面先暗下來，接著影片蓋滿整個視野（電腦螢幕或頭顯都一樣）。
    /// 播放時攝影機只拍影片那一層，所以桌子、招財貓、手都不會擋在前面。
    /// 影片最後一格是白光；下一個場景一開始也是同樣的白，再慢慢淡出看到參道，兩邊剛好接起來。
    /// </summary>
    public class Cinematic : MonoBehaviour
    {
        /// <summary>影片專用的圖層（沒被其他東西用的最後一層）。</summary>
        public const int Layer = 31;
        const float Distance = 1f;          // 銀幕離眼睛（公尺）
        const float FadeTime = 0.45f;
        /// <summary>下一個場景開頭要從這個顏色淡出（影片最後一格的顏色）。</summary>
        static Color? carryColor;
        static Material overlay;

        VideoPlayer player;
        RenderTexture rt;
        CanvasGroup group;
        RawImage screen;
        Camera cam;
        Action onDone;
        float fade, elapsed;
        bool started, finished, playCalled, reachedEnd, culled;
        int savedMask;
        CameraClearFlags savedClear;
        Color savedBg;

        /// <summary>準備好影片（先解碼，投幣時就能馬上播）。</summary>
        public static Cinematic Prepare(VideoClip clip, Camera camera)
        {
            if (clip == null || camera == null) return null;
            var go = new GameObject("Cinematic_" + clip.name);
            var c = go.AddComponent<Cinematic>();
            c.Init(clip, camera);
            return c;
        }

        static Material Overlay()
        {
            if (overlay != null) return overlay;
            // 畫在所有東西上面（ZTest Always、最後才畫）
            overlay = new Material(Graphic.defaultGraphicMaterial) { name = "CinematicOverlay", renderQueue = 4000 };
            overlay.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            return overlay;
        }

        void Init(VideoClip clip, Camera camera)
        {
            cam = camera;
            rt = new RenderTexture(Mathf.Max(16, (int)clip.width), Mathf.Max(16, (int)clip.height), 0);
            var prev = RenderTexture.active;
            RenderTexture.active = rt; GL.Clear(true, true, Color.black);
            RenderTexture.active = prev;

            player = gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.isLooping = false;
            player.clip = clip;
            player.renderMode = VideoRenderMode.RenderTexture;
            player.targetTexture = rt;
            player.audioOutputMode = VideoAudioOutputMode.None;
            player.skipOnDrop = true;
            player.waitForFirstFrame = true;
            player.loopPointReached += _ => reachedEnd = true;
            player.Prepare();

            var canvasGo = new GameObject("Screen", typeof(RectTransform));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 1000;
            canvasGo.transform.localScale = Vector3.one * 0.001f;
            ((RectTransform)canvasGo.transform).sizeDelta = new Vector2(1000f, 1000f);
            group = canvasGo.AddComponent<CanvasGroup>();
            group.alpha = 0f;

            var black = new GameObject("Black", typeof(RectTransform)).AddComponent<Image>();
            black.transform.SetParent(canvasGo.transform, false);
            black.rectTransform.sizeDelta = new Vector2(30000f, 30000f);   // 30 m，蓋滿視野
            black.color = Color.black;
            black.material = Overlay();
            black.raycastTarget = false;

            screen = new GameObject("Video", typeof(RectTransform)).AddComponent<RawImage>();
            screen.transform.SetParent(canvasGo.transform, false);
            screen.texture = rt;
            screen.material = Overlay();
            screen.raycastTarget = false;
            screen.enabled = false;

            foreach (var t in GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
            canvasGo.SetActive(false);
        }

        /// <summary>開始播。播完後呼叫 done（畫面停在最後一格，直到換場景）。</summary>
        public void Play(Action done)
        {
            if (started) return;
            started = true; onDone = done;
            group.gameObject.SetActive(true);
            Follow();
        }

        void LateUpdate()
        {
            if (!started) return;
            Follow();
            if (finished) return;
            float dt = Time.unscaledDeltaTime;
            elapsed += dt;

            // 1. 先暗下來
            fade = Mathf.Min(1f, fade + dt / FadeTime);
            group.alpha = fade;
            if (fade < 1f) return;

            // 2. 全黑之後攝影機只拍影片，場景裡的東西不會再擋到
            if (!culled) Cull(true);
            if (!playCalled && player.isPrepared) { playCalled = true; player.Play(); }
            if (playCalled && player.frame >= 0) screen.enabled = true;

            double len = player.clip != null ? player.clip.length : 4.0;
            // 影片出問題也不要卡住玩家
            if (reachedEnd || elapsed > len + FadeTime + 3.0)
            {
                finished = true;
                carryColor = LastFrameColor();
                onDone?.Invoke();
            }
        }

        Color LastFrameColor()
        {
            // 影片最後是白光；讀不到就當白色
            try
            {
                var prev = RenderTexture.active;
                var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(rt.width / 2, rt.height / 2, 1, 1), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                Color c = tex.GetPixel(0, 0); c.a = 1f;
                Destroy(tex);
                return c;
            }
            catch { return Color.white; }
        }

        void Cull(bool on)
        {
            if (cam == null) return;
            if (on)
            {
                savedMask = cam.cullingMask; savedClear = cam.clearFlags; savedBg = cam.backgroundColor;
                cam.cullingMask = 1 << Layer;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                culled = true;
            }
            else if (culled)
            {
                cam.cullingMask = savedMask; cam.clearFlags = savedClear; cam.backgroundColor = savedBg;
                culled = false;
            }
        }

        /// <summary>銀幕貼在眼前、大小剛好蓋滿畫面（比例不對就裁掉邊緣，不留黑邊）。</summary>
        void Follow()
        {
            if (cam == null) return;
            Transform head = cam.transform;
            transform.SetPositionAndRotation(head.position + head.forward * Distance, head.rotation);
            float viewH = 2f * Distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.12f;
            float viewW = viewH * Mathf.Max(0.5f, cam.aspect);
            float videoAspect = rt.width / (float)rt.height;
            float w = Mathf.Max(viewW, viewH * videoAspect);
            screen.rectTransform.sizeDelta = new Vector2(w, w / videoAspect) * 1000f;
        }

        void OnDestroy()
        {
            Cull(false);
            if (rt != null) { rt.Release(); Destroy(rt); }
        }

        // ---------- 下一個場景：從影片最後一格的顏色淡出

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Hook() => SceneManager.sceneLoaded += OnSceneLoaded;

        static void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (!carryColor.HasValue) return;
            FadeIn.Begin(carryColor.Value);
            carryColor = null;
        }

        class FadeIn : MonoBehaviour
        {
            const float Hold = 0.25f, Duration = 1.6f;
            Image img; float t; Camera cam; Transform canvasT;

            public static void Begin(Color c)
            {
                var go = new GameObject("FadeFromCinematic");
                var f = go.AddComponent<FadeIn>();
                var canvasGo = new GameObject("Canvas", typeof(RectTransform));
                canvasGo.transform.SetParent(go.transform, false);
                var canvas = canvasGo.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.sortingOrder = 1000;
                canvasGo.transform.localScale = Vector3.one * 0.001f;
                f.canvasT = canvasGo.transform;
                f.img = new GameObject("Color", typeof(RectTransform)).AddComponent<Image>();
                f.img.transform.SetParent(canvasGo.transform, false);
                f.img.rectTransform.sizeDelta = new Vector2(5000f, 5000f);   // 眼前 0.15 m 的 5 m 方塊，蓋滿視野
                f.img.color = c;
                f.img.material = Overlay();
                f.img.raycastTarget = false;
                f.LateUpdate();
            }

            void LateUpdate()
            {
                if (cam == null) cam = Camera.main;
                if (cam != null)
                {
                    float d = Mathf.Max(0.15f, cam.nearClipPlane * 3f);
                    canvasT.SetPositionAndRotation(cam.transform.position + cam.transform.forward * d, cam.transform.rotation);
                }
                t += Mathf.Min(Time.unscaledDeltaTime, 0.05f);   // 剛載入那格會卡一下，不算
                float k = Mathf.Clamp01((t - Hold) / Duration);
                Color c = img.color; c.a = 1f - k * k * (3f - 2f * k); img.color = c;
                if (k >= 1f) Destroy(gameObject);
            }
        }
    }
}
