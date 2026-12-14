using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace GravitySmuggler.EditorTools
{
    /// <summary>
    /// Blender ↔ Unity 連結：
    /// 1. 選單「重力走私客 > Blender > 從 Blender 匯出並更新關卡」：在背景開 Blender，跑 Blender/export_to_unity.py，
    ///    把 GravitySmuggler_Levels.blend 裡每一關匯出成 FBX，再重建 Unity 的關卡場景。
    /// 2. 選單「重力走私客 > Blender > 在 Blender 開啟關卡檔」。
    /// 3. Models 資料夾裡的 FBX 一律用同一套匯入設定（見 BlenderModelPostprocessor）。
    /// Blender 也可以自己跑 export_to_unity.py，Unity 切回前景時會自動重新匯入 FBX。
    /// </summary>
    public static class BlenderBridge
    {
        public const string BlendFile = "Blender/GravitySmuggler_Levels.blend";
        public const string ExportScript = "Blender/export_to_unity.py";
        const string PrefKey = "GravitySmuggler.BlenderPath";

        static readonly string[] Candidates =
        {
            @"C:\Program Files (x86)\Steam\steamapps\common\Blender\blender.exe",
            @"C:\Program Files\Steam\steamapps\common\Blender\blender.exe",
        };

        static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

        public static string FindBlender()
        {
            string saved = EditorPrefs.GetString(PrefKey, "");
            if (File.Exists(saved)) return saved;
            foreach (var c in Candidates) if (File.Exists(c)) return c;
            // Program Files\Blender Foundation\Blender x.y：取版本最新的
            string bf = @"C:\Program Files\Blender Foundation";
            if (Directory.Exists(bf))
            {
                var dirs = Directory.GetDirectories(bf);
                Array.Sort(dirs, (a, b) => string.CompareOrdinal(b, a));
                foreach (var d in dirs)
                    if (File.Exists(Path.Combine(d, "blender.exe"))) return Path.Combine(d, "blender.exe");
            }
            return null;
        }

        [MenuItem("重力走私客/Blender/設定 Blender 路徑…", priority = 120)]
        static void PickBlender()
        {
            string p = EditorUtility.OpenFilePanel("選擇 blender.exe", Path.GetDirectoryName(FindBlender() ?? @"C:\Program Files"), "exe");
            if (!string.IsNullOrEmpty(p)) EditorPrefs.SetString(PrefKey, p);
        }

        [MenuItem("重力走私客/Blender/在 Blender 開啟關卡檔", priority = 101)]
        static void OpenInBlender()
        {
            string exe = FindBlender();
            if (exe == null) { PickBlender(); exe = FindBlender(); if (exe == null) return; }
            Process.Start(new ProcessStartInfo(exe, Quote(Path.Combine(ProjectRoot, BlendFile))) { UseShellExecute = false });
        }

        [MenuItem("重力走私客/Blender/從 Blender 匯出並更新關卡", priority = 100)]
        public static void ExportAndRebuild()
        {
            if (!ExportFromBlender()) return;
            LevelSceneBuilder.BuildAllLevels();
            EditorUtility.DisplayDialog("重力走私客", "已從 Blender 匯出 FBX，並重建三個關卡場景。\n（Blender 開著的話，匯出的是最後存檔的版本）", "好");
        }

        /// <summary>在背景執行 Blender 匯出 FBX。成功回傳 true。</summary>
        public static bool ExportFromBlender()
        {
            string exe = FindBlender();
            if (exe == null)
            {
                EditorUtility.DisplayDialog("重力走私客", "找不到 blender.exe，請先用「設定 Blender 路徑…」選擇。", "好");
                return false;
            }
            var psi = new ProcessStartInfo(exe,
                "-b " + Quote(Path.Combine(ProjectRoot, BlendFile)) + " -P " + Quote(Path.Combine(ProjectRoot, ExportScript)))
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            try
            {
                EditorUtility.DisplayProgressBar("重力走私客", "Blender 匯出 FBX 中…", 0.3f);
                using (var p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit(120000);
                    bool ok = p.ExitCode == 0 && stdout.Contains("[GravitySmuggler export]");
                    if (ok) Debug.Log("[重力走私客] Blender 匯出完成\n" + stdout);
                    else Debug.LogError("[重力走私客] Blender 匯出失敗（exit " + p.ExitCode + "）\n" + stdout + "\n" + stderr);
                    if (!ok) return false;
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            return true;
        }

        static string Quote(string s) => "\"" + s + "\"";
    }

    /// <summary>Assets/GravitySmuggler/Models 裡的 Blender FBX 統一匯入設定。</summary>
    public class BlenderModelPostprocessor : AssetPostprocessor
    {
        public const string ModelDir = "Assets/GravitySmuggler/Models/";

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(ModelDir)) return;
            var mi = (ModelImporter)assetImporter;
            mi.globalScale = 1f;
            mi.useFileScale = true;           // Blender 匯出時已套用 FBX_SCALE_ALL，1 單位 = 1 m
            mi.bakeAxisConversion = false;    // 軸向已在 Blender 端換好（-Z forward, Y up, bake）
            mi.importCameras = false;
            mi.importLights = false;
            mi.importVisibility = true;
            mi.importAnimation = false;
            mi.animationType = ModelImporterAnimationType.None;
            mi.addCollider = false;           // 碰撞體由 LevelSceneBuilder 依物件名稱加
            mi.isReadable = true;             // MeshCollider 在 Android 需要可讀的網格
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
        }

        /// <summary>Blender 的透明（玻璃）與發光材質在 URP 要另外打開。</summary>
        void OnPostprocessMaterial(Material m)
        {
            if (!assetPath.StartsWith(ModelDir)) return;
            if (m.shader == null || !m.shader.name.StartsWith("Universal Render Pipeline")) return;
            string n = m.name.ToLowerInvariant();
            if (n.Contains("glass"))
            {
                Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
                c.a = n.Contains("lab") ? 0.25f : 0.2f;
                m.SetColor("_BaseColor", c);
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                m.SetShaderPassEnabled("ShadowCaster", false);
            }
            if (m.HasProperty("_EmissionColor"))
            {
                Color e = m.GetColor("_EmissionColor");
                if (e.maxColorComponent > 0.01f)
                {
                    m.EnableKeyword("_EMISSION");
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                }
            }
        }
    }
}
