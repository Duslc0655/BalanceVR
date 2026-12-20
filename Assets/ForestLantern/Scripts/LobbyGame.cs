using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Video;

namespace ForestLantern
{
    /// <summary>
    /// 開始大廳：巨大石板上寫遊戲簡介，前面坐著招財貓。
    /// 從桌上拿一枚硬幣投進招財貓前的投錢箱，就進入第一關。
    /// </summary>
    public class LobbyGame : MonoBehaviour
    {
        public static LobbyGame Instance { get; private set; }

        [Tooltip("投完硬幣後載入的場景")]
        public string firstLevel = "Level1_Sando";
        [Tooltip("投入後等幾秒再進關卡（看招財貓開心一下）")]
        public float startDelay = 2.4f;
        [Header("過場：投幣 → 穿越千本鳥居 → 第一關")]
        public VideoClip coinCinematic;
        [Tooltip("投幣後先看招財貓開心幾秒，再開始過場")]
        public float cinematicDelay = 1.2f;
        public XROrigin origin;
        public BoxCollider box;
        public Beckon beckon;
        public ParticleSystem sparkles;
        [Header("石板上的字（執行時換成中文字型並放大塞滿石面）")]
        public TMP_Text[] texts = new TMP_Text[0];
        public Transform textBlock;
        public Vector2 textArea = new Vector2(3.2f, 3.6f);
        [Tooltip("電腦（鍵鼠模擬器）測試時的眼睛高度（公尺）")]
        public float simulatorEyeHeight = 1.5f;

        public bool Started { get; private set; }
        float startTimer;
        AudioSource audioSource;
        int fitFrames;
        Cinematic cinematic;
        AsyncOperation loading;
        bool cinematicStarted;

        void Awake()
        {
            Instance = this;
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.volume = 0.6f;
            if (origin != null) origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        void Start()
        {
            if (coinCinematic != null && origin != null && origin.Camera != null)
                cinematic = Cinematic.Prepare(coinCinematic, origin.Camera);
            for (int i = 0; i < texts.Length; i++)
                ForestFonts.Apply(texts[i], ForestFonts.Story, 0.08f, i == 0 ? new Color(0.92f, 0.92f, 0.95f, 0.45f) : new Color(0.2f, 0.1f, 0.05f, 0.7f));
        }

        void Update()
        {
            EnableSimulatorIfNoHeadset();
            FixSimulatorHeight();
            if (fitFrames < 12) { fitFrames++; TutorialBoard.Fit(textBlock, textArea); }

            if (Started)
            {
                startTimer += Time.deltaTime;
                if (cinematic == null)
                {
                    if (startTimer >= startDelay) SceneManager.LoadScene(firstLevel);
                }
                else if (!cinematicStarted && startTimer >= cinematicDelay)
                {
                    cinematicStarted = true;
                    // 過場播放時先在背景載入第一關，播完直接切過去
                    loading = SceneManager.LoadSceneAsync(firstLevel);
                    if (loading != null) loading.allowSceneActivation = false;
                    cinematic.Play(() =>
                    {
                        if (loading != null) loading.allowSceneActivation = true;
                        else SceneManager.LoadScene(firstLevel);
                    });
                }
            }
        }

        /// <summary>硬幣投進投錢箱：招財貓用力招手、撒金光，播穿越過場，然後進第一關。</summary>
        public void OnCoinOffered()
        {
            if (Started) return;
            Started = true;
            audioSource.PlayOneShot(LanternGame.Chime(new[] { 587.3f, 659.3f, 784f, 880f, 1174.7f }, 0.16f));
            Haptics.PulseBoth(0.4f, 0.2f);
            if (beckon != null) { beckon.speed *= 2.5f; beckon.angle *= 1.3f; }
            if (sparkles != null) sparkles.Play();
        }

        // ---------- 沒戴頭顯時打開 XR 模擬器（跟關卡一樣）

        float simulatorWait, simulatorTimer;
        bool simulatorChecked, simulatorOn, simulatorHeightFixed;

        void EnableSimulatorIfNoHeadset()
        {
            if (simulatorChecked) return;
            bool headset = SidePosture.HeadsetActive;
            simulatorWait += Time.unscaledDeltaTime;
            if (!headset && simulatorWait < 1.5f) return;
            simulatorChecked = true;
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string n = mb.GetType().Name;
                if (n == "XRInteractionSimulator" || n == "XRDeviceSimulator")
                {
                    if (mb.gameObject.activeSelf != !headset) mb.gameObject.SetActive(!headset);
                    if (!headset) simulatorOn = true;
                }
            }
        }

        void FixSimulatorHeight()
        {
            if (!simulatorOn || simulatorHeightFixed || origin == null || origin.Camera == null) return;
            simulatorTimer += Time.unscaledDeltaTime;
            if (simulatorTimer < 0.5f) return;
            simulatorHeightFixed = true;
            var offset = origin.CameraFloorOffsetObject != null ? origin.CameraFloorOffsetObject.transform : null;
            if (offset == null) return;
            float h = origin.Camera.transform.position.y - origin.transform.position.y;
            offset.localPosition += Vector3.up * (simulatorEyeHeight - h);
        }
    }
}
