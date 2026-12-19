using UnityEngine;

namespace ForestLantern
{
    /// <summary>終點區域：頭進入就算抵達。</summary>
    [RequireComponent(typeof(BoxCollider))]
    public class GoalZone : MonoBehaviour
    {
        void Awake() => GetComponent<BoxCollider>().isTrigger = true;

        void OnTriggerEnter(Collider other)
        {
            if (other.GetComponent<HeadProbe>() != null && LanternGame.Instance != null)
                LanternGame.Instance.OnReachedGoal();
        }
    }
}
