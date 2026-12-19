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
        public enum State { Calibrating, Walking, Finished, Failed }
        public static LanternGame Instance { get; private set; }

        [Header("關卡")]
        public int levelNumber = 1;
        public string levelTitle = "夜・參道";
        [Tooltip("過關後按 A／Enter 載入的場景名稱；空白 = 最後一關")]
        public string nextScene = "";
        public bool HasNextLevel => !string.IsNullOrEmpty(nextScene);
        [Tooltip("最後一關的「下個步道」回到這個場景")]
        public string firstScene = "Level1_Sando";
        [Tooltip("第三朵花：兩邊燭火的火力一路都保持在這個比例以上")]
        [Range(0f, 1f)] public float steadyFlameLimit = 0.5f;
        /// <summary>失敗時是哪一邊的燭火熄了。</summary>
        public Candle FailedCandle { get; private set; }
        public string FailReason { get; private set; } = "";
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
        public bool forceFloorOrigin = true;
        [Tooltip("進入 Play 後最多等幾秒確認有沒有頭顯，沒有才啟用 XR 模擬器")]
        public float headsetDetectTimeout = 1.5f;
        [Tooltip("電腦（鍵鼠模擬器）測試時的眼睛高度（公尺）")]
        public float simulatorEyeHeight = 1.5f;
        [Tooltip("兩根蠟燭都拿在手上後，頭（身體）移動多遠（公尺）就直接開始")]
        public float startMoveDistance = 0.3f;

        public State CurrentState { get; private set; } = State.Calibrating;
        public float RunTime { get; private set; }
        public string CalibrationHint { get; private set; } = "";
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

        public float MinFlame => Mathf.Min(leftCandle.MinLife, rightCandle.MinLife);
        public bool SteadyFlame => MinFlame >= steadyFlameLimit;
        public int TotalExtinguishes => leftCandle.Extinguishes + rightCandle.Extinguishes;
        public int TotalEpisodes => leftCandle.Episodes + rightCandle.Episodes;
        public float CleanRatio => RunTime > 0f ? 1f - Mathf.Clamp01(Mathf.Max(leftCandle.CompSeconds, rightCandle.CompSeconds) / RunTime) : 1f;

        float simulatorWait;
        bool simulatorChecked;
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

        bool simulatorOn;
        float simulatorTimer;
        bool simulatorHeightFixed;

        /// <summary>鍵鼠模擬器的頭預設偏高：開了模擬器之後把眼睛高度調到 simulatorEyeHeight。</summary>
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
            Debug.Log("[點燈人] 模擬器眼睛高度 " + h.ToString("F2") + " → " + simulatorEyeHeight.ToString("F2"));
        }

        void Update()
        {
            EnableSimulatorIfNoHeadset();
            FixSimulatorHeight();
            if (restartAction.WasPressedThisFrame()) Restart();

            switch (CurrentState)
            {
                case State.Calibrating: UpdateCalibration(); break;
                case State.Walking:
                    RunTime += Time.deltaTime;
                    if (calibrateAction.WasPressedThisFrame()) posture.Calibrate();
                    break;
                case State.Finished:
                    if (calibrateAction.WasPressedThisFrame()) NextLevel();
                    break;
                case State.Failed:
                    if (calibrateAction.WasPressedThisFrame()) Restart();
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
                    if (!headset) simulatorOn = true;
                    Debug.Log("[點燈人] " + (headset ? "偵測到頭顯，不啟用 " : "沒偵測到頭顯，啟用 ") + n);
                }
            }
        }

        bool moveRefSet;
        Vector3 moveRef;

        /// <summary>
        /// 開始前：轉身從供桌拿起兩根蠟燭（按住握把鍵），拿著蠟燭一移動（走路或推搖桿）就直接開始判定。
        /// 箭頭會提示手要往上還是往下。
        /// </summary>
        void UpdateCalibration()
        {
            CalibrationHint = "";
            if (!Candle.BothHeld || posture.head == null) { moveRefSet = false; return; }
            Vector3 h = posture.head.position; h.y = 0f;
            if (!moveRefSet) { moveRef = h; moveRefSet = true; return; }
            if ((h - moveRef).magnitude >= startMoveDistance)
            {
                moveRefSet = false;
                posture.Calibrate();
                StartRun();
            }
        }

        void StartRun()
        {
            leftCandle.ResetCandle(false);
            rightCandle.ResetCandle(false);
            RunTime = 0f;
            CurrentState = State.Walking;
            audioSource.PlayOneShot(chimeStart);
            Haptics.PulseBoth(0.3f, 0.12f);
            ShowToast("出發吧，慢慢走");
        }

        /// <summary>蠟燭熄了就判定失敗，跳出「再走一次」。</summary>
        public void OnCandleOut(Candle c)
        {
            audioSource.PlayOneShot(softOut, 0.6f);
            if (CurrentState != State.Walking) return;
            CurrentState = State.Failed;
            FailedCandle = c;
            var w = Wind.Instance;
            bool gust = w != null && w.CurrentPhase == Wind.Phase.Gust && w.WalkingInGust > 0f;
            string side = SidePosture.SideLabel(c.side);
            string why;
            switch (c.OutKind)
            {
                case SidePosture.Kind.Low: why = side + "手放太低了。\n把蠟燭抬到肩膀高度，並一直保持住。"; break;
                case SidePosture.Kind.High: why = side + "手抬太高了。\n蠟燭放在肩膀高度就好，肩膀不要往上聳。"; break;
                case SidePosture.Kind.Uneven: why = "兩手高度不一樣。\n" + side + "手跟另一隻手對齊，兩邊一樣高。"; break;
                case SidePosture.Kind.Shrug: why = side + "肩聳起來了。\n肩膀放鬆往下沉，只用手臂把蠟燭抬住。"; break;
                case SidePosture.Kind.Lean: why = "身體往" + side + "邊歪了。\n重量平均放在兩腳，身體站直。"; break;
                case SidePosture.Kind.Bend: why = "身體往前彎了。\n頭抬起來，眼睛看前方的路。"; break;
                default: why = side + "邊的燭火熄了。\n兩手抬到肩膀高度、左右一樣高，再慢慢走一次。"; break;
            }
            FailReason = c.DroppedOut ? side + "手的蠟燭掉了。\n握把鍵要一直按著，蠟燭才不會掉。"
                : gust ? "起風時還在走，燭火被吹熄了。\n下次看到「起風了」就停下來站穩。"
                : why;
            Haptics.PulseBoth(0.4f, 0.2f);
        }

        /// <summary>成功後前往下一條步道（最後一關回到第一關）。</summary>
        public void NextLevel()
        {
            SceneManager.LoadScene(HasNextLevel ? nextScene : firstScene);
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

        bool movementLocked;
        Vector3 lockedHead;

        /// <summary>
        /// 通關後把頭固定在原地：不管是搖桿、鍵鼠模擬器還是真的在房間裡走，頭一離開就把 XR Origin 移回來。
        /// </summary>
        void LockMovement(bool on)
        {
            movementLocked = on;
            if (on && posture != null && posture.head != null) lockedHead = posture.head.position;
        }

        void LateUpdate()
        {
            if (!movementLocked || origin == null || posture == null || posture.head == null) return;
            Vector3 d = posture.head.position - lockedHead; d.y = 0f;
            if (d.sqrMagnitude < 1e-6f) return;
            var cc = origin.GetComponent<CharacterController>();
            bool ccOn = cc != null && cc.enabled;
            if (ccOn) cc.enabled = false;
            origin.transform.position -= d;
            if (ccOn) cc.enabled = true;
        }

        /// <summary>通關後鎖住搖桿移動和轉向，重來時再打開。</summary>
        void SetLocomotion(bool on)
        {
            foreach (var lp in FindObjectsByType<UnityEngine.XR.Interaction.Toolkit.Locomotion.LocomotionProvider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                lp.enabled = on;
        }

        public void OnReachedGoal()
        {
            if (CurrentState != State.Walking) return;
            CurrentState = State.Finished;
            SetLocomotion(false);
            LockMovement(true);
            audioSource.PlayOneShot(chimeGoal);
            Haptics.PulseBoth(0.4f, 0.3f);
            Score();
            if (goal != null) goal.LightUp(this);
            SpawnResultBlocker();
            SaveSession();
        }

        BoxCollider resultBlocker;

        /// <summary>
        /// 結算頁在玩家正前方：在頁面和玩家之間生成一個碰撞箱，神獸不會走進來卡在結算頁上，
        /// 改坐到結算頁的左右兩邊。
        /// </summary>
        void SpawnResultBlocker()
        {
            if (posture == null || posture.head == null) return;
            Transform head = posture.head;
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.01f) fwd = startPoint != null ? startPoint.forward : Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            float floor = origin != null ? origin.transform.position.y : 0f;
            Vector3 feet = new Vector3(head.position.x, floor, head.position.z);

            var go = new GameObject("ResultBlocker");
            go.layer = 2;   // Ignore Raycast：不擋手把射線點結算頁的按鈕
            go.transform.SetPositionAndRotation(feet + fwd * 1.3f + Vector3.up * 1.25f, Quaternion.LookRotation(fwd, Vector3.up));
            resultBlocker = go.AddComponent<BoxCollider>();
            resultBlocker.isTrigger = true;   // 不推玩家；神獸由 Companion 自己避開
            resultBlocker.size = new Vector3(2.4f, 2.5f, 1.9f);   // 寬 2.4、從玩家面前 0.35 到 2.25 公尺
            Companion.AddBlocker(resultBlocker);

            // 精靈排在結算頁左右兩側，面向玩家
            int i = 0;
            foreach (var st in statues)
            {
                if (st == null || st.spirit == null || !st.spirit.IsAwake) { i++; continue; }
                float sx = i % 2 == 0 ? -1f : 1f;
                float col = i / 2;
                Vector3 p = feet + fwd * (1.3f + col * 0.7f) + right * sx * (1.65f + col * 0.35f);
                st.spirit.GatherAt(p);
                i++;
            }
        }

        void Score()
        {
            Flowers = 0;
            if (StatuesLit >= StatueTotal) Flowers++;
            if (TotalEpisodes <= compensationLimit) Flowers++;
            if (SteadyFlame) Flowers++;
            Feedback = BuildFeedback();
            Progress = CompareWithLast();
        }

        string BuildFeedback()
        {
            var l = leftCandle; var r = rightCandle;
            float total = l.CompSeconds + r.CompSeconds;
            if (total < 1f) return "兩手一路保持在肩膀高度、左右一樣高，身體也站得直直的。";

            Candle worse = l.CompSeconds >= r.CompSeconds ? l : r;
            string side = SidePosture.SideLabel(worse.side);
            string habit;
            float s = worse.ShrugSeconds, ln = worse.LeanSeconds, b = worse.BendSeconds;
            if (s >= ln && s >= b) habit = side + "手容易掉下來或跟另一隻手不一樣高。下次試著把" + side + "手穩穩抬在肩膀高度，肩膀放鬆不要聳。";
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
            RunTime = 0f; moveRefSet = false; Flowers = 0; Feedback = Progress = ""; FailReason = ""; FailedCandle = null;
            CurrentState = State.Calibrating;
            if (resultBlocker != null) { Destroy(resultBlocker.gameObject); resultBlocker = null; }
            foreach (var st in statues) if (st != null && st.spirit != null) st.spirit.Ungather();
            SetLocomotion(true);
            LockMovement(false);
        }

        public void ShowToast(string msg) { Toast = msg; ToastTime = Time.time; }

        public static AudioClip Chime(float[] notes, float gap, float volume = 1f)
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
