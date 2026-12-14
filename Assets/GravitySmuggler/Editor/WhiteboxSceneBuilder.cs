using System.Collections.Generic;
using System.IO;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace GravitySmuggler.EditorTools
{
    /// <summary>
    /// 選單「重力走私客 > 建立白模測試場景」：一鍵產生可玩的白模雷射走廊。
    /// 也可以用 batchmode 呼叫 GravitySmuggler.EditorTools.WhiteboxSceneBuilder.BuildFromCommandLine。
    /// </summary>
    public static class WhiteboxSceneBuilder
    {
        const string Root = "Assets/GravitySmuggler";
        const string ScenePath = Root + "/Scenes/GravitySmuggler_Whitebox.unity";
        const string MatDir = Root + "/Materials";
        const string XROriginPrefab = "Assets/Samples/XR Interaction Toolkit/3.5.1/Starter Assets/Prefabs/XR Origin (XR Rig).prefab";
        const string SimulatorPrefab = "Assets/Samples/XR Interaction Toolkit/3.5.1/XR Interaction Simulator/XR Interaction Simulator.prefab";

        const float CorridorLength = 30f;
        const float CorridorWidth = 3.2f;
        const float CorridorHeight = 3f;

        static Material matFloor, matWall, matTrim, matLaser, matEmitter, matTray, matLiquid, matStart, matCheckpoint, matGoal, matHud;

        [MenuItem("重力走私客/建立白模測試場景", priority = 0)]
        public static void BuildMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Build(new LevelSpec { scenePath = ScenePath, whiteboxLasers = true });
            EditorUtility.DisplayDialog("重力走私客", "白模測試場景已建立：\n" + ScenePath + "\n\n按 Play 即可用 XR 模擬器測試，或戴頭顯測試。", "好");
        }

        public static void BuildFromCommandLine()
        {
            Build(new LevelSpec { scenePath = ScenePath, whiteboxLasers = true });
            AssetDatabase.SaveAssets();
        }

        /// <summary>要建哪一種場景：fbxPath 為空 = 白模走廊；否則用 Blender 匯出的 FBX 當環境，起點／檢查點／終點讀 Marker_*。</summary>
        public class LevelSpec
        {
            public string scenePath;
            public string fbxPath;
            public bool whiteboxLasers;      // 第一關沿用白模的六段雷射（尺寸與博物館走廊一致）
            public int buildIndex = 0;
            public float corridorWidth = CorridorWidth;
        }

        public static void Build(LevelSpec spec)
        {
            Directory.CreateDirectory(Root + "/Scenes");
            Directory.CreateDirectory(MatDir);
            AssetDatabase.Refresh();
            CreateMaterials();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.32f, 0.34f, 0.4f);

            // ---------- 環境 ----------
            var env = new GameObject("Environment").transform;
            var sun = new GameObject("Directional Light").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 0.9f;
            sun.color = new Color(0.85f, 0.9f, 1f);
            sun.shadows = LightShadows.Soft;
            sun.transform.SetParent(env);
            sun.transform.rotation = Quaternion.Euler(55f, -30f, 0f);

            float half = CorridorWidth * 0.5f;
            GameObject level = null;
            if (spec.fbxPath != null)
            {
                level = LevelSceneBuilder.InstantiateLevel(spec.fbxPath, env);
                if (level == null) return;
                sun.shadows = LightShadows.None;   // 關卡有天花板，陰影會讓走廊全黑
                RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);
            }
            else
            {
            Box("Floor", env, new Vector3(0f, -0.05f, CorridorLength * 0.5f - 2f), new Vector3(CorridorWidth + 0.4f, 0.1f, CorridorLength + 4f), matFloor, true);
            Box("Wall_L", env, new Vector3(-half - 0.1f, CorridorHeight * 0.5f, CorridorLength * 0.5f - 2f), new Vector3(0.2f, CorridorHeight, CorridorLength + 4f), matWall, true);
            Box("Wall_R", env, new Vector3(half + 0.1f, CorridorHeight * 0.5f, CorridorLength * 0.5f - 2f), new Vector3(0.2f, CorridorHeight, CorridorLength + 4f), matWall, true);
            Box("Wall_Back", env, new Vector3(0f, CorridorHeight * 0.5f, -2.1f), new Vector3(CorridorWidth + 0.4f, CorridorHeight, 0.2f), matWall, true);
            Box("Wall_End", env, new Vector3(0f, CorridorHeight * 0.5f, CorridorLength + 2.1f), new Vector3(CorridorWidth + 0.4f, CorridorHeight, 0.2f), matWall, true);
            // 天花板做成框架，讓光線進來
            for (float z = -2f; z <= CorridorLength + 2f; z += 3f)
                Box("CeilingBeam", env, new Vector3(0f, CorridorHeight, z), new Vector3(CorridorWidth + 0.4f, 0.15f, 0.25f), matTrim, false);
            // 地板導引線
            Box("FloorLine", env, new Vector3(0f, 0.002f, CorridorLength * 0.5f), new Vector3(0.05f, 0.004f, CorridorLength), matTrim, false);
            }

            var ambient = sun;

            // ---------- 區域 ----------
            var zones = new GameObject("Zones").transform;
            Transform startPoint;
            if (level != null)
                startPoint = LevelSceneBuilder.BuildZonesFromMarkers(level.transform, zones, spec.corridorWidth, matStart, matCheckpoint, matGoal);
            else
            {
            startPoint = new GameObject("StartPoint").transform;
            startPoint.SetParent(zones);
            startPoint.position = new Vector3(0f, 0f, 0.5f);
            Pad("StartPad", zones, new Vector3(0f, 0.005f, 0.5f), new Vector3(2f, 0.01f, 2f), matStart);
            MakeZone("Zone_Start", zones, new Vector3(0f, 1f, 0.5f), new Vector3(2.4f, 2.4f, 2.4f), Zone.Kind.Start, startPoint);

            var cpPoint = new GameObject("CheckpointPoint").transform;
            cpPoint.SetParent(zones);
            cpPoint.position = new Vector3(0f, 0f, 15.5f);
            Pad("CheckpointPad", zones, new Vector3(0f, 0.005f, 15.5f), new Vector3(CorridorWidth, 0.01f, 1.4f), matCheckpoint);
            MakeZone("Zone_Checkpoint", zones, new Vector3(0f, 1.2f, 15.5f), new Vector3(CorridorWidth, 2.4f, 1.4f), Zone.Kind.Checkpoint, cpPoint);

            Pad("GoalPad", zones, new Vector3(0f, 0.005f, 28.5f), new Vector3(CorridorWidth, 0.01f, 3f), matGoal);
            MakeZone("Zone_Goal", zones, new Vector3(0f, 1.2f, 28.5f), new Vector3(CorridorWidth, 2.4f, 3f), Zone.Kind.Goal, null);
            Box("GoalPedestal", zones, new Vector3(0f, 0.5f, 29.6f), new Vector3(0.8f, 1f, 0.6f), matGoal, true);
            }
            if (startPoint == null) { Debug.LogError("[重力走私客] 關卡沒有 Marker_Start：" + spec.fbxPath); return; }

            // ---------- 雷射 ----------
            var lasers = new GameObject("Lasers").transform;
            if (spec.whiteboxLasers)
            {
            // 1. 窄門：中間留 1.1 公尺，端穩托盤直直走過去
            for (float x = 0.55f; x <= half; x += 0.25f)
            {
                VLaser(lasers, "S1_Gate_L", -x, 5f);
                VLaser(lasers, "S1_Gate_R", x, 5f);
            }
            // 2. 低頭雷射：高度 = 頭高 × 0.93，用膝蓋微蹲、背打直通過
            HLaser(lasers, "S2_Duck", 8f, 0.93f);
            // 3. 之字形：先往左跨步，再往右跨步（不是歪身體）
            for (float x = -0.35f; x <= half; x += 0.25f) VLaser(lasers, "S3_ZigA", x, 11f);
            for (float x = 0.35f; x >= -half; x -= 0.25f) VLaser(lasers, "S3_ZigB", x, 13.2f);
            // 4. 左右滑動的直立雷射：抓時機
            var slide = VLaser(lasers, "S4_Slider", 0f, 18.5f);
            slide.motion = Laser.Motion.Slide; slide.slideAxis = Vector3.right; slide.slideDistance = 1.25f; slide.speed = 0.22f;
            // 5. 開關閃爍的雷射牆
            for (int i = 0; i < 5; i++)
            {
                var p = HLaser(lasers, "S5_Pulse", 21.5f, 0.15f + i * 0.2f);
                p.motion = Laser.Motion.Pulse; p.pulseOn = 2.2f; p.pulseOff = 2.0f;
            }
            // 6. 上下移動的橫向雷射：等它到最高或最低再過
            var lift = HLaser(lasers, "S6_Lift", 24.8f, 0.6f);
            lift.motion = Laser.Motion.Slide; lift.slideAxis = Vector3.up; lift.slideDistance = 0.85f; lift.speed = 0.18f;
            }

            // ---------- 警報燈 ----------
            var alarmRoot = new GameObject("AlarmLights").transform;
            var alarmLights = new List<Light>();
            var alarmPositions = new List<Vector3>();
            if (level != null) alarmPositions = LevelSceneBuilder.AlarmPositions(level.transform);
            else for (float z = 3f; z <= CorridorLength; z += 6f) alarmPositions.Add(new Vector3(0f, CorridorHeight - 0.3f, z));
            foreach (var pos in alarmPositions)
            {
                var l = new GameObject("AlarmLight").AddComponent<Light>();
                l.type = LightType.Point; l.color = new Color(1f, 0.1f, 0.05f); l.range = 9f; l.intensity = 0f; l.enabled = false;
                l.shadows = LightShadows.None;
                l.transform.SetParent(alarmRoot);
                l.transform.position = pos;
                if (level == null) Box("AlarmBeacon", alarmRoot, l.transform.position + Vector3.up * 0.2f, new Vector3(0.25f, 0.12f, 0.25f), matLaser, false);
                alarmLights.Add(l);
            }

            // ---------- 玩家 ----------
            var originPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(XROriginPrefab);
            if (originPrefab == null) { Debug.LogError("[重力走私客] 找不到 XR Origin 預製物：" + XROriginPrefab); return; }
            var rig = (GameObject)PrefabUtility.InstantiatePrefab(originPrefab);
            rig.transform.SetPositionAndRotation(startPoint.position, startPoint.rotation);
            var xrOrigin = rig.GetComponent<XROrigin>();
            var cam = xrOrigin != null && xrOrigin.Camera != null ? xrOrigin.Camera.transform : rig.GetComponentInChildren<Camera>().transform;

            var simPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SimulatorPrefab);
            if (simPrefab != null)
            {
                // 預設關閉：GameManager 在沒偵測到頭顯時才打開，否則模擬器會把真的頭顯移除
                var sim = (GameObject)PrefabUtility.InstantiatePrefab(simPrefab);
                sim.SetActive(false);
            }
            else Debug.LogWarning("[重力走私客] 找不到 XR Interaction Simulator，沒戴頭顯時無法用鍵鼠測試。");

            var player = new GameObject("GravitySmuggler_Player").transform;

            var posture = player.gameObject.AddComponent<PostureMonitor>();
            posture.head = cam;
            posture.leftHand = FindDeep(rig.transform, "Left Controller");
            posture.rightHand = FindDeep(rig.transform, "Right Controller");

            // 頭部探測球
            var headProbe = new GameObject("HeadProbe");
            headProbe.transform.SetParent(cam, false);
            headProbe.AddComponent<SphereCollider>().radius = 0.12f;
            headProbe.AddComponent<PlayerProbe>().part = PlayerProbe.Part.Head;

            // 身體膠囊
            var body = new GameObject("BodyProbe");
            body.transform.SetParent(player);
            var cap = body.AddComponent<CapsuleCollider>(); cap.radius = 0.17f; cap.height = 1.2f;
            var bodyProbe = body.AddComponent<PlayerProbe>();
            bodyProbe.part = PlayerProbe.Part.Body; bodyProbe.followHead = cam; bodyProbe.floorReference = rig.transform;

            // 托盤
            var tray = BuildTray(player);
            tray.transform.SetPositionAndRotation(startPoint.TransformPoint(new Vector3(0f, 1.1f, 0.4f)), startPoint.rotation);
            var trayLiquid = tray.GetComponent<TrayLiquid>();
            trayLiquid.posture = posture;

            // HUD
            var hud = BuildHud(cam, posture, trayLiquid);

            // ---------- 遊戲管理 ----------
            var gm = new GameObject("GameManager").AddComponent<GameManager>();
            gm.posture = posture;
            gm.tray = trayLiquid;
            gm.origin = xrOrigin;
            gm.startPoint = startPoint;
            gm.alarmLights = alarmLights;
            gm.ambientLight = ambient;

            Directory.CreateDirectory(Path.GetDirectoryName(spec.scenePath));
            EditorSceneManager.SaveScene(scene, spec.scenePath);
            AddToBuildSettings(spec.scenePath, spec.buildIndex);
            Debug.Log("[重力走私客] 場景已建立：" + spec.scenePath);
        }

        // ---------- 托盤與 HUD ----------
        static GameObject BuildTray(Transform parent)
        {
            var tray = new GameObject("Tray");
            tray.transform.SetParent(parent);
            tray.transform.position = new Vector3(0f, 1.1f, 0.9f);
            var col = tray.AddComponent<BoxCollider>();
            col.size = new Vector3(0.5f, 0.1f, 0.36f); col.center = new Vector3(0f, 0.03f, 0f);
            tray.AddComponent<PlayerProbe>().part = PlayerProbe.Part.Tray;
            var tl = tray.AddComponent<TrayLiquid>();

            Box("TrayBase", tray.transform, new Vector3(0f, 0f, 0f), new Vector3(0.5f, 0.015f, 0.36f), matTray, false, true);
            Box("Rim_F", tray.transform, new Vector3(0f, 0.025f, 0.175f), new Vector3(0.5f, 0.05f, 0.01f), matTray, false, true);
            Box("Rim_B", tray.transform, new Vector3(0f, 0.025f, -0.175f), new Vector3(0.5f, 0.05f, 0.01f), matTray, false, true);
            Box("Rim_L", tray.transform, new Vector3(-0.245f, 0.025f, 0f), new Vector3(0.01f, 0.05f, 0.36f), matTray, false, true);
            Box("Rim_R", tray.transform, new Vector3(0.245f, 0.025f, 0f), new Vector3(0.01f, 0.05f, 0.36f), matTray, false, true);

            var pivot = new GameObject("LiquidPivot").transform;
            pivot.SetParent(tray.transform, false);
            pivot.localPosition = new Vector3(0f, 0.025f, 0f);
            var liquid = Box("Liquid", pivot, Vector3.zero, new Vector3(0.46f, 0.02f, 0.32f), matLiquid, false, true);
            // 三瓶「炸藥」
            for (int i = -1; i <= 1; i++)
            {
                var vial = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                vial.name = "Vial";
                Object.DestroyImmediate(vial.GetComponent<Collider>());
                vial.transform.SetParent(pivot, false);
                vial.transform.localPosition = new Vector3(i * 0.13f, 0.06f, 0f);
                vial.transform.localScale = new Vector3(0.06f, 0.05f, 0.06f);
                vial.GetComponent<Renderer>().sharedMaterial = matLiquid;
            }
            tl.liquidSurface = pivot;
            tl.liquidRenderer = liquid.GetComponent<Renderer>();
            return tray;
        }

        static Hud BuildHud(Transform cam, PostureMonitor posture, TrayLiquid tray)
        {
            var root = new GameObject("HUD").transform;
            root.SetParent(cam, false);
            root.localPosition = new Vector3(0f, 0.22f, 1.4f);

            var textGo = new GameObject("Text");
            textGo.transform.SetParent(root, false);
            textGo.transform.localScale = Vector3.one * 0.012f;
            var tm = textGo.AddComponent<TextMesh>();
            tm.anchor = TextAnchor.LowerCenter; tm.alignment = TextAlignment.Center;
            tm.fontSize = 48; tm.characterSize = 0.5f; tm.richText = true; tm.color = Color.white;
            tm.text = "重力走私客";

            var bar = new GameObject("StabilityBar").transform;
            bar.SetParent(root, false);
            bar.localPosition = new Vector3(0f, -0.04f, 0f);
            bar.localScale = new Vector3(0.5f, 0.025f, 0.005f);
            Box("BarBack", bar, Vector3.zero, Vector3.one, matHud, false, true);
            var fill = Box("BarFill", bar, new Vector3(0f, 0f, -0.6f), Vector3.one, matLiquid, false, true);
            var fillPivot = new GameObject("FillPivot").transform;
            fillPivot.SetParent(bar, false);
            fillPivot.localPosition = new Vector3(0f, 0f, -0.6f);
            fill.transform.SetParent(fillPivot, false);
            fill.transform.localPosition = Vector3.zero;

            var hud = root.gameObject.AddComponent<Hud>();
            hud.posture = posture; hud.tray = tray; hud.text = tm;
            hud.barFill = fillPivot; hud.barRenderer = fill.GetComponent<Renderer>();
            return hud;
        }

        // ---------- 工具 ----------
        static Laser VLaser(Transform parent, string name, float x, float z)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent);
            go.transform.position = new Vector3(x, CorridorHeight * 0.5f, z);
            go.transform.localScale = new Vector3(0.025f, CorridorHeight * 0.5f, 0.025f);
            go.GetComponent<Renderer>().sharedMaterial = matLaser;
            go.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            var bc = go.AddComponent<BoxCollider>(); bc.isTrigger = true; bc.size = new Vector3(1.6f, 2f, 1.6f);
            Box("Emitter", parent, new Vector3(x, 0.04f, z), new Vector3(0.1f, 0.08f, 0.1f), matEmitter, false);
            Box("Emitter", parent, new Vector3(x, CorridorHeight - 0.04f, z), new Vector3(0.1f, 0.08f, 0.1f), matEmitter, false);
            return go.AddComponent<Laser>();
        }

        static Laser HLaser(Transform parent, string name, float z, float heightRatio)
        {
            float y = 1.6f * heightRatio; // 預設以 1.6 m 頭高擺放，校正後自動調整
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent);
            go.transform.position = new Vector3(0f, y, z);
            go.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
            go.transform.localScale = new Vector3(0.025f, CorridorWidth * 0.5f, 0.025f);
            go.GetComponent<Renderer>().sharedMaterial = matLaser;
            go.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            var bc = go.AddComponent<BoxCollider>(); bc.isTrigger = true; bc.size = new Vector3(1.6f, 2f, 1.6f);
            var laser = go.AddComponent<Laser>();
            laser.heightRatio = heightRatio;
            return laser;
        }

        static void MakeZone(string name, Transform parent, Vector3 pos, Vector3 size, Zone.Kind kind, Transform respawn)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent);
            go.transform.position = pos;
            go.AddComponent<BoxCollider>().size = size;
            var z = go.AddComponent<Zone>();
            z.kind = kind; z.respawnPoint = respawn;
        }

        static void Pad(string name, Transform parent, Vector3 pos, Vector3 size, Material m) => Box(name, parent, pos, size, m, false);

        static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Material m, bool keepCollider, bool local = false)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            if (!keepCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            if (local) go.transform.localPosition = pos; else go.transform.position = pos;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = m;
            return go;
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        static void CreateMaterials()
        {
            matFloor = Mat("WB_Floor", new Color(0.55f, 0.56f, 0.58f), false);
            matWall = Mat("WB_Wall", new Color(0.78f, 0.79f, 0.8f), false);
            matTrim = Mat("WB_Trim", new Color(0.25f, 0.27f, 0.3f), false);
            matLaser = Mat("WB_Laser", new Color(1f, 0.08f, 0.05f), true);
            matEmitter = Mat("WB_Emitter", new Color(0.15f, 0.15f, 0.17f), false);
            matTray = Mat("WB_Tray", new Color(0.7f, 0.72f, 0.75f), false);
            matLiquid = Mat("WB_Liquid", new Color(0.2f, 0.9f, 0.5f), true);
            matStart = Mat("WB_Start", new Color(0.3f, 0.55f, 1f), true);
            matCheckpoint = Mat("WB_Checkpoint", new Color(1f, 0.8f, 0.2f), true);
            matGoal = Mat("WB_Goal", new Color(0.3f, 1f, 0.45f), true);
            matHud = Mat("WB_HudBack", new Color(0.08f, 0.08f, 0.1f), true);
        }

        static Material Mat(string name, Color c, bool unlit)
        {
            string path = MatDir + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find(unlit ? "Unlit/Color" : "Standard");
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
            }
            else m.shader = shader;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            EditorUtility.SetDirty(m);
            return m;
        }

        static void AddToBuildSettings(string path, int index)
        {
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            list.RemoveAll(s => s.path == path);
            list.Insert(Mathf.Clamp(index, 0, list.Count), new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();
        }
    }
}
