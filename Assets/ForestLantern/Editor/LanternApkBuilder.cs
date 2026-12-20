using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ForestLantern.EditorTools
{
    /// <summary>
    /// 選單「打包APK > 打包 Quest APK」：只打包點燈人的開始大廳和三關，輸出到桌面的 DianDengRen.apk。
    /// 打包時暫時把 App 名稱設成「點燈人」、套件 ID 設成固定的 com.umian.diandengren（之後更新才能直接覆蓋安裝），
    /// 打包完還原專案原本的設定，不影響同一個專案裡的其他遊戲。每次打包版本號自動 +1。
    /// </summary>
    public static class LanternApkBuilder
    {
        public const string AppName = "點燈人";
        public const string PackageId = "com.umian.diandengren";
        const string VersionKey = "DianDengRen.VersionCode";

        static readonly string[] Scenes =
        {
            ForestLevelBuilder.LobbyPath,      // 第一個場景＝開機看到的：開始大廳
            ForestLevelBuilder.Level1Path,
            ForestLevelBuilder.Level2Path,
            ForestLevelBuilder.Level3Path,
        };

        public static string OutputPath =>
            Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory), "DianDengRen.apk");

        [MenuItem("打包APK/打包 Quest APK", priority = 0)]
        static void Menu()
        {
            string result = Build();
            EditorUtility.DisplayDialog(AppName, result, "好");
        }

        /// <summary>回傳結果說明（成功時含檔案路徑）。</summary>
        public static string Build()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                return "這台電腦的 Unity 還沒安裝 Android Build Support。請在 Unity Hub 的 Installs 裡，替 6000.3.7f1 加裝 Android Build Support（含 OpenJDK、Android SDK & NDK）後再試。";

            foreach (var s in Scenes)
                if (!File.Exists(s)) return "找不到場景 " + s + "，場景檔可能沒有 Pull 下來。";

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android &&
                !EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
                return "切換到 Android 平台失敗，請看 Console 的錯誤訊息。";

            var android = NamedBuildTarget.Android;
            string oldName = PlayerSettings.productName;
            string oldId = PlayerSettings.GetApplicationIdentifier(android);
            int oldCode = PlayerSettings.Android.bundleVersionCode;
            int code = EditorPrefs.GetInt(VersionKey, 0) + 1;
            try
            {
                PlayerSettings.productName = AppName;
                PlayerSettings.SetApplicationIdentifier(android, PackageId);
                PlayerSettings.Android.bundleVersionCode = code;
                EditorUserBuildSettings.buildAppBundle = false;

                var options = new BuildPlayerOptions
                {
                    scenes = Scenes,
                    locationPathName = OutputPath,
                    target = BuildTarget.Android,
                    targetGroup = BuildTargetGroup.Android,
                    options = BuildOptions.None,
                };
                var report = BuildPipeline.BuildPlayer(options);
                if (report.summary.result != BuildResult.Succeeded)
                    return "打包失敗（" + report.summary.result + "），錯誤 " + report.summary.totalErrors + " 個，請看 Console。";
                EditorPrefs.SetInt(VersionKey, code);
                Debug.Log("[點燈人] APK 已輸出：" + OutputPath + "（版本 " + code + "）");
                return "APK 已輸出到：\n" + OutputPath + "\n版本號 " + code + "，大小 " + (report.summary.totalSize / 1048576f).ToString("F0") + " MB";
            }
            finally
            {
                PlayerSettings.productName = oldName;
                PlayerSettings.SetApplicationIdentifier(android, oldId);
                PlayerSettings.Android.bundleVersionCode = oldCode;
                AssetDatabase.SaveAssets();
            }
        }
    }
}
