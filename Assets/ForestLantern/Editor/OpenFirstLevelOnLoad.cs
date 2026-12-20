using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace ForestLantern.EditorTools
{
    /// <summary>
    /// 別人 Pull 下來第一次打開專案時，Unity 不知道上次開的是哪個場景（那個紀錄存在 Library，不會進 git），
    /// 會停在空白場景或範本的 SampleScene。這裡在第一次打開時自動切到點燈人的開始大廳（點燈石碑），不用按任何選單。
    /// 等 Unity 匯入、編譯都跑完、畫面穩定後才切；成功切過去才記錄「做過了」，失敗下次開專案會再試。
    /// 之後就照 Unity 平常的習慣，打開上次開的場景。
    /// </summary>
    [InitializeOnLoad]
    static class OpenFirstLevelOnLoad
    {
        const string FirstLevel = "Assets/ForestLantern/Scenes/Lobby.unity";
        // 換過名字：之前已經打開過專案、但沒被帶到大廳的人，也會再被帶一次
        const string Marker = "Library/ForestLantern_LobbyOpened_v2.txt";
        const double SettleSeconds = 2.0;

        static double readySince = -1;

        static OpenFirstLevelOnLoad()
        {
            if (File.Exists(Marker) || SessionState.GetBool("ForestLantern_LobbyOpenChecked", false)) return;
            SessionState.SetBool("ForestLantern_LobbyOpenChecked", true);
            EditorApplication.update += Tick;
        }

        static void Tick()
        {
            // 匯入、編譯、進 Play 的時候都先等
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                readySince = -1;
                return;
            }
            if (readySince < 0) { readySince = EditorApplication.timeSinceStartup; return; }
            if (EditorApplication.timeSinceStartup - readySince < SettleSeconds) return;
            EditorApplication.update -= Tick;
            TryOpen();
        }

        static void TryOpen()
        {
            if (!File.Exists(FirstLevel)) return;   // 場景還沒 Pull 下來：不記錄，下次再試
            var active = EditorSceneManager.GetActiveScene();
            string path = active.path;
            // 已經開著點燈人的場景就不動
            if (path.StartsWith("Assets/ForestLantern/")) { Done(); return; }
            // 停在 Unity 範本的場景（SampleScene、VR 範本場景等）或空白場景 → 換成大廳。
            // 只有「開著別的場景而且改過沒存」才不動，免得蓋掉別人的修改。
            if (!string.IsNullOrEmpty(path) && active.isDirty) return;
            var opened = EditorSceneManager.OpenScene(FirstLevel, OpenSceneMode.Single);
            if (!opened.IsValid()) return;
            Done();
            // 有些範本／套件會在剛開專案時晚一步再載入自己的場景，接下來 20 秒內如果被換掉就再換回大廳一次
            watchUntil = EditorApplication.timeSinceStartup + 20.0;
            EditorApplication.update += Watch;
        }

        static double watchUntil;

        static void Watch()
        {
            if (EditorApplication.timeSinceStartup > watchUntil || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.update -= Watch;
                return;
            }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            var active = EditorSceneManager.GetActiveScene();
            if (active.path.StartsWith("Assets/ForestLantern/")) return;
            if (!string.IsNullOrEmpty(active.path) && active.isDirty) return;
            EditorApplication.update -= Watch;
            EditorSceneManager.OpenScene(FirstLevel, OpenSceneMode.Single);
        }

        static void Done()
        {
            try { File.WriteAllText(Marker, "opened"); } catch { }
        }
    }
}
