using UnityEngine;

namespace GravitySmuggler
{
    /// <summary>起點 / 檢查點 / 終點區域。</summary>
    [RequireComponent(typeof(BoxCollider))]
    public class Zone : MonoBehaviour
    {
        public enum Kind { Start, Checkpoint, Goal }
        public Kind kind;
        public Transform respawnPoint;

        void Awake() => GetComponent<BoxCollider>().isTrigger = true;

        void OnTriggerEnter(Collider other)
        {
            var probe = other.GetComponent<PlayerProbe>();
            if (probe == null || probe.part != PlayerProbe.Part.Head || GameManager.Instance == null) return;
            GameManager.Instance.OnZoneEntered(this);
        }
    }
}
