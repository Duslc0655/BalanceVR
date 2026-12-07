using System.Collections.Generic;
using UnityEngine.XR;

namespace GravitySmuggler
{
    /// <summary>手把震動（Quest 3S 的 Touch Plus 手把透過 OpenXR 支援）。沒有手把時什麼都不做。</summary>
    public static class Haptics
    {
        static readonly List<InputDevice> devices = new List<InputDevice>();

        public static void Pulse(float amplitude, float seconds) => Pulse(XRNode.LeftHand, amplitude, seconds, true);

        public static void Pulse(XRNode node, float amplitude, float seconds, bool bothHands = false)
        {
            if (bothHands)
            {
                Send(XRNode.LeftHand, amplitude, seconds);
                Send(XRNode.RightHand, amplitude, seconds);
            }
            else Send(node, amplitude, seconds);
        }

        static void Send(XRNode node, float amplitude, float seconds)
        {
            devices.Clear();
            InputDevices.GetDevicesAtXRNode(node, devices);
            foreach (var d in devices)
            {
                if (d.isValid && d.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
                    d.SendHapticImpulse(0u, UnityEngine.Mathf.Clamp01(amplitude), seconds);
            }
        }
    }
}
