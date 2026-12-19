using UnityEngine;

namespace ForestLantern
{
    /// <summary>投錢箱上方的投入口（觸發區）。</summary>
    [RequireComponent(typeof(BoxCollider))]
    public class OfferingBox : MonoBehaviour
    {
        void Awake() => GetComponent<BoxCollider>().isTrigger = true;
    }
}
