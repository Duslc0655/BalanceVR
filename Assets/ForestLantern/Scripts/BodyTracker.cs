using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// Quest 上半身追蹤（Meta Movement / Inside-Out Body Tracking）。
    /// 讀左右肩胛（scapula）相對胸口的高度，給 SidePosture 判斷聳肩、左右肩不一樣高。
    /// 沒有頭顯、沒權限、裝置不支援或信心度太低時 Valid = false，遊戲自動只用手把高度判定。
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class BodyTracker : MonoBehaviour
    {
        const string Permission = "com.oculus.permission.BODY_TRACKING";
        // OpenXR XR_FB_body_tracking 上半身關節編號
        const int Chest = 5, Neck = 6, LeftShoulder = 8, LeftScapula = 9, RightShoulder = 13, RightScapula = 14;

        static BodyTracker instance;
        public static BodyTracker Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = FindAnyObjectByType<BodyTracker>();
                    if (instance == null) instance = new GameObject("BodyTracker").AddComponent<BodyTracker>();
                }
                return instance;
            }
        }

        [Tooltip("信心度低於這個值就不採用（改用手把判定）")]
        public float minConfidence = 0.5f;

        /// <summary>這一幀有可信的上半身資料。</summary>
        public bool Valid { get; private set; }
        /// <summary>左／右肩相對胸口的高度（公尺，追蹤空間）。</summary>
        public float LeftShoulderLift { get; private set; }
        public float RightShoulderLift { get; private set; }
        public float Confidence { get; private set; }
        public string Status { get; private set; } = "未啟動";

        bool started;
        float retryTimer;
        OVRPlugin.BodyState state;

        void Awake()
        {
            if (instance != null && instance != this) { Destroy(this); return; }
            instance = this;
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            if (started) { try { OVRPlugin.StopBodyTracking(); } catch { } }
        }

        bool HasPermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(Permission))
            {
                if (retryTimer <= 0f)
                {
                    UnityEngine.Android.Permission.RequestUserPermission(Permission);
                    retryTimer = 5f;
                }
                Status = "等待上半身追蹤權限";
                return false;
            }
#endif
            return true;
        }

        void TryStart()
        {
            if (!SidePosture.HeadsetActive) { Status = "沒有頭顯"; return; }
            if (!HasPermission()) return;
            if (retryTimer > 0f) return;
            retryTimer = 3f;
            try
            {
                if (!OVRPlugin.bodyTrackingSupported) { Status = "這台裝置不支援上半身追蹤"; return; }
                started = OVRPlugin.StartBodyTracking2(OVRPlugin.BodyJointSet.UpperBody);
                if (started) OVRPlugin.RequestBodyTrackingFidelity(OVRPlugin.BodyTrackingFidelity2.High);
                Status = started ? "上半身追蹤中" : "上半身追蹤啟動失敗";
            }
            catch (System.Exception e)
            {
                Status = "上半身追蹤無法使用：" + e.GetType().Name;
                retryTimer = 30f;
            }
        }

        void Update()
        {
            Valid = false;
            if (retryTimer > 0f) retryTimer -= Time.unscaledDeltaTime;
            if (!started) { TryStart(); if (!started) return; }

            try
            {
                if (!OVRPlugin.GetBodyState4(OVRPlugin.Step.Render, OVRPlugin.BodyJointSet.UpperBody, ref state)) return;
            }
            catch { return; }

            var j = state.JointLocations;
            Confidence = state.Confidence;
            if (j == null || j.Length <= RightScapula || state.Confidence < minConfidence) return;
            if (!Ok(j[Chest]) || !Ok(j[LeftScapula]) || !Ok(j[RightScapula])) return;

            float chest = Y(j[Chest]);
            // 肩胛和鎖骨起點一起看，取平均比較不抖
            LeftShoulderLift = (Y(j[LeftScapula]) + Y(j[LeftShoulder])) * 0.5f - chest;
            RightShoulderLift = (Y(j[RightScapula]) + Y(j[RightShoulder])) * 0.5f - chest;
            Valid = true;
        }

        static bool Ok(OVRPlugin.BodyJointLocation l) =>
            (l.LocationFlags & OVRPlugin.SpaceLocationFlags.PositionValid) != 0;

        static float Y(OVRPlugin.BodyJointLocation l) => l.Pose.ToOVRPose().position.y;
    }
}
