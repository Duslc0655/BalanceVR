using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace ForestLantern
{
    /// <summary>
    /// 不拿手把、直接用手玩（Quest 手部追蹤）。
    /// 食指和拇指「快要合起來」= 選擇（東西會亮起來）；「合起來」= 確定（拿起蠟燭／硬幣、按下按鈕）。
    /// 一直捏著 = 一直拿著（跟按住手把扳機一樣），手指打開就放手。
    /// 位置用手掌，姿勢座標跟手把一樣是 XR Origin 的 Camera Offset 底下。
    /// </summary>
    public static class HandTracking
    {
        public enum Pinch { Open, Near, Closed }

        /// <summary>捏合距離（拇指尖到食指尖，公尺）。</summary>
        const float NearDist = 0.045f, CloseDist = 0.018f, ReleaseDist = 0.032f;
        /// <summary>追蹤短暫跟丟時，保持原來的狀態多久（秒），免得蠟燭突然掉下去。</summary>
        const float LostGrace = 0.35f;

        static XRHandSubsystem subsystem;
        static readonly List<XRHandSubsystem> found = new List<XRHandSubsystem>();
        static int frame = -1;
        static readonly bool[] tracked = new bool[2];
        static readonly Pose[] palm = new Pose[2];
        static readonly Vector3[] pinchPoint = new Vector3[2];
        static readonly Pinch[] state = new Pinch[2];
        static readonly bool[] closedThisFrame = new bool[2];
        static readonly float[] lostTime = new float[2];
        static readonly float[] distance = { 1f, 1f };

        /// <summary>這隻手現在是用手部追蹤（沒拿手把）。0 = 左、1 = 右。</summary>
        public static bool Tracked(int side) { Update(); return tracked[side]; }

        /// <summary>任何一隻手正在用手部追蹤。</summary>
        public static bool Any { get { Update(); return tracked[0] || tracked[1]; } }

        public static Pinch State(int side) { Update(); return state[side]; }

        /// <summary>這一格剛捏合（確定）。</summary>
        public static bool ClosedThisFrame(int side) { Update(); return closedThisFrame[side]; }

        /// <summary>手掌姿勢（Camera Offset 座標）。</summary>
        public static bool TryGetPalm(int side, out Vector3 pos, out Quaternion rot)
        {
            Update();
            pos = palm[side].position; rot = palm[side].rotation;
            return tracked[side];
        }

        /// <summary>拇指和食指中間的捏合點（Camera Offset 座標）。</summary>
        public static bool TryGetPinchPoint(int side, out Vector3 pos)
        {
            Update();
            pos = pinchPoint[side];
            return tracked[side];
        }

        static void Update()
        {
            if (frame == Time.frameCount) return;
            frame = Time.frameCount;
            if (subsystem == null || !subsystem.running)
            {
                subsystem = null;
                found.Clear();
                SubsystemManager.GetSubsystems(found);
                foreach (var s in found) if (s.running) { subsystem = s; break; }
            }
            for (int i = 0; i < 2; i++)
            {
                closedThisFrame[i] = false;
                bool ok = false;
                if (subsystem != null)
                {
                    XRHand hand = i == 0 ? subsystem.leftHand : subsystem.rightHand;
                    if (hand.isTracked &&
                        hand.GetJoint(XRHandJointID.Palm).TryGetPose(out Pose p) &&
                        hand.GetJoint(XRHandJointID.ThumbTip).TryGetPose(out Pose thumb) &&
                        hand.GetJoint(XRHandJointID.IndexTip).TryGetPose(out Pose index))
                    {
                        ok = true;
                        palm[i] = p;
                        pinchPoint[i] = (thumb.position + index.position) * 0.5f;
                        distance[i] = Vector3.Distance(thumb.position, index.position);
                    }
                }

                if (!ok)
                {
                    lostTime[i] += Time.unscaledDeltaTime;
                    if (lostTime[i] > LostGrace) { tracked[i] = false; state[i] = Pinch.Open; }
                    continue;
                }
                lostTime[i] = 0f;
                tracked[i] = true;

                float d = distance[i];
                Pinch next;
                if (state[i] == Pinch.Closed) next = d > ReleaseDist ? (d < NearDist ? Pinch.Near : Pinch.Open) : Pinch.Closed;
                else next = d < CloseDist ? Pinch.Closed : d < NearDist ? Pinch.Near : Pinch.Open;
                if (next == Pinch.Closed && state[i] != Pinch.Closed) closedThisFrame[i] = true;
                state[i] = next;
            }
        }
    }
}
