using UnityEngine;

namespace GravitySmuggler
{
    /// <summary>雷射光束。碰到玩家（頭、身體、托盤）就觸發警報。</summary>
    public class Laser : MonoBehaviour
    {
        public enum Motion { Static, Slide, Sweep, Pulse }
        public Motion motion = Motion.Static;

        [Tooltip("Slide：沿這個方向來回（世界座標）")]
        public Vector3 slideAxis = Vector3.up;
        public float slideDistance = 0.6f;
        [Tooltip("Sweep：繞這個軸來回轉")]
        public Vector3 sweepAxis = Vector3.forward;
        public float sweepAngle = 35f;
        public float speed = 0.5f;
        public float phase;
        [Tooltip("Pulse：開關週期（秒）")]
        public float pulseOn = 1.6f, pulseOff = 1.2f;
        [Tooltip("> 0 時，高度 = 玩家校正時的頭高 × 這個比例（讓不同身高、坐姿都適用）")]
        public float heightRatio;

        Vector3 startPos;
        Quaternion startRot;
        Renderer rend;
        Collider col;

        void Start()
        {
            startPos = transform.position;
            startRot = transform.rotation;
            rend = GetComponent<Renderer>();
            col = GetComponent<Collider>();
            if (col != null) col.isTrigger = true;
        }

        /// <summary>校正後依玩家頭高重新擺放雷射高度。</summary>
        public void ApplyPlayerHeight(float floorY, float headHeight)
        {
            if (heightRatio <= 0f) return;
            Vector3 p = startPos;
            p.y = floorY + headHeight * heightRatio;
            startPos = p;
            transform.position = p;
        }

        void Update()
        {
            float t = Time.time * speed + phase;
            switch (motion)
            {
                case Motion.Slide:
                    transform.position = startPos + slideAxis.normalized * Mathf.Sin(t * Mathf.PI * 2f) * slideDistance;
                    break;
                case Motion.Sweep:
                    transform.rotation = Quaternion.AngleAxis(Mathf.Sin(t * Mathf.PI * 2f) * sweepAngle, sweepAxis) * startRot;
                    break;
                case Motion.Pulse:
                    float cycle = pulseOn + pulseOff;
                    bool on = Mathf.Repeat(Time.time + phase, cycle) < pulseOn;
                    if (rend != null) rend.enabled = on;
                    if (col != null) col.enabled = on;
                    break;
            }
        }

        void OnTriggerEnter(Collider other) => Hit(other);
        void OnTriggerStay(Collider other) => Hit(other);

        void Hit(Collider other)
        {
            var probe = other.GetComponent<PlayerProbe>();
            if (probe == null || GameManager.Instance == null) return;
            string part = probe.part == PlayerProbe.Part.Tray ? "托盤" : probe.part == PlayerProbe.Part.Head ? "頭" : "身體";
            GameManager.Instance.TriggerAlarm("碰到雷射（" + part + "）");
        }
    }
}
