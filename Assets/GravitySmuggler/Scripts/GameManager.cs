using System.Collections.Generic;
using System.IO;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GravitySmuggler
{
    /// <summary>
    /// 關卡流程：校正 → 潛行 → 警報（回到檢查點）→ 抵達終點。
    /// 也記錄每種代償出現的秒數，方便治療師看進步。
    /// </summary>
    public class GameManager : MonoBehaviour
    {
        public enum State { WaitingCalibration, Running, Alarm, Finished }
        public static GameManager Instance { get; private set; }

        public PostureMonitor posture;
        public TrayLiquid tray;
        public XROrigin origin;
        public Transform startPoint;

        [Header("警報效果")]
        public List<Light> alarmLights = new List<Light>();
        public Light ambientLight;
        public float alarmDuration = 1.6f;
        public float graceAfterRespawn = 1.5f;

        [Header("校正")]
        [Tooltip("站在起點保持姿勢不動幾秒自動校正（0 = 只用按鈕）")]
        public float autoCalibrateHold = 3f;
        [Tooltip("強制用地板當追蹤原點（雷射高度依頭離地高度擺放，Quest Link 預設可能是眼睛高度）")]
        public bool forceFloorOrigin = true;

        public State CurrentState { get; private set; } = State.WaitingCalibration;
        public int AlarmCount { get; private set; }
        public float RunTime { get; private set; }
        public string LastAlarmReason { get; private set; } = "";
        public float CleanRatio => RunTime > 0f ? 1f - Mathf.Clamp01(compTime / RunTime) : 1f;
        public float CalibrationProgress => autoCalibrateHold > 0f ? Mathf.Clamp01(stillTimer / autoCalibrateHold) : 0f;
        /// <summary>還不能自動校正的原因（空字串 = 姿勢 OK，正在倒數）。</summary>
        public string CalibrationHint { get; private set; } = "";
        public readonly Dictionary<PostureMonitor.Compensation, float> CompSeconds = new Dictionary<PostureMonitor.Compensation, float>();

        Transform respawn;
        float alarmTimer, graceTimer, compTime, stillTimer;
        Vector3 lastHeadPos, lastMid;
        AudioSource audioSource;
        AudioClip alarmClip, okClip;
        InputAction calibrateAction, restartAction;
        Color ambientBase;

        void Awake()
        {
            Instance = this;
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            alarmClip = MakeTone(new[] { 880f, 660f, 880f, 660f }, 0.12f);
            okClip = MakeTone(new[] { 523f, 659f, 784f }, 0.1f);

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

        void Start()
        {
            respawn = startPoint;
            if (ambientLight != null) ambientBase = ambientLight.color;
            SetAlarmLights(false);
            foreach (PostureMonitor.Compensation c in System.Enum.GetValues(typeof(PostureMonitor.Compensation)))
                CompSeconds[c] = 0f;
        }

        bool simulatorChecked;
        float simulatorWait;
        [Tooltip("進入 Play 後最多等幾秒確認有沒有頭顯，沒有才啟用 XR 模擬器")]
        public float headsetDetectTimeout = 1.5f;

        /// <summary>
        /// XR 模擬器在場景裡預設是關的，這裡決定要不要打開：
        /// 有頭顯（Quest Link）就保持關閉，不然它一啟動就會把真的頭顯從 Input System 移除，畫面不跟頭轉、高度掉到地上。
        /// 編輯器按 Play 時 OpenXR 要幾幀才會啟動，所以等到偵測到頭顯、或逾時都沒有頭顯，才決定。
        /// 用型別名稱比對，不直接依賴 XRI 模擬器的 API。
        /// </summary>
        void DisableSimulatorIfHeadset()
        {
            if (simulatorChecked) return;
            bool headset = PostureMonitor.HeadsetActive;
            simulatorWait += Time.unscaledDeltaTime;
            if (!headset && simulatorWait < headsetDetectTimeout) return;
            simulatorChecked = true;
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string n = mb.GetType().Name;
                if (n == "XRInteractionSimulator" || n == "XRDeviceSimulator")
                {
                    if (mb.gameObject.activeSelf != !headset) mb.gameObject.SetActive(!headset);
                    Debug.Log("[重力走私客] " + (headset ? "偵測到頭顯，不啟用 " : "沒偵測到頭顯，啟用 ") + n);
                }
            }
        }

        void Update()
        {
            DisableSimulatorIfHeadset();
            if (restartAction.WasPressedThisFrame()) Restart();

            switch (CurrentState)
            {
                case State.WaitingCalibration: UpdateCalibration(); break;
                case State.Running: UpdateRunning(); break;
                case State.Alarm: UpdateAlarm(); break;
            }
        }

        void UpdateCalibration()
        {
            bool pressed = calibrateAction.WasPressedThisFrame();
            // 戴頭顯時，自動校正要等姿勢擺好（手把追蹤到、兩手等高、頭擺正）；按鈕校正不檢查，讓治療師可以強制校正
            bool ready = true;
            string hint = "";
            if (PostureMonitor.HeadsetActive) ready = posture.ReadyToCalibrate(out hint);
            CalibrationHint = hint;
            if (posture.head != null && autoCalibrateHold > 0f)
            {
                float dt = Mathf.Max(Time.deltaTime, 1e-4f);
                float moved = (posture.head.position - lastHeadPos).magnitude / dt;
                lastHeadPos = posture.head.position;
                if (posture.HandsLive)
                {
                    Vector3 mid = (posture.LeftPos + posture.RightPos) * 0.5f;
                    moved = Mathf.Max(moved, (mid - lastMid).magnitude / dt);
                    lastMid = mid;
                }
                stillTimer = ready && moved < 0.08f ? stillTimer + Time.deltaTime : 0f;
            }
            if (pressed || (autoCalibrateHold > 0f && stillTimer >= autoCalibrateHold))
            {
                if (posture.Calibrate())
                {
                    stillTimer = 0f;
                    float floorY = origin != null ? origin.transform.position.y : 0f;
                    float headH = posture.head.position.y - floorY;
                    foreach (var laser in FindObjectsByType<Laser>(FindObjectsSortMode.None))
                        laser.ApplyPlayerHeight(floorY, headH);
                    tray.ResetLiquid();
                    graceTimer = graceAfterRespawn;
                    CurrentState = State.Running;
                    audioSource.PlayOneShot(okClip);
                    Haptics.Pulse(0.4f, 0.15f);
                }
            }
        }

        void UpdateRunning()
        {
            RunTime += Time.deltaTime;
            if (graceTimer > 0f) graceTimer -= Time.deltaTime;
            if (posture.CompensationLevel > 0f)
            {
                compTime += Time.deltaTime;
                CompSeconds[posture.Dominant] += Time.deltaTime;
            }
            if (calibrateAction.WasPressedThisFrame()) posture.Calibrate();
        }

        void UpdateAlarm()
        {
            alarmTimer -= Time.deltaTime;
            float blink = Mathf.PingPong(Time.time * 6f, 1f);
            foreach (var l in alarmLights) if (l != null) l.intensity = Mathf.Lerp(0.5f, 6f, blink);
            if (alarmTimer <= 0f)
            {
                SetAlarmLights(false);
                Respawn();
                graceTimer = graceAfterRespawn;
                CurrentState = State.Running;
            }
        }

        public void TriggerAlarm(string reason)
        {
            if (CurrentState != State.Running || graceTimer > 0f) return;
            AlarmCount++;
            LastAlarmReason = reason;
            CurrentState = State.Alarm;
            alarmTimer = alarmDuration;
            SetAlarmLights(true);
            audioSource.PlayOneShot(alarmClip);
            Haptics.Pulse(1f, 0.5f);
            Debug.Log($"[重力走私客] 警報 #{AlarmCount}：{reason}");
        }

        public void OnZoneEntered(Zone zone)
        {
            if (CurrentState != State.Running) return;
            if (zone.kind == Zone.Kind.Checkpoint)
            {
                if (respawn != zone.respawnPoint) audioSource.PlayOneShot(okClip);
                respawn = zone.respawnPoint != null ? zone.respawnPoint : zone.transform;
            }
            else if (zone.kind == Zone.Kind.Goal)
            {
                CurrentState = State.Finished;
                audioSource.PlayOneShot(okClip);
                SaveSession();
            }
        }

        public void Restart()
        {
            SetAlarmLights(false);
            respawn = startPoint;
            Respawn();
            AlarmCount = 0; RunTime = 0f; compTime = 0f; stillTimer = 0f;
            var keys = new List<PostureMonitor.Compensation>(CompSeconds.Keys);
            foreach (var k in keys) CompSeconds[k] = 0f;
            CurrentState = State.WaitingCalibration;
        }

        void Respawn()
        {
            if (origin != null && respawn != null)
            {
                // CharacterController 開著時直接改位置會被蓋回去
                var cc = origin.GetComponent<CharacterController>();
                bool ccOn = cc != null && cc.enabled;
                if (ccOn) cc.enabled = false;
                Vector3 target = respawn.position + Vector3.up * (posture.head != null ? posture.head.position.y - origin.transform.position.y : 1.6f);
                origin.MoveCameraToWorldLocation(target);
                Vector3 camFwd = Vector3.ProjectOnPlane(origin.Camera.transform.forward, Vector3.up);
                float yaw = Vector3.SignedAngle(camFwd, respawn.forward, Vector3.up);
                origin.RotateAroundCameraUsingOriginUp(yaw);
                if (ccOn) cc.enabled = true;
            }
            tray.ResetLiquid();
        }

        void SetAlarmLights(bool on)
        {
            foreach (var l in alarmLights) if (l != null) { l.enabled = on; l.intensity = on ? 4f : 0f; }
            if (ambientLight != null) ambientLight.color = on ? new Color(1f, 0.35f, 0.3f) : ambientBase;
        }

        void SaveSession()
        {
            try
            {
                string path = Path.Combine(Application.persistentDataPath, "gravity_smuggler_sessions.csv");
                bool header = !File.Exists(path);
                using (var w = new StreamWriter(path, true))
                {
                    if (header) w.WriteLine("time,run_seconds,alarms,clean_ratio,shrug_s,shoulder_hike_s,lateral_lean_s,forward_bend_s");
                    w.WriteLine(string.Join(",",
                        System.DateTime.Now.ToString("s"), RunTime.ToString("F1"), AlarmCount, CleanRatio.ToString("F3"),
                        CompSeconds[PostureMonitor.Compensation.Shrug].ToString("F1"),
                        CompSeconds[PostureMonitor.Compensation.ShoulderHike].ToString("F1"),
                        CompSeconds[PostureMonitor.Compensation.LateralLean].ToString("F1"),
                        CompSeconds[PostureMonitor.Compensation.ForwardBend].ToString("F1")));
                }
                Debug.Log("[重力走私客] 紀錄已存到 " + path);
            }
            catch (System.Exception e) { Debug.LogWarning("[重力走私客] 無法存紀錄：" + e.Message); }
        }

        static AudioClip MakeTone(float[] notes, float noteLen)
        {
            int rate = 44100;
            int per = (int)(rate * noteLen);
            var data = new float[per * notes.Length];
            for (int n = 0; n < notes.Length; n++)
                for (int i = 0; i < per; i++)
                {
                    float env = Mathf.Min(1f, i / 300f) * Mathf.Min(1f, (per - i) / 600f);
                    data[n * per + i] = Mathf.Sign(Mathf.Sin(2f * Mathf.PI * notes[n] * i / rate)) * 0.25f * env;
                }
            var clip = AudioClip.Create("tone", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
