using UnityEngine;

namespace GravitySmuggler
{
    /// <summary>掛在頭、身體、托盤的碰撞體上，雷射和區域靠它辨認玩家。</summary>
    [RequireComponent(typeof(Collider))]
    public class PlayerProbe : MonoBehaviour
    {
        public enum Part { Head, Body, Tray }
        public Part part;

        [Tooltip("身體膠囊：跟著頭的水平位置，高度從地面算到頭下方")]
        public Transform followHead;
        public Transform floorReference;

        void Awake()
        {
            var rb = GetComponent<Rigidbody>();
            if (rb == null) rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            GetComponent<Collider>().isTrigger = true;
        }

        void LateUpdate()
        {
            if (part != Part.Body || followHead == null) return;
            var cap = GetComponent<CapsuleCollider>();
            float floorY = floorReference != null ? floorReference.position.y : 0f;
            float top = followHead.position.y - 0.25f;
            float bottom = floorY + 0.35f;
            float h = Mathf.Max(0.2f, top - bottom);
            transform.position = new Vector3(followHead.position.x, bottom + h * 0.5f, followHead.position.z);
            transform.rotation = Quaternion.identity;
            if (cap != null) { cap.height = h; cap.center = Vector3.zero; }
        }
    }
}
