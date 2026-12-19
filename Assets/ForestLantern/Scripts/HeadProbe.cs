using UnityEngine;

namespace ForestLantern
{
    /// <summary>掛在頭顯攝影機底下的小球，讓終點區域認得玩家。</summary>
    [RequireComponent(typeof(SphereCollider))]
    public class HeadProbe : MonoBehaviour
    {
        void Awake()
        {
            var rb = GetComponent<Rigidbody>();
            if (rb == null) rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            GetComponent<SphereCollider>().isTrigger = true;
        }
    }
}
