using System.Collections.Generic;
using UnityEngine.XR;

namespace ForestLantern
{
    /// <summary>手把震動（Quest 3S Touch Plus 透過 OpenXR）。沒有手把時什麼都不做。</summary>
    public static class Haptics
    {
        static readonly List<InputDevice> devices = new List<InputDevice>();

        public static void Pulse(XRNode node, float amplitude, float seconds)
        {
            devices.Clear();
            InputDevices.GetDevicesAtXRNode(node, devices);
            foreach (var d in devices)
                if (d.isValid && d.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
                    d.SendHapticImpulse(0u, UnityEngine.Mathf.Clamp01(amplitude), seconds);
        }

        public static void PulseBoth(float amplitude, float seconds)
        {
            Pulse(XRNode.LeftHand, amplitude, seconds);
            Pulse(XRNode.RightHand, amplitude, seconds);
        }
    }
}
