using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace ForestLantern
{
    /// <summary>
    /// 遊戲內建的兩套中文字型（字型檔放在 Resources/Fonts，跟著 APK 一起打包，Quest 上也不會缺字）：
    ///   Story：霞鶩文楷 TC（手寫楷書）→ 石板、大石頭這些「刻在石頭上」的字
    ///   Ui   ：jf open 粉圓（圓體）→ 結算頁、按鈕、起風提示
    /// 兩套都是 SIL Open Font License，可免費商用。執行時建立 TextMeshPro 的動態 SDF 字型，任何距離都清楚。
    /// </summary>
    public static class ForestFonts
    {
        static TMP_FontAsset story, ui;

        public static TMP_FontAsset Story
        {
            get
            {
                if (story == null) { story = Make("Fonts/WenKaiTC", "WenKaiTC SDF"); Link(); }
                return story;
            }
        }

        public static TMP_FontAsset Ui
        {
            get
            {
                if (ui == null) { ui = Make("Fonts/Huninn", "Huninn SDF"); Link(); }
                return ui;
            }
        }

        static TMP_FontAsset Make(string path, string name)
        {
            var font = Resources.Load<Font>(path);
            if (font == null)
            {
                Debug.LogWarning("[點燈人] 找不到字型 " + path + "，改用 TextMeshPro 預設字型");
                return TMP_Settings.defaultFontAsset;
            }
            var fa = TMP_FontAsset.CreateFontAsset(font, 72, 8, GlyphRenderMode.SDFAA, 2048, 2048, AtlasPopulationMode.Dynamic, true);
            if (fa == null) return TMP_Settings.defaultFontAsset;
            fa.name = name;
            return fa;
        }

        /// <summary>兩套字互相當備援字型（其中一套缺的字會用另一套補上）。</summary>
        static void Link()
        {
            if (story == null || ui == null || story == ui) return;
            if (story.fallbackFontAssetTable == null) story.fallbackFontAssetTable = new System.Collections.Generic.List<TMP_FontAsset>();
            if (ui.fallbackFontAssetTable == null) ui.fallbackFontAssetTable = new System.Collections.Generic.List<TMP_FontAsset>();
            if (!story.fallbackFontAssetTable.Contains(ui)) story.fallbackFontAssetTable.Add(ui);
            if (!ui.fallbackFontAssetTable.Contains(story)) ui.fallbackFontAssetTable.Add(story);
        }

        /// <summary>套用字型，可選描邊（夜裡在石頭或亮背景上比較好讀）。</summary>
        public static void Apply(TMP_Text t, TMP_FontAsset font, float outline = 0f, Color? outlineColor = null)
        {
            if (t == null || font == null) return;
            t.font = font;
            t.fontSharedMaterial = font.material;
            if (outline > 0f)
            {
                t.outlineWidth = outline;
                t.outlineColor = outlineColor ?? new Color(0f, 0f, 0f, 0.6f);
            }
        }
    }
}
