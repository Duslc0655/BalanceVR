using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GravitySmuggler.EditorTools
{
    /// <summary>
    /// 用 Blender 匯出的 FBX 建立三個關卡場景（玩家、托盤、HUD、GameManager 和白模場景同一套）。
    /// 選單「重力走私客 > 關卡 > …」。FBX 更新後重跑一次即可。
    /// </summary>
    public static class LevelSceneBuilder
    {
        const string Models = BlenderModelPostprocessor.ModelDir;
        const string SceneDir = "Assets/GravitySmuggler/Scenes/";

        public static readonly WhiteboxSceneBuilder.LevelSpec Level1 = new WhiteboxSceneBuilder.LevelSpec
        { scenePath = SceneDir + "Level1_Museum.unity", fbxPath = Models + "Level1_Museum.fbx", whiteboxLasers = true, buildIndex = 0 };
        public static readonly WhiteboxSceneBuilder.LevelSpec Level2 = new WhiteboxSceneBuilder.LevelSpec
        { scenePath = SceneDir + "Level2_Palace.unity", fbxPath = Models + "Level2_Palace.fbx", buildIndex = 1 };
        public static readonly WhiteboxSceneBuilder.LevelSpec Level3 = new WhiteboxSceneBuilder.LevelSpec
        { scenePath = SceneDir + "Level3_Lab.unity", fbxPath = Models + "Level3_Lab.fbx", buildIndex = 2 };

        [MenuItem("重力走私客/關卡/建立第一關（博物館）", priority = 20)]
        static void Menu1() => BuildMenu(Level1);
        [MenuItem("重力走私客/關卡/建立第二關（宮殿）", priority = 21)]
        static void Menu2() => BuildMenu(Level2);
        [MenuItem("重力走私客/關卡/建立第三關（實驗室）", priority = 22)]
        static void Menu3() => BuildMenu(Level3);
        [MenuItem("重力走私客/關卡/建立全部關卡", priority = 40)]
        static void MenuAll()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildAllLevels();
        }

        static void BuildMenu(WhiteboxSceneBuilder.LevelSpec spec)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            WhiteboxSceneBuilder.Build(spec);
        }

        public static void BuildAllLevels()
        {
            // 倒著建，最後開著的是第一關，build index 也依序是 1、2、3
            WhiteboxSceneBuilder.Build(Level3);
            WhiteboxSceneBuilder.Build(Level2);
            WhiteboxSceneBuilder.Build(Level1);
            // Build Settings：第一、二、三關排在最前面
            var order = new[] { Level1.scenePath, Level2.scenePath, Level3.scenePath };
            var list = EditorBuildSettings.scenes.Where(x => !order.Contains(x.path)).ToList();
            list.InsertRange(0, order.Select(p => new EditorBuildSettingsScene(p, true)));
            EditorBuildSettings.scenes = list.ToArray();
            AssetDatabase.SaveAssets();
        }

        /// <summary>batchmode：Unity.exe -batchmode -executeMethod GravitySmuggler.EditorTools.LevelSceneBuilder.BuildFromCommandLine</summary>
        public static void BuildFromCommandLine() => BuildAllLevels();

        // ---------------------------------------------------------------- 環境

        /// <summary>會擋人的物件（加 MeshCollider）。其餘裝飾（畫框、地毯、燈條…）不加，省效能。</summary>
        static readonly string[] SolidPrefixes =
        {
            "Floor", "Ceiling", "Wall", "Pedestal", "GlassCase", "Pillar", "ExitDoor", "LabCabinet",
            "ElevatorWall", "ElevatorCab_Floor", "ElevatorCab_Back", "ElevatorCab_Side", "ElevatorDoor",
            "Window_Inner", "Reactor_Base", "Chamber_Floor",
        };

        static readonly string[] LightPrefixes = { "CeilingLight", "ChandBulb", "LightStrip", "ElevatorCab_Light" };

        public static GameObject InstantiateLevel(string fbxPath, Transform parent)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (prefab == null) { Debug.LogError("[重力走私客] 找不到關卡模型：" + fbxPath + "（先在 Blender 匯出）"); return null; }
            var level = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            level.transform.localPosition = Vector3.zero;
            // Unity 匯入 Blender FBX 後是 (-x, z, -y)，繞 Y 轉 180° 才是 Blender (x, y, z) = Unity (x, z, y)：
            // Blender 往 +Y 走 = Unity 往 +Z 走，左右不變。
            level.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            int colliders = 0, lights = 0;
            foreach (var r in level.GetComponentsInChildren<MeshRenderer>(true))
            {
                string n = r.name;
                var flags = StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic;
                if (SolidPrefixes.Any(n.StartsWith))
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null && r.GetComponent<Collider>() == null)
                    {
                        r.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                        colliders++;
                    }
                    flags |= StaticEditorFlags.NavigationStatic;
                }
                if (n.Contains("Glass") || n.Contains("Window")) flags &= ~StaticEditorFlags.OccluderStatic;
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags);
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // Quest：不需要即時陰影
            }

            // 燈具位置放無陰影的點光（Blender 的燈不匯出）
            var lightRoot = new GameObject("LevelLights").transform;
            lightRoot.SetParent(parent, false);
            int k = 0;
            foreach (var r in LightFixtures(level.transform))
            {
                if (r.name.StartsWith("LightStrip") && (k++ % 2) == 1) continue;   // 燈條很密，隔一個放
                var l = new GameObject("Light_" + r.name).AddComponent<Light>();
                l.type = LightType.Point;
                l.shadows = LightShadows.None;
                l.range = r.name.StartsWith("ElevatorCab") ? 4f : 7f;
                l.intensity = 1.3f;
                l.color = r.name.StartsWith("ChandBulb") ? new Color(1f, 0.85f, 0.65f)
                        : r.name.StartsWith("LightStrip") ? new Color(0.85f, 0.95f, 1f) : new Color(1f, 0.97f, 0.9f);
                l.transform.SetParent(lightRoot, false);
                l.transform.position = r.bounds.center + Vector3.down * 0.25f;
                lights++;
            }
            // 第三關中央反應爐
            var core = level.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.name == "Reactor_Core");
            if (core != null)
            {
                var l = new GameObject("Light_Reactor").AddComponent<Light>();
                l.type = LightType.Point; l.shadows = LightShadows.None; l.range = 9f; l.intensity = 2.5f;
                l.color = new Color(0.2f, 0.85f, 1f);
                l.transform.SetParent(lightRoot, false);
                l.transform.position = core.bounds.center;
            }
            Debug.Log($"[重力走私客] {level.name}：{colliders} 個碰撞體、{lights} 盞燈");
            return level;
        }

        static IEnumerable<MeshRenderer> LightFixtures(Transform level) =>
            level.GetComponentsInChildren<MeshRenderer>(true).Where(r => LightPrefixes.Any(r.name.StartsWith));

        public static List<Vector3> AlarmPositions(Transform level)
        {
            var list = new List<Vector3>();
            int k = 0;
            foreach (var r in LightFixtures(level))
            {
                if (r.name.StartsWith("ElevatorCab")) continue;
                if ((k++ % 2) == 0) list.Add(r.bounds.center + Vector3.down * 0.3f);
            }
            return list;
        }

        // ---------------------------------------------------------------- 標記 → 區域

        /// <summary>Blender 的 Empty（Marker_Start／Marker_Checkpoint*／Marker_Goal）在 Unity 裡朝前的方向。</summary>
        public static Vector3 MarkerForward(Transform m)
        {
            // export_to_unity.py 建立的單箭頭 Empty：箭頭（Blender 本地 +Z）就是前進方向，在 Unity 是本地 +Y
            Vector3 f = Vector3.ProjectOnPlane(m.up, Vector3.up);
            if (f.sqrMagnitude < 0.01f) f = Vector3.ProjectOnPlane(m.forward, Vector3.up);
            return f.sqrMagnitude < 0.01f ? Vector3.forward : f.normalized;
        }

        static List<Transform> Markers(Transform level, string prefix) =>
            level.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith(prefix)).OrderBy(t => t.name).ToList();

        /// <summary>依標記建立起點、檢查點、終點，回傳起點（重生點）。</summary>
        public static Transform BuildZonesFromMarkers(Transform level, Transform zones, float width, Material matStart, Material matCheckpoint, Material matGoal)
        {
            var start = Markers(level, "Marker_Start").FirstOrDefault();
            if (start == null) return null;

            Transform startPoint = Point("StartPoint", zones, start);
            Pad("StartPad", zones, startPoint, new Vector3(0f, 0.008f, 0f), new Vector3(2f, 0.01f, 2f), matStart);
            MakeZone("Zone_Start", zones, startPoint, new Vector3(0f, 1f, 0f), new Vector3(2.4f, 2.4f, 2.4f), Zone.Kind.Start, startPoint);

            int i = 0;
            foreach (var cp in Markers(level, "Marker_Checkpoint"))
            {
                var p = Point("CheckpointPoint" + (i == 0 ? "" : "_" + i), zones, cp);
                Pad("CheckpointPad", zones, p, new Vector3(0f, 0.008f, 0f), new Vector3(width, 0.01f, 1.4f), matCheckpoint);
                MakeZone("Zone_Checkpoint", zones, p, new Vector3(0f, 1.2f, 0f), new Vector3(width, 2.4f, 1.4f), Zone.Kind.Checkpoint, p);
                i++;
            }

            var goal = Markers(level, "Marker_Goal").FirstOrDefault();
            if (goal != null)
            {
                var g = Point("GoalPoint", zones, goal);
                Pad("GoalPad", zones, g, new Vector3(0f, 0.008f, 0f), new Vector3(width, 0.01f, 3f), matGoal);
                MakeZone("Zone_Goal", zones, g, new Vector3(0f, 1.2f, 0f), new Vector3(width, 2.4f, 3f), Zone.Kind.Goal, null);
            }
            else Debug.LogWarning("[重力走私客] 關卡沒有 Marker_Goal，無法過關。");
            return startPoint;
        }

        static Transform Point(string name, Transform parent, Transform marker)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent);
            var p = marker.position; p.y = 0f;
            t.SetPositionAndRotation(p, Quaternion.LookRotation(MarkerForward(marker), Vector3.up));
            return t;
        }

        static void Pad(string name, Transform parent, Transform at, Vector3 localPos, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent);
            go.transform.SetPositionAndRotation(at.TransformPoint(localPos), at.rotation);
            go.transform.localScale = size;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static void MakeZone(string name, Transform parent, Transform at, Vector3 localPos, Vector3 size, Zone.Kind kind, Transform respawn)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent);
            go.transform.SetPositionAndRotation(at.TransformPoint(localPos), at.rotation);
            go.AddComponent<BoxCollider>().size = size;
            var z = go.AddComponent<Zone>();
            z.kind = kind; z.respawnPoint = respawn;
        }
    }
}
