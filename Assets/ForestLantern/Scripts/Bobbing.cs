using UnityEngine;

namespace ForestLantern
{
    /// <summary>讓燈籠裡的火、漂浮的光點輕輕搖動，場景比較有生命感。</summary>
    public class Bobbing : MonoBehaviour
    {
        public float height = 0.05f;
        public float speed = 1f;
        public Light flickerLight;
        public float flickerAmount = 0.1f;

        Vector3 home;
        float seed, baseIntensity;

        void Start()
        {
            home = transform.localPosition;
            seed = Random.value * 10f;
            if (flickerLight != null) baseIntensity = flickerLight.intensity;
        }

        void Update()
        {
            if (height > 0f) transform.localPosition = home + Vector3.up * Mathf.Sin((Time.time + seed) * speed) * height;
            if (flickerLight != null)
                flickerLight.intensity = baseIntensity * (1f + (Mathf.PerlinNoise(Time.time * 3f, seed) - 0.5f) * 2f * flickerAmount);
        }
    }
}
