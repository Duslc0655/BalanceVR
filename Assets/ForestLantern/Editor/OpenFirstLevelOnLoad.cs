using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace ForestLantern.EditorTools
{
    /// <summary>
    /// 別人 Pull 下來第一次打開專案時，Unity 不知道上次開的是哪個場景（那個紀錄存在 Library，不會進 git），
    /// 會停在空白場景或範本的 SampleScene。這裡在第一次打開時自動切到點燈人第一關，不用按任何選單。
    /// 之後就照 Unity 平常的習慣，打開上次開的場景。
    /// </summary>
    [InitializeOnLoad]
    static class OpenFirstLevelOnLoad
    {
        const string FirstLevel = "Assets/ForestLantern/Scenes/Level1_Sando.unity";
        const string Marker = "Library/ForestLantern_FirstOpenDone.txt";

        static OpenFirstLevelOnLoad()
        {
            if (File.Exists(Marker) || SessionState.GetBool("ForestLantern_FirstOpenChecked", false)) return;
            SessionState.SetBool("ForestLantern_FirstOpenChecked", true);
            EditorApplication.delayCall += TryOpen;
        }

        static void TryOpen()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryOpen;
                return;
            }
            try { File.WriteAllText(Marker, "opened"); } catch { }
            if (!File.Exists(FirstLevel)) return;
            var active = EditorSceneManager.GetActiveScene();
            string path = active.path;
            bool placeholder = string.IsNullOrEmpty(path) || path.StartsWith("Assets/Scenes/");
            if (!placeholder || active.isDirty) return;
            EditorSceneManager.OpenScene(FirstLevel, OpenSceneMode.Single);
        }
    }
}
