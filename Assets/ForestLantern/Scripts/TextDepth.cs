using System.Collections.Generic;
using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 讓 TextMesh 的字跟場景物件一樣有前後遮擋（內建字型材質會永遠畫在最上面，字會跑到手上）。
    /// 材質放在 Resources/TextOccluded，打包時 shader 才會一起進 APK。
    /// </summary>
    public static class TextDepth
    {
        static Material template;
        static readonly Dictionary<Font, Material> cache = new Dictionary<Font, Material>();
        static bool hooked;

        public static Material For(Font font)
        {
            if (font == null) return null;
            if (cache.TryGetValue(font, out var m) && m != null) return m;
            if (template == null) template = Resources.Load<Material>("TextOccluded");
            if (template == null) return font.material;
            m = new Material(template) { name = "TextOccluded_" + font.name, mainTexture = font.material.mainTexture };
            cache[font] = m;
            if (!hooked)
            {
                hooked = true;
                // 動態字型加入新字時會換一張貼圖，跟著更新
                Font.textureRebuilt += f => { if (cache.TryGetValue(f, out var mm) && mm != null) mm.mainTexture = f.material.mainTexture; };
            }
            return m;
        }

        public static void Apply(TextMesh tm, Font font)
        {
            if (tm == null || font == null) return;
            tm.font = font;
            tm.GetComponent<MeshRenderer>().sharedMaterial = For(font);
        }
    }
}
