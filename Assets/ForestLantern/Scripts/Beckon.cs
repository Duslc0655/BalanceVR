using UnityEngine;

namespace ForestLantern
{
    /// <summary>招財貓招手：繞自己的 X 軸前後擺。</summary>
    public class Beckon : MonoBehaviour
    {
        public float angle = 28f;
        public float speed = 2.4f;
        Quaternion home;

        void Start() => home = transform.localRotation;

        void Update()
        {
            float t = Mathf.Sin(Time.time * speed);
            transform.localRotation = home * Quaternion.Euler(Mathf.Max(0f, t) * angle, 0f, 0f);
        }
    }
}
