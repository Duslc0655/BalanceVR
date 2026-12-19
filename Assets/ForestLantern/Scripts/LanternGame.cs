using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace ForestLantern
{
    /// <summary>
    /// 點燈人的關卡流程：校正 → 端著兩根蠟燭走到終點 → 點亮石燈籠、喚出森林精靈 → 一到三朵花評分。
    /// 燈熄了不重來，姿勢回正就會重新點燃，所以不會有挫折感；熄燈次數和代償次數會反映在花朵上。
    /// </summary>
    public class LanternGame : MonoBehaviour
    {
        public enum State { Calibrating, Walking, Finished }
        public static LanternGame Instance { get; private set; }

        [Header("關卡")]
        public int levelNumber = 1;
        public string levelTitle = "夜・參道";
        [Tooltip("過關後按 A／Enter 載入的場景名稱；空白 = 最後一關")]
        public string nextScene = "";
        public bool HasNextLevel => !string.IsNullOrEmpty(nextScene);
        public string spiritName = "稻荷狐、狛犬、神鹿";
        [TextArea] public string trainedParts = "肩胛穩定（斜方肌下束、前鋸肌）\n軀幹直立（豎脊肌、腹斜肌）";
        [Tooltip("第三朵花：兩側代償次數加起來不超過這個數")]
        public int compensationLimit = 4;

        [Header("參照")]
        public SidePosture posture;
        public Candle leftCandle;
        public Candle rightCandle;
        public XROrigin origin;
        public Transform startPoint;
        public GoalShrine goal;
        [Tooltip("沿路要點亮的石像（每關三座）")]
        public StoneStatue[] statues = new StoneStatue[0];
        public TutorialBoard tutorial;

        [Header("校正")]
        [Tooltip("站在起點保持不動幾秒自動校正（0 = 只用按鈕）")]
        public float autoCalibrateHold = 3f;
        public bool forceFloorOrigin = true;
        [Tooltip("進入 Play 後最多等幾秒確認有沒有頭顯，沒有才啟用 XR 模擬器")]
        public float headsetDetectTimeout = 1.5f;
        [Tooltip("還沒開始就走離起點這麼遠（公尺），自動校正並開始")]
        public float leaveStartDistance = 1.5f;

        public State CurrentState { get; private set; } = State.Calibrating;
        public float RunTime { get; private set; }
        public string CalibrationHint { get; private set; } = "";
        public float CalibrationProgress => autoCalibrateHold > 0f ? Mathf.Clamp01(stillTimer / autoCalibrateHold) : 0f;
        public int Flowers { get; private set; }
        public string Feedback { get; private set; } = "";
        public string Progress { get; private set; } = "";
        /// <summary>給 HUD 顯示的短暫提示（例如「右邊的燈熄了」）。</summary>
        public string Toast { get; private set; } = "";
        public float ToastTime { get; private set; }

        public int StatuesLit
        {
            get { int n = 0; foreach (var s in statues) if (s != null && s.IsLit) n++; return n; }
        }
        public int StatueTotal => statues.Length;
        public string LitSpiritNames
        {
            get
            {
                var sb = new System.Text.StringBuilder();
                foreach (var s in statues)
                    if (s != null && s.IsLit) { if (sb.Length > 0) sb.Append("、"); sb.Append(s.spiritName); }
                return sb.ToString();
            }
        }

        public int TotalExtinguishes => leftCandle.Extinguishes + rightCandle.Extinguishes;
        public int TotalEpisodes => leftCandle.Episodes + rightCandle.Episodes;
        public float CleanRatio => RunTime > 0f ? 1f - Mathf.Clamp01(Mathf.Max(leftCandle.CompSeconds, rightCandle.CompSeconds) / RunTime) : 1f;

        float stillTimer, simulatorWait;
        bool simulatorChecked;
        Vector3 lastHeadPos, lastMid;
        InputAction calibrateAction, restartAction;
        AudioSource audioSource;
        AudioClip chimeStart, chimeRelight, chimeGoal, softOut;

        void Awake()
        {
            Instance = this;
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.volume = 0.6f;
            // 五聲音階的風鈴聲，柔和不刺耳
            chimeStart = Chime(new[] { 587.3f, 784f, 880f }, 0.18f);
            chimeRelight = Chime(new[] { 880f, 1174.7f }, 0.14f);
            chimeGoal = Chime(new[] { 587.3f, 659.3f, 784f, 880f, 1174.7f }, 0.22f);
            softOut = Chime(new[] { 440f, 392f }, 0.2f, 0.5f);

            calibrateAction = new InputAction("Calibrate", InputActionType.Button);
            calibrateAction.AddBinding("<XRController>{RightHand}/primaryButton");
            calibrateAction.AddBinding("<XRController>{LeftHand}/primaryButton");
            calibrateAction.AddBinding("<Keyboard>/enter");
            restartAction = new InputAction("Restart", InputActionType.Button);
            restartAction.AddBinding("<XRController>{RightHand}/secondaryButton");
            restartAction.AddBinding("<Keyboard>/backspace");

            if (forceFloorOrigin && origin != null)
                origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        }

        void OnEnable() { calibrateAction.Enable(); restartAction.Enable(); }
        void OnDisable() { calibrateAction.Disable(); restartAction.Disable(); }

        void Update()
        {
            EnableSimulatorIfNoHeadset();
            if (restartAction.WasPressedThisFrame()) Restart();

            switch (CurrentState)
            {
                case State.Calibrating: UpdateCalibration(); break;
                case State.Walking:
                    RunTime += Time.deltaTime;
                    if (calibrateAction.WasPressedThisFrame()) posture.Calibrate();
                    break;
                case State.Finished:
                    if (HasNextLevel && calibrateAction.WasPressedThisFrame()) SceneManager.LoadScene(nextScene);
                    break;
            }
        }

        /// <summary>
        /// 場景裡的 XR 模擬器預設是關的：有頭顯就保持關閉（不然會把真的頭顯移除），逾時都沒有頭顯才打開。
        /// </summary>
        void EnableSimulatorIfNoHeadset()
        {
            if (simulatorChecked) return;
            bool headset = SidePosture.HeadsetActive;
            simulatorWait += Time.unscaledDeltaTime;
            if (!headset && simulatorWait < headsetDetectTimeout) return;
            simulatorChecked = true;
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string n = mb.GetType().Name;
                if (n == "XRInteractionSimulator" || n == "XRDeviceSimulator")
                {
                    if (mb.gameObject.activeSelf != !headset) mb.gameObject.SetActive(!headset);
                    Debug.Log("[點燈人] " + (headset ? "偵測到頭顯，不啟用 " : "沒偵測到頭顯，啟用 ") + n);
                }
            }
        }

        void UpdateCalibration()
        {
            bool pressed = calibrateAction.WasPressedThisFrame();
            bool ready = true;
            string hint = "";
            if (SidePosture.HeadsetActive) ready = posture.ReadyToCalibrate(out hint);
            CalibrationHint = hint;
            if (posture.head != null && autoCalibrateHold > 0f)
            {
                float dt = Mathf.Max(Time.deltaTime, 1e-4f);
                float moved = (posture.head.position - lastHeadPos).magnitude / dt;
                lastHeadPos = posture.head.position;
                if (posture.HandsLive)
                {
                    Vector3 mid = (posture.HandPos(SidePosture.Side.Left) + posture.HandPos(SidePosture.Side.Right)) * 0.5f;
                    moved = Mathf.Max(moved, (mid - lastMid).magnitude / dt);
                    lastMid = mid;
                }
                stillTimer = ready && moved < 0.08f ? stillTimer + Time.deltaTime : 0f;
            }
            if ((pressed || (autoCalibrateHold > 0f && stillTimer >= autoCalibrateHold)) && posture.Calibrate())
            {
                StartRun();
                return;
            }
            // 沒等校正就直接走出起點（例如從上一關接過來）：用現在的姿勢校正並開始，
            // 不然整關都停在「校正中」，石像點不亮、終點也不算。
            if (posture.head != null && startPoint != null)
            {
                Vector3 d = posture.head.position - startPoint.position; d.y = 0f;
                if (d.magnitude > leaveStartDistance)
                {
                    posture.Calibrate();
                    StartRun();
                }
            }
        }

        void StartRun()
        {
            stillTimer = 0f;
            leftCandle.ResetCandle();
            rightCandle.ResetCandle();
            RunTime = 0f;
            CurrentState = State.Walking;
            audioSource.PlayOneShot(chimeStart);
            Haptics.PulseBoth(0.3f, 0.12f);
            ShowToast("出發吧，慢慢走");
        }

        public void OnCandleOut(Candle c)
        {
            audioSource.PlayOneShot(softOut, 0.6f);
            ShowToast(SidePosture.SideLabel(c.side) + "邊的燈熄了，把" + SidePosture.SideLabel(c.side) + "肩放鬆、身體站直，等它重新點亮");
        }

        public void OnCandleRelit(Candle c)
        {
            audioSource.PlayOneShot(chimeRelight);
            ShowToast("螢火幫你重新點亮了" + SidePosture.SideLabel(c.side) + "邊的燈");
        }

        public void OnStatueLit(StoneStatue s)
        {
            audioSource.PlayOneShot(chimeRelight);
            Haptics.PulseBoth(0.35f, 0.15f);
        }

        public void OnReachedGoal()
        {
            if (CurrentState != State.Walking) return;
            CurrentState = State.Finished;
            audioSource.PlayOneShot(chimeGoal);
            Haptics.PulseBoth(0.4f, 0.3f);
            Score();
            if (goal != null)
            {
                goal.LightUp(this);
                // 精靈聚到終點燈籠旁邊
                int i = 0;
                foreach (var st in statues)
                {
                    if (st == null || st.spirit == null || !st.spirit.IsAwake) { i++; continue; }
                    Vector3 p = goal.transform.position + goal.transform.rotation * new Vector3(-0.9f - i * 0.6f, 0f, -0.9f + i * 0.25f);
                    st.spirit.GatherAt(p);
                    i++;
                }
            }
            SaveSession();
        }

        void Score()
        {
            Flowers = 0;
            if (StatuesLit >= StatueTotal) Flowers++;
            if (TotalExtinguishes == 0) Flowers++;
            if (TotalEpisodes <= compensationLimit) Flowers++;
            Feedback = BuildFeedback();
            Progress = CompareWithLast();
        }

        string BuildFeedback()
        {
            var l = leftCandle; var r = rightCandle;
            float total = l.CompSeconds + r.CompSeconds;
            if (total < 1f) return "兩邊的肩膀都很放鬆，身體一路站得直直的，燭火幾乎沒有晃。";

            Candle worse = l.CompSeconds >= r.CompSeconds ? l : r;
            string side = SidePosture.SideLabel(worse.side);
            string habit;
            float s = worse.ShrugSeconds, ln = worse.LeanSeconds, b = worse.BendSeconds;
            if (s >= ln && s >= b) habit = side + "肩容易往上提（聳肩）。下次試著讓" + side + "肩往下、往後收，手肘貼近身體。";
            else if (ln >= b) habit = "身體容易往" + side + "邊歪。試著把重量平均放在兩腳，頭頂像被一條線往上拉。";
            else habit = "身體容易往前彎去看蠟燭。眼睛看前方的路就好，蠟燭用餘光看。";

            float diff = Mathf.Abs(l.CompSeconds - r.CompSeconds);
            string balance = diff < total * 0.2f ? "兩邊代償差不多。" : side + "邊比較常代償（" + worse.CompSeconds.ToString("F0") + " 秒）。";
            return balance + habit;
        }

        // ---------------------------------------------------------------- 紀錄

        string SessionPath => Path.Combine(Application.persistentDataPath, "forest_lantern_sessions.csv");

        string CompareWithLast()
        {
            try
            {
                if (!File.Exists(SessionPath)) return "這是第一次走這一關，之後會和這次比較。";
                string last = null;
                foreach (var line in File.ReadAllLines(SessionPath))
                    if (line.Split(',').Length > 7 && line.Split(',')[1] == levelNumber.ToString()) last = line;
                if (last == null) return "這是第一次走這一關，之後會和這次比較。";
                var f = last.Split(',');
                int lastEpisodes = int.Parse(f[4], CultureInfo.InvariantCulture);
                float lastClean = float.Parse(f[6], CultureInfo.InvariantCulture);
                int d = lastEpisodes - TotalEpisodes;
                string a = d > 0 ? "代償少了 " + d + " 次" : d < 0 ? "代償多了 " + (-d) + " 次" : "代償次數一樣";
                float dc = (CleanRatio - lastClean) * 100f;
                string bText = Mathf.Abs(dc) < 1f ? "正確姿勢比例差不多" : "正確姿勢比例" + (dc > 0 ? "提高 " : "降低 ") + Mathf.Abs(dc).ToString("F0") + "%";
                return "和上次比：" + a + "，" + bText + "。";
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[點燈人] 讀不到上次紀錄：" + e.Message);
                return "";
            }
        }

        void SaveSession()
        {
            try
            {
                bool header = !File.Exists(SessionPath);
                using (var w = new StreamWriter(SessionPath, true))
                {
                    if (header) w.WriteLine("time,level,run_seconds,flowers,episodes,extinguishes,clean_ratio,left_comp_s,right_comp_s,left_shrug_s,right_shrug_s,left_lean_s,right_lean_s,bend_s");
                    var ic = CultureInfo.InvariantCulture;
                    w.WriteLine(string.Join(",",
                        System.DateTime.Now.ToString("s"), levelNumber, RunTime.ToString("F1", ic), Flowers, TotalEpisodes, TotalExtinguishes,
                        CleanRatio.ToString("F3", ic),
                        leftCandle.CompSeconds.ToString("F1", ic), rightCandle.CompSeconds.ToString("F1", ic),
                        leftCandle.ShrugSeconds.ToString("F1", ic), rightCandle.ShrugSeconds.ToString("F1", ic),
                        leftCandle.LeanSeconds.ToString("F1", ic), rightCandle.LeanSeconds.ToString("F1", ic),
                        Mathf.Max(leftCandle.BendSeconds, rightCandle.BendSeconds).ToString("F1", ic)));
                }
                Debug.Log("[點燈人] 紀錄已存到 " + SessionPath);
            }
            catch (System.Exception e) { Debug.LogWarning("[點燈人] 無法存紀錄：" + e.Message); }
        }

        // ---------------------------------------------------------------- 其他

        public void Restart()
        {
            if (origin != null && startPoint != null)
            {
                var cc = origin.GetComponent<CharacterController>();
                bool ccOn = cc != null && cc.enabled;
                if (ccOn) cc.enabled = false;
                float eye = posture.head != null ? posture.head.position.y - origin.transform.position.y : 1.6f;
                origin.MoveCameraToWorldLocation(startPoint.position + Vector3.up * eye);
                Vector3 camFwd = Vector3.ProjectOnPlane(origin.Camera.transform.forward, Vector3.up);
                origin.RotateAroundCameraUsingOriginUp(Vector3.SignedAngle(camFwd, startPoint.forward, Vector3.up));
                if (ccOn) cc.enabled = true;
            }
            if (goal != null) goal.ResetShrine();
            foreach (var st in statues) if (st != null) st.ResetStatue();
            if (tutorial != null) tutorial.ResetBoard();
            leftCandle.ResetCandle();
            rightCandle.ResetCandle();
            RunTime = 0f; stillTimer = 0f; Flowers = 0; Feedback = Progress = "";
            CurrentState = State.Calibrating;
        }

        public void ShowToast(string msg) { Toast = msg; ToastTime = Time.time; }

        static AudioClip Chime(float[] notes, float gap, float volume = 1f)
        {
            int rate = 44100;
            int per = (int)(rate * gap);
            int tail = rate;   // 每個音延續 1 秒慢慢消失
            var data = new float[per * (notes.Length - 1) + tail];
            for (int n = 0; n < notes.Length; n++)
                for (int i = 0; i < tail; i++)
                {
                    float t = (float)i / rate;
                    float env = Mathf.Min(1f, i / 200f) * Mathf.Exp(-t * 4f);
                    float v = Mathf.Sin(2f * Mathf.PI * notes[n] * t) * 0.7f + Mathf.Sin(2f * Mathf.PI * notes[n] * 2.01f * t) * 0.2f;
                    data[n * per + i] += v * env * 0.22f * volume;
                }
            var clip = AudioClip.Create("chime", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
