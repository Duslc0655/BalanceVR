using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 玩家的手（用 XR Interaction Toolkit 範例裡的 Quest 手模型，取代手把外觀）。
    /// 沒拿東西時張開、跟著手把；拿著蠟燭時握拳、貼在蠟燭握柄上。
    /// </summary>
    [DefaultExecutionOrder(50)]
    public class CandleHand : MonoBehaviour
    {
        public SidePosture posture;
        public SidePosture.Side side;
        [Header("握蠟燭時（蠟燭座標）")]
        public Vector3 gripLocalPos;
        public Vector3 gripLocalEuler;
        [Header("沒拿東西時（手把座標）")]
        public Vector3 controllerLocalPos;
        public Vector3 controllerLocalEuler;
        [Header("握拳：每節手指額外彎多少度（繞骨頭的 X 軸）")]
        public string[] curlBones = new string[0];
        public float[] curlAngles = new float[0];
        [Tooltip("張開／握拳切換速度")]
        public float poseSpeed = 14f;

        /// <summary>其他東西（例如大廳的硬幣）拿在這隻手上時設 true，手會握起來。</summary>
        public static readonly bool[] ExternalGrip = new bool[2];

        Transform[] bones;
        Quaternion[] openRot;
        float grip;
        Renderer[] renderers;
        bool visible = true;

        void Awake()
        {
            bones = new Transform[curlBones.Length];
            openRot = new Quaternion[curlBones.Length];
            var all = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < curlBones.Length; i++)
                foreach (var t in all)
                    if (t.name == curlBones[i]) { bones[i] = t; openRot[i] = t.localRotation; break; }
            renderers = GetComponentsInChildren<Renderer>(true);
        }

        void LateUpdate()
        {
            if (posture == null) return;
            var candle = Candle.HeldBy(side);
            bool tracked = posture.HandsTracked;
            if (candle != null)
            {
                var ct = candle.transform;
                transform.SetPositionAndRotation(ct.TransformPoint(gripLocalPos), ct.rotation * Quaternion.Euler(gripLocalEuler));
            }
            else if (tracked)
            {
                Quaternion r = posture.HandRot(side);
                transform.SetPositionAndRotation(posture.HandPos(side) + r * controllerLocalPos, r * Quaternion.Euler(controllerLocalEuler));
            }
            bool show = candle != null || tracked;
            if (show != visible)
            {
                visible = show;
                foreach (var rr in renderers) if (rr != null) rr.enabled = show;
            }

            grip = Mathf.MoveTowards(grip, candle != null || ExternalGrip[(int)side] ? 1f : 0f, poseSpeed * Time.deltaTime);
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null)
                    bones[i].localRotation = openRot[i] * Quaternion.Euler(curlAngles[i] * grip, 0f, 0f);
        }
    }
}
