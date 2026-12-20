using System.Collections.Generic;
using System.IO;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Video;

namespace ForestLantern.EditorTools
{
    /// <summary>
    /// 產生點燈人三關場景的工具（不放在選單裡，場景已經存成檔案；要重建時從程式呼叫 BuildAll()）。
    /// 鳥居 → 石燈籠參道（櫻花、杉樹、螢火蟲、夕陽）→ 終點石燈籠與小神社。沒有風。
    /// batchmode：Unity.exe -batchmode -executeMethod ForestLantern.EditorTools.ForestLevelBuilder.BuildLevel1FromCommandLine
    /// </summary>
    public static class ForestLevelBuilder
    {
        const string Root = "Assets/ForestLantern";
        const string SceneDir = Root + "/Scenes";
        const string MatDir = Root + "/Generated/Materials";
        public const string Level1Path = SceneDir + "/Level1_Sando.unity";
        const string XROriginPrefab = "Assets/Samples/XR Interaction Toolkit/3.5.1/Starter Assets/Prefabs/XR Origin (XR Rig).prefab";
        const string SimulatorPrefab = "Assets/Samples/XR Interaction Toolkit/3.5.1/XR Interaction Simulator/XR Interaction Simulator.prefab";

        // 參道尺寸
        const float PathWidth = 2.2f;
        const float PathStart = -3f;
        /// <summary>操作說明大石頭：入口（鳥居）右前方。</summary>
        static readonly Vector3 RockPos = new Vector3(2.9f, 0f, 1.5f);

        static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();
        static Mesh cube, quad, blob;

        static void MenuLevel1()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildLevel1();
        }

        public static void BuildLevel1FromCommandLine()
        {
            BuildLevel1();
            AssetDatabase.SaveAssets();
        }

        // ================================================================ 關卡定義

        /// <summary>參道路線：從起點往 +Z 出發，由直線和圓弧組成，每 0.25 公尺取一個點。</summary>
        class Route
        {
            const float Step = 0.25f;
            public readonly List<Vector3> P = new List<Vector3>();
            public readonly List<Vector3> T = new List<Vector3>();
            readonly List<float> D = new List<float>();
            Vector3 pos;
            float heading;   // 度，0 = +Z，正值往右轉

            public Route(Vector3 start) { pos = start; Add(0f); }

            static Vector3 Dir(float h) => new Vector3(Mathf.Sin(h * Mathf.Deg2Rad), 0f, Mathf.Cos(h * Mathf.Deg2Rad));

            void Add(float seg)
            {
                D.Add(D.Count == 0 ? 0f : D[D.Count - 1] + seg);
                P.Add(pos); T.Add(Dir(heading));
            }

            public Route Straight(float len)
            {
                int n = Mathf.Max(1, Mathf.RoundToInt(len / Step));
                float s = len / n;
                for (int i = 0; i < n; i++) { pos += Dir(heading) * s; Add(s); }
                return this;
            }

            /// <summary>圓弧轉彎：deg 正值右轉、負值左轉。</summary>
            public Route Arc(float radius, float deg)
            {
                float len = radius * Mathf.Abs(deg) * Mathf.Deg2Rad;
                int n = Mathf.Max(2, Mathf.RoundToInt(len / Step));
                float dh = deg / n;
                float chord = 2f * radius * Mathf.Sin(Mathf.Abs(dh) * Mathf.Deg2Rad * 0.5f);
                for (int i = 0; i < n; i++)
                {
                    pos += Dir(heading + dh * 0.5f) * chord;
                    heading += dh;
                    Add(chord);
                }
                return this;
            }

            public float Length => D[D.Count - 1];

            int Index(float d, out float f)
            {
                d = Mathf.Clamp(d, 0f, Length);
                int lo = 0, hi = D.Count - 1;
                while (hi - lo > 1) { int mid = (lo + hi) / 2; if (D[mid] <= d) lo = mid; else hi = mid; }
                float span = D[hi] - D[lo];
                f = span > 1e-5f ? (d - D[lo]) / span : 0f;
                return lo;
            }

            public Vector3 At(float d)
            {
                if (d < 0f) return P[0] + T[0] * d;
                if (d > Length) return P[P.Count - 1] + T[T.Count - 1] * (d - Length);
                int i = Index(d, out float f);
                return Vector3.Lerp(P[i], P[Mathf.Min(i + 1, P.Count - 1)], f);
            }

            public Vector3 Tangent(float d)
            {
                int i = Index(d, out float f);
                return Vector3.Slerp(T[i], T[Mathf.Min(i + 1, T.Count - 1)], f).normalized;
            }

            public Vector3 Right(float d) => Vector3.Cross(Vector3.up, Tangent(d)).normalized;
            public Quaternion Rotation(float d) => Quaternion.LookRotation(Tangent(d), Vector3.up);
            /// <summary>參道上 d 處、往右偏 side 公尺（負值往左）的點。</summary>
            public Vector3 Side(float d, float side) => At(d) + Right(d) * side;

            public List<Vector3> Offset(float o)
            {
                var list = new List<Vector3>(P.Count);
                for (int i = 0; i < P.Count; i++) list.Add(P[i] + Vector3.Cross(Vector3.up, T[i]).normalized * o);
                return list;
            }

            /// <summary>點到參道中心線的水平距離（含起點前、終點後的延伸）。</summary>
            public float DistanceTo(Vector3 p)
            {
                p.y = 0f;
                float best = float.MaxValue;
                for (int i = 0; i + 1 < P.Count; i++)
                {
                    Vector3 a = P[i], b = P[i + 1];
                    Vector3 ab = b - a;
                    float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
                    float dd = (a + ab * t - p).sqrMagnitude;
                    if (dd < best) best = dd;
                }
                return Mathf.Sqrt(best);
            }

            public Bounds Bounds
            {
                get
                {
                    var b = new Bounds(P[0], Vector3.zero);
                    foreach (var p in P) b.Encapsulate(p);
                    return b;
                }
            }
        }

        struct StatueDef
        {
            public AnimalKind kind; public string name; public float d; public float side;
            public StatueDef(AnimalKind k, string n, float d, float side) { kind = k; name = n; this.d = d; this.side = side; }
        }

        class LevelDef
        {
            public int number;
            public string title;
            public string path;
            public string nextScene;          // 過關後按 A 載入的場景名稱，空字串 = 最後一關
            public int seed;
            public Route route;
            public float[] torii;             // 鳥居在參道上的距離
            public StatueDef[] statues;
            public Wind.Mode wind;
            public float breeze;              // 常駐微風強度
            public float gust = 1f;           // 大風強度
            public Vector2 gustInterval = new Vector2(14f, 24f);
            public float swayTolerance = 1f;  // 火苗晃多大開始耗火力（1 = 不算）
            public int compensationLimit;
            public string boardHint;          // 大石頭上最後一行
        }

        public const string Level2Path = SceneDir + "/Level2_Breeze.unity";
        public const string Level3Path = SceneDir + "/Level3_Gust.unity";

        static LevelDef Level1Def() => new LevelDef
        {
            number = 1, title = "夜・參道", path = Level1Path, nextScene = Path.GetFileNameWithoutExtension(Level2Path), seed = 20261219,
            route = new Route(new Vector3(0f, 0f, PathStart)).Straight(60f),
            torii = new[] { 5.5f, 31f },
            statues = new[]
            {
                new StatueDef(AnimalKind.Komainu, "狛犬", 9f, -1f),
                new StatueDef(AnimalKind.Owl, "貓頭鷹", 24f, 1f),
                new StatueDef(AnimalKind.Kyubi, "九尾狐", 41f, -1f),
            },
            wind = Wind.Mode.None, compensationLimit = 4, boardHint = "",
        };

        /// <summary>第二關：L 型參道（直走後右轉），一直有小風。</summary>
        static LevelDef Level2Def() => new LevelDef
        {
            number = 2, title = "起風・轉角參道", path = Level2Path, nextScene = Path.GetFileNameWithoutExtension(Level3Path), seed = 20261220,
            route = new Route(new Vector3(0f, 0f, PathStart)).Straight(22f).Arc(3.5f, 90f).Straight(36f),
            torii = new[] { 5.5f, 37f },
            statues = new[]
            {
                new StatueDef(AnimalKind.Shika, "小鹿神", 9f, -1f),
                new StatueDef(AnimalKind.Tanuki, "狸貓", 30f, -1f),
                new StatueDef(AnimalKind.Kirin, "麒麟", 48f, 1f),
            },
            wind = Wind.Mode.Gusts, breeze = 0f, gust = 0.8f, gustInterval = new Vector2(14f, 22f),
            compensationLimit = 5, boardHint = "起風時站穩不動",
        };

        /// <summary>第三關：L 型（左轉）再接一段大圓弧（右彎），偶爾颳大風，要停下來站穩。</summary>
        static LevelDef Level3Def() => new LevelDef
        {
            number = 3, title = "疾風・月見彎道", path = Level3Path, nextScene = "", seed = 20261221,
            route = new Route(new Vector3(0f, 0f, PathStart)).Straight(16f).Arc(3.5f, -90f).Straight(12f).Arc(10f, 120f).Straight(18f),
            torii = new[] { 5.5f, 25f },
            statues = new[]
            {
                new StatueDef(AnimalKind.Usagi, "兔神", 9f, 1f),
                new StatueDef(AnimalKind.Baku, "夢貘", 30f, 1f),
                new StatueDef(AnimalKind.Ryujin, "龍神", 55f, -1f),
            },
            wind = Wind.Mode.Gusts, breeze = 0.42f, gust = 1.25f, gustInterval = new Vector2(12f, 18f), swayTolerance = 0.5f,
            compensationLimit = 6, boardHint = "大風來時站穩不動",
        };

        /// <summary>三隻神獸跟在玩家身邊的位置：左前、右前、左前遠一點（大隻的放第三個）。</summary>
        static Vector3 FollowOffset(int slot) =>
            slot == 0 ? new Vector3(-0.75f, 0f, 1.5f) : slot == 1 ? new Vector3(0.75f, 0f, 1.5f) : new Vector3(-0.85f, 0f, 3.0f);

        static void MenuLevel2() { if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) BuildLevel2(); }

        static void MenuLevel3() { if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) BuildLevel3(); }

        static void MenuAll() { if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) BuildAll(); }

        public static bool BuildLevel1() => BuildLevel(Level1Def(), 1);
        public static bool BuildLevel2() => BuildLevel(Level2Def(), 2);
        public static bool BuildLevel3() => BuildLevel(Level3Def(), 3);

        /// <summary>依序建開始大廳和三關（Build Settings 排在 0、1、2、3），最後打開大廳。</summary>
        public static bool BuildAll()
        {
            bool ok = BuildLobby() && BuildLevel1() && BuildLevel2() && BuildLevel3();
            if (ok) EditorSceneManager.OpenScene(LobbyPath);
            return ok;
        }

        public const string LobbyPath = SceneDir + "/Lobby.unity";

        /// <summary>
        /// 3D 文字（TextMeshPro，向量字，VR 裡任何距離都清楚）。字型在執行時由 ForestFonts 換成遊戲內建的中文字。
        /// size 是字級（跟 rich text 的 &lt;size=&gt; 同單位）；scale 是物件縮放。
        /// </summary>
        /// <summary>拿掉 XR Origin 範例裡的跳躍功能（這個遊戲不需要跳）。</summary>
        static void RemoveJump(GameObject rig)
        {
            foreach (var mb in rig.GetComponentsInChildren<MonoBehaviour>(true))
                if (mb != null && mb.GetType().Name.Contains("Jump"))
                    Object.DestroyImmediate(mb);
        }

        static TextMeshPro Tmp(Transform par, string n, float size, Color col, string text, TextAlignmentOptions align, float scale)
        {
            var go = new GameObject(n);
            go.transform.SetParent(par, false);
            go.transform.localScale = Vector3.one * scale;
            var t = go.AddComponent<TextMeshPro>();
            t.richText = true;
            t.fontSize = size;
            t.color = col;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.rectTransform.sizeDelta = Vector2.zero;
            t.lineSpacing = 12f;
            t.text = text;
            return t;
        }

        /// <summary>
        /// 開始大廳：玩家面前一塊巨大石板寫遊戲簡介，石板前坐著大招財貓，貓前面有投錢箱。
        /// 右前方小桌上放硬幣，拿一枚投進錢箱就進第一關。
        /// </summary>
        public static bool BuildLobby()
        {
            Directory.CreateDirectory(SceneDir);
            Directory.CreateDirectory(MatDir);
            AssetDatabase.Refresh();
            mats.Clear();
            LowPolyMeshes.ClearCache();
            cube = LowPolyMeshes.Box();
            quad = Primitive(PrimitiveType.Quad);
            blob = LowPolyMeshes.Blob(9, 6);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var rng = new System.Random(20261218);
            Vector3 center = new Vector3(0f, 0f, 3f);
            float hillR = 30f;

            // ---------------------------------------------------------- 夜空與光（跟關卡一樣）
            var env = new GameObject("Environment").transform;
            var sun = new GameObject("Moon").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(0.62f, 0.72f, 1f);
            sun.intensity = 0.45f;
            sun.shadows = LightShadows.None;
            sun.transform.SetParent(env);
            sun.transform.rotation = Quaternion.Euler(32f, 200f, 0f);
            RenderSettings.sun = sun;
            var sky = SkyMaterial();
            if (sky != null) RenderSettings.skybox = sky;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.24f, 0.28f, 0.46f);
            RenderSettings.ambientEquatorColor = new Color(0.2f, 0.22f, 0.36f);
            RenderSettings.ambientGroundColor = new Color(0.08f, 0.09f, 0.11f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.08f, 0.1f, 0.2f);
            RenderSettings.fogStartDistance = 22f;
            RenderSettings.fogEndDistance = 90f;

            var ground = Part("Ground", env, PrimitiveType.Plane, center, Vector3.one * 12f, Toon("Moss", new Color(0.36f, 0.5f, 0.34f), 0f, null, 0.15f), true);
            ground.isStatic = true;
            // 腳下的石板廣場
            var stoneA = Lit("StoneSlabA", new Color(0.64f, 0.62f, 0.58f));
            var stoneB = Lit("StoneSlabB", new Color(0.56f, 0.55f, 0.52f));
            var plaza = new GameObject("Plaza").transform;
            plaza.SetParent(env);
            for (int x = -3; x <= 3; x++)
                for (int z = -2; z <= 5; z++)
                    Box("Slab", plaza, new Vector3(x * 0.9f, 0.025f, z * 0.9f + 0.6f), new Vector3(0.86f, 0.05f, 0.86f), (x + z) % 3 == 0 ? stoneB : stoneA);
            // 石板廣場的地面碰撞（石板表面在 y = 0.05，硬幣掉下來才不會穿進石板裡看不到）
            var plazaFloor = new GameObject("PlazaFloor").AddComponent<BoxCollider>();
            plazaFloor.transform.SetParent(plaza, false);
            plazaFloor.center = new Vector3(0f, -0.15f, 1.95f);
            plazaFloor.size = new Vector3(7 * 0.9f, 0.4f, 8 * 0.9f);

            // ---------------------------------------------------------- 巨大石板（遊戲簡介）
            var slab = new GameObject("IntroStone").transform;
            slab.SetParent(env);
            slab.position = new Vector3(0f, 0f, 6.2f);
            var rock = Toon("SacredRock", new Color(0.56f, 0.57f, 0.6f), 2.6f, null, 0.4f);
            var rockDark = Toon("SacredRockDark", new Color(0.44f, 0.45f, 0.5f), 2.2f, null, 0.3f);
            var moss = Toon("LanternMoss", new Color(0.42f, 0.56f, 0.34f));
            Box("Plinth", slab, new Vector3(0f, 0.3f, 0f), new Vector3(5.4f, 0.6f, 1.4f), rockDark, true);
            Box("Stone", slab, new Vector3(0f, 3.25f, 0f), new Vector3(4.6f, 5.3f, 0.55f), rock, true);
            Box("Face", slab, new Vector3(0f, 3.25f, -0.28f), new Vector3(4.1f, 4.8f, 0.04f), Toon("RockFace", new Color(0.66f, 0.67f, 0.7f), 0f, new Color(0.06f, 0.06f, 0.08f), 0.2f));
            Shape(slab, "MossTop", LowPolyMeshes.Blob(9, 6), moss, new Vector3(-0.8f, 5.92f, 0f), new Vector3(2.2f, 0.3f, 0.7f));
            Shape(slab, "MossFoot", LowPolyMeshes.Blob(9, 6), moss, new Vector3(1.9f, 0.62f, -0.6f), new Vector3(1.2f, 0.22f, 0.4f));
            var rope = Toon("Rope", new Color(0.9f, 0.8f, 0.55f));
            Shape(slab, "Shimenawa", LowPolyMeshes.Blob(9, 6), rope, new Vector3(0f, 5.45f, 0f), new Vector3(4.9f, 0.16f, 0.75f));
            var paper = Toon("Shide", new Color(0.98f, 0.97f, 0.94f), 1.2f, new Color(0.15f, 0.15f, 0.14f), 0.1f);
            for (int i = -2; i <= 2; i++)
                Box("Shide", slab, new Vector3(i * 0.9f, 5.25f, -0.4f), new Vector3(0.1f, 0.32f, 0.012f), paper);

            var ink = new Color(0.16f, 0.12f, 0.14f);
            TextMeshPro Txt(Transform par, string n, Color col, string text) => Tmp(par, n, 64, col, text, TextAlignmentOptions.Center, 0.01f);
            var face = new GameObject("TextFace").transform;
            face.SetParent(slab, false);
            face.localPosition = new Vector3(0f, 3.95f, -0.31f);   // 字放在石板上半部，招財貓擋不到
            var block = new GameObject("TextBlock").transform;
            block.SetParent(face, false);
            var intro = Txt(block, "Intro", ink,
                "<size=120><color=#9e2e1f>點燈人</color></size>\n\n" +
                "夜裡的森林參道，石像裡睡著守護神獸。\n" +
                "雙手各拿一根蠟燭，慢慢走到神社，\n" +
                "用燭火點亮沿路的石像，召集夥伴。\n\n" +
                "<color=#9e2e1f>把桌上的硬幣投進招財貓前的投錢箱，開始旅程</color>");

            // ---------------------------------------------------------- 招財貓（坐在石台上，面向玩家）
            var catBase = new GameObject("ManekiNeko").transform;
            catBase.SetParent(env);
            catBase.position = new Vector3(0f, 0f, 4.5f);
            Box("Pedestal", catBase, new Vector3(0f, 0.3f, 0f), new Vector3(1.2f, 0.6f, 1.0f), rockDark, true);
            Box("Cushion", catBase, new Vector3(0f, 0.64f, 0f), new Vector3(1.0f, 0.08f, 0.85f), Toon("Zabuton", new Color(0.78f, 0.22f, 0.2f)));
            var cat = new GameObject("Cat").transform;
            cat.SetParent(catBase, false);
            cat.localPosition = new Vector3(0f, 0.68f, 0f);
            cat.localRotation = Quaternion.Euler(0f, 180f, 0f);
            cat.localScale = Vector3.one * 2.6f;
            ManekiNeko(cat);
            var catLight = new GameObject("CatLight").AddComponent<Light>();
            catLight.transform.SetParent(catBase, false);
            catLight.transform.localPosition = new Vector3(0f, 2.4f, -1.4f);
            catLight.type = LightType.Point; catLight.range = 6f; catLight.intensity = 1.4f; catLight.color = new Color(1f, 0.85f, 0.65f); catLight.shadows = LightShadows.None;

            // ---------------------------------------------------------- 投錢箱（賽錢箱）
            var wood = Lit("ShrineWood", new Color(0.55f, 0.36f, 0.24f));
            var woodDark = Lit("SaisenDark", new Color(0.18f, 0.12f, 0.09f));
            var boxRoot = new GameObject("OfferingBox").transform;
            boxRoot.SetParent(env);
            boxRoot.position = new Vector3(0f, 0f, 3.3f);
            Box("Body", boxRoot, new Vector3(0f, 0.36f, 0f), new Vector3(1.0f, 0.72f, 0.55f), wood, true);
            Box("Opening", boxRoot, new Vector3(0f, 0.725f, 0f), new Vector3(0.88f, 0.02f, 0.44f), woodDark);
            for (int i = -2; i <= 2; i++)
            {
                var slat = Box("Slat", boxRoot, new Vector3(0f, 0.76f, i * 0.09f), new Vector3(0.9f, 0.03f, 0.06f), wood);
                slat.transform.localRotation = Quaternion.Euler(35f, 0f, 0f);
            }
            Box("Rim", boxRoot, new Vector3(0f, 0.75f, -0.27f), new Vector3(1.04f, 0.06f, 0.04f), wood);
            Box("Rim", boxRoot, new Vector3(0f, 0.75f, 0.27f), new Vector3(1.04f, 0.06f, 0.04f), wood);
            var label = new GameObject("LabelFace").transform;
            label.SetParent(boxRoot, false);
            label.localPosition = new Vector3(0f, 0.4f, -0.285f);
            var boxLabel = Txt(label, "Saisen", new Color(0.98f, 0.92f, 0.75f), "投錢箱");
            boxLabel.transform.localScale = Vector3.one * 0.016f;
            var slot = new GameObject("CoinSlot");
            slot.transform.SetParent(boxRoot, false);
            slot.transform.localPosition = new Vector3(0f, 0.88f, 0f);
            var slotCol = slot.AddComponent<BoxCollider>();
            slotCol.size = new Vector3(1.0f, 0.34f, 0.6f);
            slot.AddComponent<OfferingBox>();
            var sparkles = Sparkles("OfferSparkles", boxRoot, new Vector3(0f, 1.0f, 0f), 80, 1.2f);

            // ---------------------------------------------------------- 放硬幣的小桌（玩家右前方）
            var table = new GameObject("CoinTable").transform;
            table.SetParent(env);
            table.position = new Vector3(0.85f, 0f, 1.5f);
            var tw = Lit("TableWood", new Color(0.62f, 0.42f, 0.28f));
            Box("Top", table, new Vector3(0f, 0.83f, 0f), new Vector3(0.5f, 0.04f, 0.4f), tw, true);
            Box("Cloth", table, new Vector3(0f, 0.852f, 0f), new Vector3(0.42f, 0.004f, 0.32f), Toon("Zabuton", new Color(0.78f, 0.22f, 0.2f)));
            foreach (float x in new[] { -0.21f, 0.21f })
                foreach (float z in new[] { -0.16f, 0.16f })
                    Box("Leg", table, new Vector3(x, 0.405f, z), new Vector3(0.04f, 0.81f, 0.04f), tw);
            var tableCol = table.gameObject.AddComponent<BoxCollider>();   // 整張桌子的碰撞箱
            tableCol.center = new Vector3(0f, 0.425f, 0f);
            tableCol.size = new Vector3(0.5f, 0.85f, 0.4f);

            // ---------------------------------------------------------- 玩家（跟關卡同一套 XR Origin、手模型）
            var startPoint = new GameObject("StartPoint").transform;
            startPoint.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var originPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(XROriginPrefab);
            if (originPrefab == null) { Debug.LogError("[點燈人] 找不到 XR Origin 預製物：" + XROriginPrefab); return false; }
            var rig = (GameObject)PrefabUtility.InstantiatePrefab(originPrefab);
            rig.transform.SetPositionAndRotation(startPoint.position, startPoint.rotation);
            RemoveJump(rig);
            var xrOrigin = rig.GetComponent<XROrigin>();
            var cam = xrOrigin != null && xrOrigin.Camera != null ? xrOrigin.Camera.transform : rig.GetComponentInChildren<Camera>().transform;
            var camComp = cam.GetComponent<Camera>();
            camComp.clearFlags = CameraClearFlags.Skybox;
            camComp.farClipPlane = 120f;
            var simPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SimulatorPrefab);
            if (simPrefab != null) ((GameObject)PrefabUtility.InstantiatePrefab(simPrefab)).SetActive(false);
            var player = new GameObject("ForestLantern_Player").transform;
            var posture = player.gameObject.AddComponent<SidePosture>();
            posture.head = cam;
            posture.leftHand = FindDeep(rig.transform, "Left Controller");
            posture.rightHand = FindDeep(rig.transform, "Right Controller");
            foreach (var t in rig.GetComponentsInChildren<Transform>(true))
                if (t.name == "Left Controller Visual" || t.name == "Right Controller Visual" || t.name == "Pinch_Pointer_LOD0")
                    t.gameObject.SetActive(false);
            BuildHands(player, posture);

            // 硬幣（日本五円：金色、中間有孔）
            var coins = new GameObject("Coins").transform;
            var coinGold = Toon("CoinGold", new Color(1f, 0.82f, 0.35f), 1.2f, new Color(0.25f, 0.18f, 0.04f), 0.6f);
            var coinHole = Toon("CoinHole", new Color(0.3f, 0.12f, 0.1f), 0f, null, 0f);
            var coinSpots = new[] { new Vector3(-0.12f, 0f, -0.07f), new Vector3(0f, 0f, -0.09f), new Vector3(0.12f, 0f, -0.06f), new Vector3(-0.07f, 0f, 0.07f), new Vector3(0.08f, 0f, 0.08f) };
            foreach (var off in coinSpots)
            {
                var c = new GameObject("Coin");
                c.transform.SetParent(coins);
                c.transform.SetPositionAndRotation(table.position + new Vector3(0f, 0.862f, 0f) + off, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
                Shape(c.transform, "Disc", LowPolyMeshes.Frustum(16, 0.024f, 0.024f, 0.004f), coinGold, Vector3.zero, Vector3.one);
                Shape(c.transform, "Hole", LowPolyMeshes.Frustum(10, 0.006f, 0.006f, 0.0045f), coinHole, new Vector3(0f, -0.0002f, 0f), Vector3.one);
                var bc = c.AddComponent<BoxCollider>();
                bc.size = new Vector3(0.048f, 0.012f, 0.048f);
                bc.center = new Vector3(0f, 0.002f, 0f);
                c.AddComponent<Coin>().posture = posture;
            }

            // 活動範圍：小廣場（招財貓和石板前面）
            var keeper = new GameObject("LobbyBounds").AddComponent<PathKeeper>();
            keeper.points = new[] { new Vector3(-1.2f, 0f, 1f), new Vector3(1.2f, 0f, 1f) };
            keeper.halfWidth = 1.9f;
            keeper.origin = xrOrigin;

            var lobby = new GameObject("LobbyGame").AddComponent<LobbyGame>();
            lobby.firstLevel = Path.GetFileNameWithoutExtension(Level1Path);
            lobby.origin = xrOrigin;
            lobby.box = slotCol;
            lobby.beckon = cat.GetComponentInChildren<Beckon>();
            lobby.sparkles = sparkles;
            lobby.coinCinematic = AssetDatabase.LoadAssetAtPath<VideoClip>(Root + "/Cinematics/coin_portal.mp4");
            if (lobby.coinCinematic == null) Debug.LogWarning("[點燈人] 找不到投幣過場影片 " + Root + "/Cinematics/coin_portal.mp4");
            lobby.texts = new[] { intro, boxLabel };
            lobby.textBlock = block;
            lobby.textArea = new Vector2(3.8f, 2.3f);

            // 第一次拿硬幣的操作提示（跟關卡的蠟燭一樣：手把圖示＋按握把鍵動畫）
            var coinHint = new GameObject("GripHint_Coin", typeof(RectTransform));
            coinHint.transform.SetParent(table, false);
            var gh = coinHint.AddComponent<GripHint>();
            gh.target = table;
            gh.posture = posture;
            gh.side = SidePosture.Side.Right;
            gh.height = 1.12f;   // 從地面算：桌面上方約 25 公分

            // ---------------------------------------------------------- 氛圍：石燈籠、櫻花、山、星空、螢火蟲
            foreach (var (pos, light) in new[] { (new Vector3(-2.3f, 0f, 3.4f), true), (new Vector3(2.3f, 0f, 3.4f), true), (new Vector3(-3.4f, 0f, 6.2f), false), (new Vector3(3.4f, 0f, 6.2f), false) })
                StoneLantern(env, pos, 1.1f, true, light);
            var forest = new GameObject("Forest").transform;
            forest.SetParent(env);
            for (int i = 0, placed = 0; i < 400 && placed < 46; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                float rr = 6.5f + (float)rng.NextDouble() * 16f;
                var pos = center + new Vector3(Mathf.Cos(a) * rr, 0f, Mathf.Sin(a) * rr);
                if (pos.z < 9f && Mathf.Abs(pos.x) < 4.5f && pos.z > -4f) continue;   // 廣場和石板前留空
                placed++;
                float k = (float)rng.NextDouble();
                if (k < 0.4f) Sakura(forest, pos, 0.9f + (float)rng.NextDouble() * 0.4f, rng);
                else if (k < 0.75f) Cedar(forest, pos, 0.8f + (float)rng.NextDouble() * 0.6f, rng);
                else RoundTree(forest, pos, 0.7f + (float)rng.NextDouble() * 0.5f, rng);
            }
            for (int i = 0; i < 14; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                var pos = center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (5f + (float)rng.NextDouble() * 2f);
                if (pos.z < 7.5f && Mathf.Abs(pos.x) < 3.8f) continue;
                if ((i & 1) == 0) Hydrangea(forest, pos, rng); else Bush(forest, pos, 0.6f, rng);
            }
            Mountains(env, rng, center, hillR);
            Stars(env, center);
            var fx = new GameObject("Ambience").transform;
            fx.SetParent(env);
            Fireflies(fx, center, new Vector3(16f, 0f, 16f));
            Petals(fx, center, new Vector3(16f, 0f, 16f));

            BuildPostFx(cam);
            MarkStatic(env);

            EditorSceneManager.SaveScene(scene, LobbyPath);
            AddToBuildSettings(LobbyPath, 0);
            AssetDatabase.SaveAssets();
            Debug.Log("[點燈人] 開始大廳已建立：" + LobbyPath);
            return true;
        }

        static bool BuildLevel(LevelDef def, int buildIndex)
        {
            Directory.CreateDirectory(SceneDir);
            Directory.CreateDirectory(MatDir);
            AssetDatabase.Refresh();
            mats.Clear();
            LowPolyMeshes.ClearCache();
            cube = LowPolyMeshes.Box();
            quad = Primitive(PrimitiveType.Quad);
            blob = LowPolyMeshes.Blob(9, 6);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var rng = new System.Random(def.seed);
            var route = def.route;
            float goalD = route.Length - 0.9f;   // 終點就在神社樓梯前
            Vector3 endPos = route.At(route.Length), endTan = route.Tangent(route.Length);
            Vector3 shrinePos = endPos + endTan * 3f;
            var rb = route.Bounds;
            rb.Encapsulate(shrinePos);
            Vector3 center = new Vector3(rb.center.x, 0f, rb.center.z);
            float extent = 0f;
            foreach (var p in route.P) extent = Mathf.Max(extent, (new Vector3(p.x, 0f, p.z) - center).magnitude);
            extent = Mathf.Max(extent, (shrinePos - center).magnitude);
            float hillR = Mathf.Max(33f, extent + 15f);

            // ---------------------------------------------------------- 天空與光
            var env = new GameObject("Environment").transform;
            // 全夜晚：柔和的藍色月光＋燈籠暖光，治癒不恐怖
            var sun = new GameObject("Moon").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(0.62f, 0.72f, 1f);
            sun.intensity = 0.45f;
            sun.shadows = LightShadows.None;   // Quest：不開即時陰影
            sun.transform.SetParent(env);
            sun.transform.rotation = Quaternion.Euler(32f, 200f, 0f);
            RenderSettings.sun = sun;

            var sky = SkyMaterial();
            if (sky != null) RenderSettings.skybox = sky;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.24f, 0.28f, 0.46f);
            RenderSettings.ambientEquatorColor = new Color(0.2f, 0.22f, 0.36f);
            RenderSettings.ambientGroundColor = new Color(0.08f, 0.09f, 0.11f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.08f, 0.1f, 0.2f);
            RenderSettings.fogStartDistance = 22f;
            RenderSettings.fogEndDistance = 90f + Mathf.Max(0f, extent - 22f);

            // ---------------------------------------------------------- 地面與參道
            var ground = Part("Ground", env, PrimitiveType.Plane, center, Vector3.one * 20f, Toon("Moss", new Color(0.36f, 0.5f, 0.34f), 0f, null, 0.15f), true);
            ground.isStatic = true;

            var path = new GameObject("Sando").transform;
            path.SetParent(env);
            string mk = "L" + def.number + "_";
            float gh = (PathWidth + 1.4f) * 0.5f;
            Shape(path, "Gravel", LowPolyMeshes.Ribbon(mk + "Gravel", route.Offset(-gh), route.Offset(gh), 0f, 0.02f), Lit("Gravel", new Color(0.8f, 0.76f, 0.68f)), Vector3.zero, Vector3.one);
            var stoneA = Lit("StoneSlabA", new Color(0.64f, 0.62f, 0.58f));
            var stoneB = Lit("StoneSlabB", new Color(0.56f, 0.55f, 0.52f));
            int k = 0;
            for (float d = 0.5f; d < route.Length; d += 0.9f, k++)
            {
                float jitter = (float)(rng.NextDouble() - 0.5) * 0.06f;
                var slab = Box("Slab", path, route.Side(d, jitter) + Vector3.up * 0.035f, new Vector3(PathWidth - 0.15f, 0.05f, 0.8f), k % 3 == 1 ? stoneB : stoneA);
                slab.transform.rotation = route.Rotation(d) * Quaternion.Euler(0f, (float)(rng.NextDouble() - 0.5) * 1.5f, 0f);
            }
            // 參道兩側的低石緣（沿著彎道連續）
            var curb = Lit("Curb", new Color(0.5f, 0.5f, 0.47f));
            float cIn = PathWidth * 0.5f + 0.69f, cOut = PathWidth * 0.5f + 0.81f;
            Shape(path, "Curb_L", LowPolyMeshes.Ribbon(mk + "CurbL", route.Offset(-cOut), route.Offset(-cIn), 0f, 0.12f), curb, Vector3.zero, Vector3.one);
            Shape(path, "Curb_R", LowPolyMeshes.Ribbon(mk + "CurbR", route.Offset(cIn), route.Offset(cOut), 0f, 0.12f), curb, Vector3.zero, Vector3.one);

            // 看不見的邊界：沿著參道兩側，讓玩家留在參道上
            var bounds = new GameObject("Bounds").transform;
            bounds.SetParent(env);
            foreach (float s in new[] { -2.6f, 2.6f })
            {
                var line = route.Offset(s);
                for (int i = 0; i + 4 < line.Count; i += 4) BlockerBetween("Bound", bounds, line[i], line[i + 4]);
                BlockerBetween("Bound", bounds, line[line.Count - 1 - (line.Count - 1) % 4], line[line.Count - 1]);
            }
            BlockerBetween("Bound_Back", bounds, route.Side(-0.2f, -2.7f), route.Side(-0.2f, 2.7f));
            // 入口鳥居的空氣牆：沒拿蠟燭不能進步道，進了步道不能再退出鳥居
            var gate = new GameObject("ToriiGate").AddComponent<ToriiGate>();
            gate.transform.SetPositionAndRotation(route.At(def.torii[0]), route.Rotation(def.torii[0]));
            BlockerBetween("Bound_Front", bounds, route.Side(route.Length + 0.1f, -2.7f), route.Side(route.Length + 0.1f, 2.7f));

            // ---------------------------------------------------------- 鳥居
            for (int i = 0; i < def.torii.Length; i++)
                Torii(env, route.At(def.torii[i]), i == 0 ? 1f : 0.9f, route.Rotation(def.torii[i]));

            // ---------------------------------------------------------- 三座石像的位置（先算，其他東西避開）
            var statuePos = new List<Vector3>();
            foreach (var sd in def.statues) { statuePos.Add(route.Side(sd.d, sd.side * 2.25f)); statuePos.Add(route.Side(sd.d - 0.1f, sd.side * 1.45f)); }
            bool NearStatue(Vector3 p, float r) { foreach (var s in statuePos) if ((s - p).sqrMagnitude < r * r) return true; return false; }
            bool NearTorii(float d) { foreach (var t in def.torii) if (Mathf.Abs(t - d) < 1.2f) return true; return false; }

            // ---------------------------------------------------------- 石燈籠（兩側）
            var lanterns = new GameObject("StoneLanterns").transform;
            lanterns.SetParent(env);
            int li = 0;
            for (float d = 9f; d <= goalD - 3f; d += 4.5f, li++)
            {
                if (NearTorii(d)) continue;
                bool withLight = li % 2 == 0;   // 隔一對放點光，其餘只有發光窗，省效能
                foreach (float s in new[] { -1.95f, 1.95f })
                {
                    Vector3 p = route.Side(d, s);
                    if (route.DistanceTo(p) < 1.85f || NearStatue(p, 1.2f)) continue;
                    StoneLantern(lanterns, p, 1f, true, withLight).transform.rotation = route.Rotation(d);
                }
            }

            // ---------------------------------------------------------- 樹林
            var forest = new GameObject("Forest").transform;
            forest.SetParent(env);
            int treeTarget = Mathf.RoundToInt(95f * route.Length / 39f);
            float treeMax = hillR - 6f;
            for (int i = 0, placed = 0; i < treeTarget * 12 && placed < treeTarget; i++)
            {
                var pos = new Vector3(rb.min.x - 26f + (float)rng.NextDouble() * (rb.size.x + 52f), 0f, rb.min.z - 12f + (float)rng.NextDouble() * (rb.size.z + 30f));
                float dist = route.DistanceTo(pos);
                if (dist < 4.2f || dist > 26f || (pos - center).magnitude > treeMax) continue;
                if ((pos - shrinePos).magnitude < 9f) continue;   // 神社前留空
                placed++;
                float r = (float)rng.NextDouble();
                float near = dist < 8f ? 1f : 0f;
                if (r < 0.45f) Cedar(forest, pos, 0.8f + (float)rng.NextDouble() * 0.6f, rng);
                else if (r < 0.45f + 0.3f + near * 0.15f) Sakura(forest, pos, 0.8f + (float)rng.NextDouble() * 0.4f, rng);
                else RoundTree(forest, pos, 0.7f + (float)rng.NextDouble() * 0.5f, rng);
            }
            // 參道邊的櫻花，讓玩家走在花下
            for (float d = 7f; d <= goalD - 2f; d += 6.5f)
            {
                foreach (var (dd, s) in new[] { (d + 1.5f, -3.6f), (d - 1.2f, 3.6f) })
                {
                    Vector3 p = route.Side(dd, s);
                    if (route.DistanceTo(p) < 3.3f || NearStatue(p, 1.6f) || NearTorii(dd)) continue;
                    Sakura(forest, p, 1f, rng);
                }
            }
            // 灌木、苔石、紫陽花
            int bushTarget = Mathf.RoundToInt(60f * route.Length / 39f);
            for (int i = 0, placed = 0; i < bushTarget * 6 && placed < bushTarget; i++)
            {
                float side = rng.NextDouble() < 0.5 ? -1f : 1f;
                float d = 1f + (float)rng.NextDouble() * (goalD + 1f);
                var pos = route.Side(d, side * (2.9f + (float)rng.NextDouble() * 3f));
                if (route.DistanceTo(pos) < 2.8f || NearStatue(pos, 1f) || (pos - shrinePos).magnitude < 6f) continue;
                placed++;
                float r = (float)rng.NextDouble();
                if (r < 0.45f) Bush(forest, pos, 0.5f + (float)rng.NextDouble() * 0.5f, rng);
                else if (r < 0.75f) Hydrangea(forest, pos, rng);
                else MossRock(forest, pos, 0.3f + (float)rng.NextDouble() * 0.5f, rng);
            }

            // ---------------------------------------------------------- 終點：神社、石燈籠
            var shrineRot = Quaternion.LookRotation(endTan, Vector3.up);
            var shrineRoot = Shrine(env, shrinePos);
            shrineRoot.rotation = shrineRot;
            ShrineEggs(shrineRoot, def.number);
            Vector3 goalPos = route.At(goalD);
            Quaternion goalRot = route.Rotation(goalD);
            var goalLantern = StoneLantern(env, goalPos + route.Right(goalD) * 1.95f - route.Tangent(goalD) * 0.3f, 1.35f, false, true);
            goalLantern.transform.rotation = goalRot;
            var shrine = goalLantern.AddComponent<GoalShrine>();
            shrine.lanternWindow = goalLantern.transform.Find("Window").GetComponent<Renderer>();
            shrine.lanternLight = goalLantern.GetComponentInChildren<Light>(true);
            shrine.lanternLight.range = 7f;
            shrine.halo = goalLantern.transform.Find("LanternHalo").GetComponent<Renderer>();
            var bob = shrine.lanternLight.GetComponent<Bobbing>();
            if (bob != null) Object.DestroyImmediate(bob);
            shrine.spirit = null;   // 精靈由三座石像喚出，結算時聚到這裡
            shrine.sparkles = Sparkles("GoalSparkles", goalLantern.transform, new Vector3(0f, 1.4f, 0f), 60, 1.2f);

            var goalZone = new GameObject("GoalZone");
            goalZone.transform.SetParent(env);
            goalZone.transform.SetPositionAndRotation(goalPos + Vector3.up * 1.2f, goalRot);
            goalZone.AddComponent<BoxCollider>().size = new Vector3(5f, 2.6f, 1.6f);
            goalZone.AddComponent<GoalZone>();
            Part("GoalGlow", env, PrimitiveType.Cylinder, goalPos + Vector3.up * 0.065f, new Vector3(1.6f, 0.004f, 1.6f), Unlit("GoalGlow", new Color(1f, 0.88f, 0.6f)), false);

            // ---------------------------------------------------------- 三座石像（自己點燈，精靈跳下來陪玩家走）
            var statueRoot = new GameObject("Statues").transform;
            statueRoot.SetParent(env);
            var statues = new StoneStatue[def.statues.Length];
            for (int i = 0; i < statues.Length; i++)
            {
                var sd = def.statues[i];
                statues[i] = Statue(statueRoot, sd.kind, sd.name, route.At(sd.d), route.Tangent(sd.d), sd.side, FollowOffset(i));
            }

            // ---------------------------------------------------------- 四周的山（邊界）、星空、氛圍
            Mountains(env, rng, center, hillR);
            Stars(env, center);
            var fx = new GameObject("Ambience").transform;
            fx.SetParent(env);
            var area = new Vector3(rb.size.x + 10f, 0f, rb.size.z + 10f);
            var fireflies = Fireflies(fx, center, area);
            var petals = Petals(fx, center, area);

            // ---------------------------------------------------------- 風
            var wind = new GameObject("Wind").AddComponent<Wind>();
            wind.mode = def.wind;
            wind.direction = new Vector3(1f, 0f, 0.3f);
            wind.breezeStrength = def.breeze;
            wind.breezeVariation = def.breeze > 0f ? 0.12f : 0f;
            wind.gustStrength = def.gust;
            wind.gustInterval = def.gustInterval;
            wind.swayTolerance = def.swayTolerance;
            if (def.wind != Wind.Mode.None)
            {
                var wfx = wind.gameObject.AddComponent<WindFx>();
                wfx.wind = wind;
                wfx.blown = new[] { fireflies, petals };
                wfx.streaks = WindStreaks(wind.transform);
                BuildWindPrompt();
            }

            // ---------------------------------------------------------- 玩家
            var startPoint = new GameObject("StartPoint").transform;
            // 開場直接面對第一座鳥居（跟投幣過場最後穿過鳥居接起來）
            Vector3 toTorii = route.At(def.torii[0]) - Vector3.zero; toTorii.y = 0f;
            if (toTorii.sqrMagnitude < 0.01f) toTorii = Vector3.forward;
            startPoint.SetPositionAndRotation(Vector3.zero, Quaternion.LookRotation(toTorii.normalized, Vector3.up));

            var originPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(XROriginPrefab);
            if (originPrefab == null) { Debug.LogError("[點燈人] 找不到 XR Origin 預製物：" + XROriginPrefab); return false; }
            var rig = (GameObject)PrefabUtility.InstantiatePrefab(originPrefab);
            rig.transform.SetPositionAndRotation(startPoint.position, startPoint.rotation);
            RemoveJump(rig);
            var xrOrigin = rig.GetComponent<XROrigin>();
            var cam = xrOrigin != null && xrOrigin.Camera != null ? xrOrigin.Camera.transform : rig.GetComponentInChildren<Camera>().transform;
            var camComp = cam.GetComponent<Camera>();
            camComp.clearFlags = CameraClearFlags.Skybox;
            camComp.farClipPlane = Mathf.Max(120f, hillR + 70f);

            var simPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SimulatorPrefab);
            if (simPrefab != null)
            {
                var sim = (GameObject)PrefabUtility.InstantiatePrefab(simPrefab);
                sim.SetActive(false);   // LanternGame 沒偵測到頭顯才打開
            }
            else Debug.LogWarning("[點燈人] 找不到 XR Interaction Simulator，沒戴頭顯時無法用鍵鼠測試。");

            var player = new GameObject("ForestLantern_Player").transform;
            var posture = player.gameObject.AddComponent<SidePosture>();
            posture.head = cam;
            posture.leftHand = FindDeep(rig.transform, "Left Controller");
            posture.rightHand = FindDeep(rig.transform, "Right Controller");
            // 手把模型換成「手拿蠟燭」：把原本的手把外觀藏起來（射線保留，結算頁按鈕還要用）
            foreach (var t in rig.GetComponentsInChildren<Transform>(true))
                if (t.name == "Left Controller Visual" || t.name == "Right Controller Visual" || t.name == "Pinch_Pointer_LOD0")
                    t.gameObject.SetActive(false);

            var probe = new GameObject("HeadProbe");
            probe.transform.SetParent(cam, false);
            probe.AddComponent<SphereCollider>().radius = 0.12f;
            probe.AddComponent<HeadProbe>();

            CandleTable(env);
            var left = BuildCandle(player, "Candle_Left", SidePosture.Side.Left, posture);
            var right = BuildCandle(player, "Candle_Right", SidePosture.Side.Right, posture);
            BuildHands(player, posture);
            BuildGripHint(env, left);
            BuildGripHint(env, right);

            var game = new GameObject("LanternGame").AddComponent<LanternGame>();
            game.levelNumber = def.number;
            game.levelTitle = def.title;
            game.nextScene = def.nextScene;
            game.spiritName = string.Join("、", System.Array.ConvertAll(def.statues, x => x.name));
            game.statues = statues;
            game.trainedParts = "肩胛穩定（斜方肌下束、前鋸肌）\n軀幹直立（豎脊肌、腹斜肌）";
            game.compensationLimit = def.compensationLimit;
            game.posture = posture;
            game.leftCandle = left;
            game.rightCandle = right;
            game.origin = xrOrigin;
            game.startPoint = startPoint;
            game.goal = shrine;

            game.firstScene = Path.GetFileNameWithoutExtension(Level1Path);

            // 空氣牆：離開參道就推回來（搖桿移動、真的走路都有效）
            var keeper = new GameObject("PathKeeper").AddComponent<PathKeeper>();
            var pts = new List<Vector3>();
            for (int i = 0; i < route.P.Count; i += 4) pts.Add(route.P[i]);
            pts.Add(route.P[route.P.Count - 1]);
            keeper.points = pts.ToArray();
            keeper.halfWidth = 2.0f;
            keeper.origin = xrOrigin;

            // 結算頁的按鈕要能用手把射線點：XR 的 UI 事件系統
            var es = new GameObject("EventSystem");
            es.AddComponent<UnityEngine.EventSystems.EventSystem>();
            es.AddComponent<UnityEngine.XR.Interaction.Toolkit.UI.XRUIInputModule>();

            BuildHud(game);
            game.tutorial = BuildTutorial(env, game, RockPos, startPoint.position, "<b>第 " + def.number + " 關　" + def.title + "</b>", def.boardHint);
            BuildPostFx(cam);
            MarkStatic(env);

            Directory.CreateDirectory(Path.GetDirectoryName(def.path));
            EditorSceneManager.SaveScene(scene, def.path);
            AddToBuildSettings(def.path, buildIndex);
            AssetDatabase.SaveAssets();
            Debug.Log("[點燈人] 第 " + def.number + " 關已建立：" + def.path);
            return true;
        }

        static void BlockerBetween(string name, Transform parent, Vector3 a, Vector3 b)
        {
            a.y = b.y = 0f;
            Vector3 d = b - a;
            if (d.sqrMagnitude < 1e-4f) return;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation((a + b) * 0.5f + Vector3.up * 1.5f, Quaternion.LookRotation(d.normalized, Vector3.up));
            go.AddComponent<BoxCollider>().size = new Vector3(0.2f, 3f, d.magnitude + 0.3f);
        }

        /// <summary>風的白色細線：跟著玩家，風越大越多，大風前會先變多（預兆）。</summary>
        static ParticleSystem WindStreaks(Transform parent)
        {
            var go = new GameObject("WindStreaks");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.07f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.8f, 0.88f, 1f, 0.5f), new Color(1f, 1f, 1f, 0.7f));
            main.maxParticles = 200;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 0f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(10f, 2.5f, 10f);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = 6f; vel.y = 0f; vel.z = 1.8f;
            var col = ps.colorOverLifetime; col.enabled = true; col.color = FadeInOut(Color.white);
            SetGlowRenderer(ps, GlowMat("WindStreak", new Color(0.8f, 0.9f, 1f) * 0.8f, false, 1.4f));
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.lengthScale = 2f; r.velocityScale = 0.25f;
            return ps;
        }

        // ================================================================ 蠟燭與 HUD

        static Candle BuildCandle(Transform parent, string name, SidePosture.Side side, SidePosture posture)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent);
            var brass = Lit("Brass", new Color(0.78f, 0.6f, 0.32f), 0.6f, 0.55f);
            var wax = Lit("Wax", new Color(0.97f, 0.93f, 0.86f), 0f, 0.35f);
            var wick = Lit("Wick", new Color(0.12f, 0.1f, 0.08f));

            // 手燭：淺盤 + 短握柄
            Shape(root, "Dish", LowPolyMeshes.Frustum(10, 0.045f, 0.055f, 0.012f), brass, Vector3.zero, Vector3.one);
            Shape(root, "Stem", LowPolyMeshes.Frustum(8, 0.012f, 0.012f, 0.1f), brass, new Vector3(0f, -0.1f, 0f), Vector3.one);
            Shape(root, "Candle", LowPolyMeshes.Frustum(10, 0.02f, 0.019f, 0.11f), wax, new Vector3(0f, 0.012f, 0f), Vector3.one);
            Shape(root, "Wick", LowPolyMeshes.Frustum(4, 0.002f, 0.0015f, 0.012f), wick, new Vector3(0f, 0.122f, 0f), Vector3.one);

            var pivot = new GameObject("FlamePivot").transform;
            pivot.SetParent(root, false);
            pivot.localPosition = new Vector3(0f, 0.128f, 0f);

            var outer = Shape(pivot, "FlameOuter", blob, Unlit("FlameOuter", new Color(1f, 0.62f, 0.22f)), new Vector3(0f, 0.022f, 0f), new Vector3(0.022f, 0.05f, 0.022f));
            var core = Shape(pivot, "FlameCore", blob, Unlit("FlameCore", new Color(1f, 0.95f, 0.75f)), new Vector3(0f, 0.012f, 0f), new Vector3(0.011f, 0.022f, 0.011f));

            var light = new GameObject("FlameLight").AddComponent<Light>();
            light.transform.SetParent(pivot, false);
            light.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            light.type = LightType.Point;
            light.color = new Color(1f, 0.7f, 0.4f);
            light.range = 2.2f;
            light.intensity = 0.9f;
            light.shadows = LightShadows.None;

            var c = root.gameObject.AddComponent<Candle>();
            c.posture = posture;
            c.side = side;
            c.flamePivot = pivot;
            c.flameOuter = outer.GetComponent<Renderer>();
            c.flameCore = core.GetComponent<Renderer>();
            c.flameLight = light;
            c.flameHalo = Halo(pivot, "FlameHalo", new Vector3(0f, 0.025f, 0f), 0.16f, new Color(1f, 0.62f, 0.3f)).GetComponent<Renderer>();
            c.smoke = Smoke(pivot);
            c.relightSparkles = Sparkles("RelightSparkles", pivot, new Vector3(0f, 0.03f, 0f), 20, 0.25f);
            // 放在起點身後的供桌上（左邊那根在玩家面向桌子時的左手邊）
            root.SetPositionAndRotation(TablePos + new Vector3(0.02f, 0.95f, side == SidePosture.Side.Left ? -0.13f : 0.13f), Quaternion.LookRotation(Vector3.right, Vector3.up));
            return c;
        }

        /// <summary>起點身後的供桌（開場面向大石頭，轉身就看到）。玩家要從這裡拿起兩根蠟燭才會開始。</summary>
        static readonly Vector3 TablePos = new Vector3(-0.68f, 0f, 0.06f);

        static void CandleTable(Transform parent)
        {
            var root = new GameObject("CandleTable").transform;
            root.SetParent(parent);
            root.position = TablePos;
            var wood = Lit("TableWood", new Color(0.62f, 0.42f, 0.28f));
            var cloth = Toon("TableCloth", new Color(0.97f, 0.95f, 0.9f), 1.4f, null, 0.2f);
            Box("Top", root, new Vector3(0f, 0.83f, 0f), new Vector3(0.36f, 0.04f, 0.56f), wood, true);
            Box("Cloth", root, new Vector3(0f, 0.852f, 0f), new Vector3(0.2f, 0.004f, 0.5f), cloth, false);
            foreach (float x in new[] { -0.15f, 0.15f })
                foreach (float z in new[] { -0.24f, 0.24f })
                    Box("Leg", root, new Vector3(x, 0.405f, z), new Vector3(0.04f, 0.81f, 0.04f), wood, false);
            Box("Rail", root, new Vector3(0f, 0.12f, -0.24f), new Vector3(0.3f, 0.03f, 0.03f), wood, false);
            Box("Rail", root, new Vector3(0f, 0.12f, 0.24f), new Vector3(0.3f, 0.03f, 0.03f), wood, false);
            // 整張桌子的碰撞箱（搖桿走路不會穿過桌子）
            var tc = root.gameObject.AddComponent<BoxCollider>();
            tc.center = new Vector3(0f, 0.425f, 0f);
            tc.size = new Vector3(0.36f, 0.85f, 0.56f);
        }

        /// <summary>第一次拿蠟燭的教學：玩家走近時，蠟燭上方浮出「按住握把鍵」的 2D 動態圖示。</summary>
        static void BuildGripHint(Transform parent, Candle candle)
        {
            var go = new GameObject(candle.side == SidePosture.Side.Left ? "GripHint_Left" : "GripHint_Right", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.transform.position = candle.transform.position;
            var h = go.AddComponent<GripHint>();
            h.candle = candle;
            h.side = candle.side;
        }

        const string HandModelLeft = "Assets/Samples/XR Hands/1.8.1/HandVisualizer/Models/LeftHand.fbx";
        const string HandModelRight = "Assets/Samples/XR Hands/1.8.1/HandVisualizer/Models/RightHand.fbx";

        /// <summary>
        /// 用專案裡現有的 VR 手模（XR Hands 範例的 Quest 手），材質用遊戲的卡通膚色。
        /// 手模型座標：手指朝 +Z、掌心朝 -Y、手指繞骨頭 X 軸彎曲。握蠟燭時掌心貼著握柄、食指在上、大拇指壓在上面。
        /// </summary>
        static void BuildHands(Transform parent, SidePosture posture)
        {
            // 範例原本的手部 Shader Graph 在這個專案編譯失敗（會變紫色），改用遊戲自己的卡通材質配自然膚色，Quest 上也一定能顯示
            Material[] mats = { Toon("HandSkin", new Color(1f, 0.84f, 0.72f), 1.4f, null, 0.3f) };
            foreach (var side in new[] { SidePosture.Side.Left, SidePosture.Side.Right })
            {
                bool left = side == SidePosture.Side.Left;
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(left ? HandModelLeft : HandModelRight);
                if (model == null) { Debug.LogWarning("[點燈人] 找不到手模型"); return; }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
                go.name = left ? "Hand_Left" : "Hand_Right";
                go.transform.SetParent(parent, false);
                if (mats != null)
                    foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        r.sharedMaterials = mats;
                        r.updateWhenOffscreen = true;
                        r.shadowCastingMode = ShadowCastingMode.Off;
                    }
                string pre = left ? "L_" : "R_";
                Transform Find(string n) { foreach (var t in go.GetComponentsInChildren<Transform>(true)) if (t.name == pre + n) return t; return null; }
                var ip = Find("IndexProximal"); var lp = Find("LittleProximal");
                float xm = ip != null && lp != null ? (go.transform.InverseTransformPoint(ip.position).x + go.transform.InverseTransformPoint(lp.position).x) * 0.5f : 0f;
                // 握柄在手模型座標裡的位置：沿著食指到小指那條線，掌心下方 2.7 公分、近節指骨的位置
                Vector3 cm = new Vector3(xm, -0.027f, 0.005f);
                float theta = left ? 90f : -90f;
                Quaternion rz = Quaternion.Euler(0f, 0f, theta);

                var h = go.AddComponent<CandleHand>();
                h.posture = posture;
                h.side = side;
                h.gripLocalEuler = new Vector3(0f, 0f, theta);
                h.gripLocalPos = new Vector3(0f, -0.045f, 0f) - rz * cm;
                h.controllerLocalEuler = new Vector3(0f, 0f, theta);
                h.controllerLocalPos = new Vector3(0f, 0f, -0.02f) - rz * cm;
                var names = new List<string>(); var angles = new List<float>();
                void Curl(string n, float a) { names.Add(pre + n); angles.Add(a); }
                Curl("IndexProximal", 45f); Curl("IndexIntermediate", 65f); Curl("IndexDistal", 25f);
                foreach (var f in new[] { "Middle", "Ring", "Little" })
                { Curl(f + "Proximal", 50f); Curl(f + "Intermediate", 70f); Curl(f + "Distal", 30f); }
                Curl("ThumbProximal", 15f); Curl("ThumbDistal", 25f);
                h.curlBones = names.ToArray();
                h.curlAngles = angles.ToArray();
            }
        }

        /// <summary>
        /// 入口右邊的大石頭（磐座，綁著注連繩）：正面刻著操作說明。玩家開場就面對它。
        /// </summary>
        static TutorialBoard BuildTutorial(Transform parent, LanternGame game, Vector3 rockPos, Vector3 viewer, string titleText, string hint)
        {
            var root = new GameObject("TutorialRock").transform;
            root.SetParent(parent);
            root.position = rockPos;
            Vector3 toViewer = viewer - rockPos; toViewer.y = 0f;
            root.rotation = Quaternion.LookRotation(-toViewer.normalized, Vector3.up);   // 文字（-Z 面）朝向玩家

            var rock = Toon("SacredRock", new Color(0.56f, 0.57f, 0.6f), 2.6f, null, 0.4f);
            var rockDark = Toon("SacredRockDark", new Color(0.44f, 0.45f, 0.5f), 2.2f, null, 0.3f);
            var moss = Toon("LanternMoss", new Color(0.42f, 0.56f, 0.34f));
            var rope = Toon("Rope", new Color(0.9f, 0.8f, 0.55f));
            var paper = Toon("Shide", new Color(0.98f, 0.97f, 0.94f), 1.2f, new Color(0.15f, 0.15f, 0.14f), 0.1f);
            var rb = LowPolyMeshes.Blob(9, 6);
            Shape(root, "Rock", rb, rock, new Vector3(0f, 1.2f, 0.4f), new Vector3(3.0f, 2.5f, 1.3f), true);
            Shape(root, "RockSide", rb, rockDark, new Vector3(1.45f, 0.45f, 0.5f), new Vector3(1.1f, 0.9f, 1f));
            Shape(root, "RockSmall", rb, rockDark, new Vector3(-1.6f, 0.25f, 0.1f), new Vector3(0.6f, 0.5f, 0.55f));
            Shape(root, "MossTop", rb, moss, new Vector3(0.1f, 2.42f, 0.5f), new Vector3(1.5f, 0.3f, 0.8f));
            Shape(root, "MossFoot", rb, moss, new Vector3(-0.5f, 0.08f, -0.05f), new Vector3(0.9f, 0.2f, 0.4f));
            // 注連繩與紙垂：這是一顆神聖的石頭
            var r1 = Shape(root, "Shimenawa", rb, rope, new Vector3(0f, 2.22f, 0.4f), new Vector3(2.3f, 0.11f, 1.2f));
            for (int i = -1; i <= 1; i++)
                Box("Shide", root, new Vector3(i * 0.6f, 2.16f, -0.36f + Mathf.Abs(i) * 0.06f), new Vector3(0.08f, 0.24f, 0.012f), paper);
            // 平整的刻字面（稍微淺色，字比較好讀）
            var face = Shape(root, "Face", rb, Toon("RockFace", new Color(0.66f, 0.67f, 0.7f), 0f, new Color(0.06f, 0.06f, 0.08f), 0.2f), new Vector3(0f, 1.25f, -0.18f), new Vector3(2.5f, 1.75f, 0.25f));

            TextMeshPro Txt(Transform par, string n, int size, Color col, string text) => Tmp(par, n, size, col, text, TextAlignmentOptions.Center, 0.01f);
            Transform Anchor(string n, Vector3 pos)
            {
                var a = new GameObject(n + "Face").transform;
                a.SetParent(root, false);
                a.localPosition = pos;
                var blk = new GameObject(n + "Block").transform;
                blk.SetParent(a, false);
                return blk;
            }
            var ink = new Color(0.16f, 0.12f, 0.14f);
            var tb = root.gameObject.AddComponent<TutorialBoard>();
            tb.game = game;
            // 大石頭：關卡名稱＋兩行目標，執行時自動放大佔滿石面（留一圈邊）
            tb.mainBlock = Anchor("Main", new Vector3(0f, 1.25f, -0.33f));
            tb.mainArea = new Vector2(1.75f, 1.0f);
            tb.title = Txt(tb.mainBlock, "Main", 64, ink,
                "<color=#9e2e1f><size=54>" + titleText + "</size></color>\n拿起蠟燭\n召集夥伴\n前往神龕");
            tb.body = null;

            // 旁邊的小石頭（只當造景）
            var small = new GameObject("ControlsRock").transform;
            small.SetParent(root, false);
            small.localPosition = new Vector3(2.35f, 0f, -0.35f);
            Vector3 toV = viewer - small.position; toV.y = 0f;
            small.rotation = Quaternion.LookRotation(-toV.normalized, Vector3.up);   // 字面朝向起點的玩家
            Shape(small, "Rock", rb, rock, new Vector3(0f, 0.6f, 0.25f), new Vector3(1.35f, 1.2f, 0.8f), true);
            Shape(small, "Face", rb, Toon("RockFace", new Color(0.66f, 0.67f, 0.7f), 0f, new Color(0.06f, 0.06f, 0.08f), 0.2f), new Vector3(0f, 0.62f, -0.08f), new Vector3(1.15f, 0.95f, 0.2f));
            Shape(small, "Moss", rb, moss, new Vector3(0.2f, 1.17f, 0.3f), new Vector3(0.6f, 0.15f, 0.4f));
            // 小石頭不寫字了：怎麼拿蠟燭改由蠟燭上方的手把動態提示教
            tb.controls = null;
            tb.status = null;
            tb.hint = hint;
            // 石頭前的小燈，讓字在夜裡看得清楚
            var l = new GameObject("RockLight").AddComponent<Light>();
            l.transform.SetParent(root, false);
            l.transform.localPosition = new Vector3(0.9f, 1.8f, -1.5f);
            l.type = LightType.Point; l.range = 4.5f; l.intensity = 1.2f; l.color = new Color(1f, 0.85f, 0.65f); l.shadows = LightShadows.None;
            return tb;
        }

        /// <summary>起風時視野上方的提示：「起風了　站立不動／保持蠟燭穩定」。</summary>
        static void BuildWindPrompt()
        {
            var root = new GameObject("WindPrompt").transform;
            var tm = Tmp(root, "Text", 48, new Color(1f, 0.96f, 0.86f), "<b>起風了　站立不動</b>\n<size=38>保持蠟燭穩定</size>", TextAlignmentOptions.Center, 0.011f);
            var panel = Shape(root, "Panel", quad, Transparent("WindPromptPanel", new Color(0.08f, 0.1f, 0.2f, 0.6f)), new Vector3(0f, 0f, 0.01f), new Vector3(0.62f, 0.17f, 1f));
            var wp = root.gameObject.AddComponent<WindPrompt>();
            wp.text = tm;
            wp.panel = panel.GetComponent<Renderer>();
        }

        static void BuildHud(LanternGame game)
        {
            var root = new GameObject("HUD").transform;
            root.position = new Vector3(0f, 1.55f, 1.3f);

            // 文字朝 -Z（面向玩家）；卡片底、按鈕由 ForestHud 在執行時產生
            var tm = Tmp(root, "Text", 48, new Color(0.23f, 0.16f, 0.11f), "", TextAlignmentOptions.Top, 0.01f);
            tm.transform.localPosition = new Vector3(0f, 0.18f, 0f);

            var flowerMat = Unlit("HudFlower", new Color(1f, 0.55f, 0.7f));
            var flowers = new Renderer[3];
            for (int i = 0; i < 3; i++)
            {
                var f = Shape(root, "Flower" + (i + 1), LowPolyMeshes.Flower(), flowerMat, new Vector3((i - 1) * 0.13f, 0.3f, 0f), Vector3.one * 0.1f);
                flowers[i] = f.GetComponent<Renderer>();
                f.SetActive(false);
            }

            var hud = root.gameObject.AddComponent<ForestHud>();
            hud.game = game;
            hud.text = tm;
            hud.panel = null;
            hud.frame = null;
            hud.flowers = flowers;
        }

        // ================================================================ 場景物件

        static void Torii(Transform parent, Vector3 pos, float s, Quaternion rot)
        {
            var root = new GameObject("Torii").transform;
            root.SetParent(parent);
            root.SetPositionAndRotation(pos, rot);
            root.localScale = Vector3.one * s;
            var red = Lit("Vermilion", new Color(0.86f, 0.28f, 0.17f), 0f, 0.35f);
            var black = Lit("ToriiBlack", new Color(0.12f, 0.1f, 0.1f));
            foreach (float x in new[] { -1.55f, 1.55f })
            {
                Shape(root, "Hashira", LowPolyMeshes.Frustum(12, 0.17f, 0.145f, 3.45f), red, new Vector3(x, 0f, 0f), Vector3.one, true);
                Shape(root, "Kamebara", LowPolyMeshes.Frustum(12, 0.23f, 0.2f, 0.25f), black, new Vector3(x, 0f, 0f), Vector3.one);
            }
            Shape(root, "Shimaki", LowPolyMeshes.BentBeam(4.7f, 0.16f, 0.36f, 0.22f), red, new Vector3(0f, 3.4f, 0f), Vector3.one);
            Shape(root, "Kasagi", LowPolyMeshes.BentBeam(5.0f, 0.14f, 0.4f, 0.3f), black, new Vector3(0f, 3.56f, 0f), Vector3.one);
            Box("Nuki", root, new Vector3(0f, 2.75f, 0f), new Vector3(4.0f, 0.17f, 0.15f), red, true);
            Box("Gakuzuka", root, new Vector3(0f, 3.1f, 0f), new Vector3(0.16f, 0.48f, 0.14f), red, true);
            // 掛在鳥居上的小注連繩與紙垂
            var rope = Lit("Rope", new Color(0.86f, 0.78f, 0.55f));
            Shape(root, "Shimenawa", blob, rope, new Vector3(0f, 2.62f, -0.12f), new Vector3(2.6f, 0.09f, 0.09f));
            var paper = Lit("Shide", new Color(0.98f, 0.97f, 0.94f));
            for (int i = -1; i <= 1; i++)
                Box("Shide", root, new Vector3(i * 0.7f, 2.45f, -0.13f), new Vector3(0.07f, 0.26f, 0.01f), paper, true);
        }

        static GameObject StoneLantern(Transform parent, Vector3 pos, float s, bool lit, bool withLight)
        {
            var root = new GameObject("Toro").transform;
            root.SetParent(parent);
            root.position = pos;
            root.localScale = Vector3.one * s;
            root.rotation = Quaternion.Euler(0f, 30f, 0f);
            var stone = Lit("LanternStone", new Color(0.6f, 0.6f, 0.56f));
            var moss = Lit("LanternMoss", new Color(0.42f, 0.52f, 0.32f));
            Shape(root, "Kiso", LowPolyMeshes.Frustum(6, 0.3f, 0.26f, 0.14f), stone, Vector3.zero, Vector3.one, true);
            Shape(root, "Sao", LowPolyMeshes.Frustum(8, 0.1f, 0.09f, 0.55f), stone, new Vector3(0f, 0.14f, 0f), Vector3.one);
            Shape(root, "Chudai", LowPolyMeshes.Frustum(6, 0.19f, 0.27f, 0.13f), stone, new Vector3(0f, 0.69f, 0f), Vector3.one);
            // 火袋：四根石柱 + 發光的紙窗
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
                Box("Post", root, new Vector3(Mathf.Cos(a) * 0.15f, 0.96f, Mathf.Sin(a) * 0.15f), new Vector3(0.06f, 0.28f, 0.06f), stone, true);
            }
            var window = Box("Window", root, new Vector3(0f, 0.96f, 0f), new Vector3(0.22f, 0.26f, 0.22f), lit ? Emissive("LanternGlow", new Color(1f, 0.78f, 0.45f), 2.2f) : Emissive("LanternGoal", new Color(0.25f, 0.22f, 0.2f), 0f), true);
            var halo = Halo(root, "LanternHalo", new Vector3(0f, 0.96f, 0f), 1.3f, new Color(1f, 0.6f, 0.28f) * 0.55f);
            if (!lit) halo.GetComponent<Renderer>().enabled = false;
            Shape(root, "Kasa", LowPolyMeshes.Frustum(6, 0.4f, 0.06f, 0.24f), stone, new Vector3(0f, 1.1f, 0f), Vector3.one);
            Shape(root, "KasaMoss", LowPolyMeshes.Frustum(6, 0.3f, 0.05f, 0.16f), moss, new Vector3(0f, 1.2f, 0f), Vector3.one);
            Shape(root, "Hoju", blob, stone, new Vector3(0f, 1.38f, 0f), Vector3.one * 0.13f);
            var col = root.gameObject.AddComponent<CapsuleCollider>();
            col.radius = 0.3f; col.height = 1.4f; col.center = new Vector3(0f, 0.7f, 0f);

            if (withLight)
            {
                var l = new GameObject("LanternLight").AddComponent<Light>();
                l.transform.SetParent(root, false);
                l.transform.localPosition = new Vector3(0f, 0.96f, 0f);
                l.type = LightType.Point;
                l.color = new Color(1f, 0.72f, 0.42f);
                l.range = 6f;
                l.intensity = lit ? 1.8f : 0f;
                l.shadows = LightShadows.None;
                var b = l.gameObject.AddComponent<Bobbing>();
                b.height = 0f; b.flickerLight = l; b.flickerAmount = 0.08f;
            }
            return root.gameObject;
        }

        static void Cedar(Transform parent, Vector3 pos, float s, System.Random rng)
        {
            var root = Tree("Sugi", parent, pos, s, rng);
            Shape(root, "Trunk", LowPolyMeshes.Frustum(6, 0.2f, 0.1f, 4.5f), Lit("CedarTrunk", new Color(0.4f, 0.26f, 0.2f)), Vector3.zero, Vector3.one);
            var green = Pick(rng, Lit("CedarA", new Color(0.2f, 0.36f, 0.26f)), Lit("CedarB", new Color(0.25f, 0.4f, 0.27f)), Lit("CedarC", new Color(0.18f, 0.32f, 0.27f)));
            float y = 1.6f, r = 1.5f;
            for (int i = 0; i < 4; i++, y += 1.05f, r *= 0.74f)
                Shape(root, "Leaves", LowPolyMeshes.Frustum(7, r, 0f, 2.0f), green, new Vector3(0f, y, 0f), Vector3.one);
        }

        static void Sakura(Transform parent, Vector3 pos, float s, System.Random rng)
        {
            var root = Tree("Sakura", parent, pos, s, rng);
            var bark = Lit("SakuraBark", new Color(0.36f, 0.25f, 0.24f));
            Shape(root, "Trunk", LowPolyMeshes.Frustum(6, 0.2f, 0.12f, 2.1f), bark, Vector3.zero, Vector3.one);
            var b1 = Shape(root, "Branch", LowPolyMeshes.Frustum(5, 0.1f, 0.05f, 1.3f), bark, new Vector3(0f, 1.8f, 0f), Vector3.one);
            b1.transform.localRotation = Quaternion.Euler(0f, 0f, 40f);
            var b2 = Shape(root, "Branch", LowPolyMeshes.Frustum(5, 0.1f, 0.05f, 1.2f), bark, new Vector3(0f, 1.7f, 0f), Vector3.one);
            b2.transform.localRotation = Quaternion.Euler(30f, 0f, -35f);
            var pink = Pick(rng, Lit("SakuraA", new Color(1f, 0.78f, 0.84f)), Lit("SakuraB", new Color(0.98f, 0.7f, 0.8f)), Lit("SakuraC", new Color(1f, 0.86f, 0.9f)));
            Vector3[] blobs = { new Vector3(0f, 3.1f, 0f), new Vector3(-0.9f, 2.7f, 0.2f), new Vector3(0.9f, 2.8f, -0.3f), new Vector3(0.2f, 2.6f, 0.9f), new Vector3(-0.3f, 2.9f, -0.8f) };
            foreach (var b in blobs)
            {
                float sz = 1.4f + (float)rng.NextDouble() * 0.6f;
                Shape(root, "Blossom", blob, pink, b, new Vector3(sz, sz * 0.8f, sz));
            }
        }

        static void RoundTree(Transform parent, Vector3 pos, float s, System.Random rng)
        {
            var root = Tree("Kaede", parent, pos, s, rng);
            Shape(root, "Trunk", LowPolyMeshes.Frustum(6, 0.18f, 0.1f, 2.4f), Lit("TreeTrunk", new Color(0.38f, 0.28f, 0.22f)), Vector3.zero, Vector3.one);
            var leaf = Pick(rng, Lit("LeafA", new Color(0.42f, 0.58f, 0.3f)), Lit("LeafB", new Color(0.5f, 0.64f, 0.32f)), Lit("LeafC", new Color(0.36f, 0.52f, 0.32f)));
            Shape(root, "Crown", blob, leaf, new Vector3(0f, 3f, 0f), new Vector3(2.6f, 2.2f, 2.6f));
            Shape(root, "Crown", blob, leaf, new Vector3(0.6f, 2.5f, 0.3f), new Vector3(1.6f, 1.4f, 1.6f));
        }

        static Transform Tree(string name, Transform parent, Vector3 pos, float s, System.Random rng)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent);
            root.position = pos;
            root.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
            root.localScale = Vector3.one * s;
            return root;
        }

        static void Bush(Transform parent, Vector3 pos, float s, System.Random rng)
        {
            var root = Tree("Bush", parent, pos, s, rng);
            var g = Pick(rng, Lit("BushA", new Color(0.32f, 0.48f, 0.28f)), Lit("BushB", new Color(0.38f, 0.54f, 0.3f)));
            Shape(root, "Leaves", blob, g, new Vector3(0f, 0.35f, 0f), new Vector3(1.2f, 0.8f, 1f));
            Shape(root, "Leaves", blob, g, new Vector3(0.45f, 0.25f, 0.1f), new Vector3(0.8f, 0.6f, 0.8f));
        }

        static void Hydrangea(Transform parent, Vector3 pos, System.Random rng)
        {
            var root = Tree("Ajisai", parent, pos, 0.8f + (float)rng.NextDouble() * 0.3f, rng);
            Shape(root, "Leaves", blob, Lit("AjisaiLeaf", new Color(0.3f, 0.46f, 0.3f)), new Vector3(0f, 0.3f, 0f), new Vector3(1f, 0.6f, 1f));
            var flower = Pick(rng, Lit("AjisaiBlue", new Color(0.55f, 0.66f, 0.95f)), Lit("AjisaiPurple", new Color(0.72f, 0.6f, 0.92f)), Lit("AjisaiPink", new Color(0.95f, 0.66f, 0.82f)));
            for (int i = 0; i < 4; i++)
            {
                float a = i * 1.7f;
                Shape(root, "Flower", blob, flower, new Vector3(Mathf.Cos(a) * 0.3f, 0.55f + (i % 2) * 0.08f, Mathf.Sin(a) * 0.3f), Vector3.one * 0.32f);
            }
        }

        static void MossRock(Transform parent, Vector3 pos, float s, System.Random rng)
        {
            var root = Tree("Rock", parent, pos, s, rng);
            Shape(root, "Stone", LowPolyMeshes.Blob(6, 4), Lit("Rock", new Color(0.55f, 0.55f, 0.52f)), new Vector3(0f, 0.15f, 0f), new Vector3(1f, 0.6f, 0.8f));
            Shape(root, "Moss", LowPolyMeshes.Blob(6, 4), Lit("RockMoss", new Color(0.45f, 0.56f, 0.32f)), new Vector3(0f, 0.3f, 0f), new Vector3(0.75f, 0.3f, 0.6f));
        }

        static Transform Shrine(Transform parent, Vector3 pos)
        {
            var root = new GameObject("Shrine").transform;
            root.SetParent(parent);
            root.position = pos;
            var stone = Lit("ShrineStone", new Color(0.62f, 0.6f, 0.56f));
            var wood = Lit("ShrineWood", new Color(0.55f, 0.36f, 0.24f));
            var red = Lit("Vermilion", new Color(0.86f, 0.28f, 0.17f), 0f, 0.35f);
            var roof = Lit("ShrineRoof", new Color(0.32f, 0.36f, 0.4f));
            var white = Lit("ShrineWall", new Color(0.95f, 0.92f, 0.86f));

            Box("Platform", root, new Vector3(0f, 0.2f, 0f), new Vector3(7f, 0.4f, 5f), stone, true);
            Box("Step", root, new Vector3(0f, 0.1f, -2.8f), new Vector3(2.4f, 0.2f, 0.6f), stone, true);
            Box("Floor", root, new Vector3(0f, 0.75f, 0.3f), new Vector3(4.6f, 0.15f, 3.4f), wood, true);
            foreach (float x in new[] { -2.1f, 2.1f })
                foreach (float z in new[] { -1.3f, 1.9f })
                    Shape(root, "Pillar", LowPolyMeshes.Frustum(8, 0.13f, 0.12f, 2.4f), red, new Vector3(x, 0.4f, z), Vector3.one);
            Box("BackWall", root, new Vector3(0f, 1.8f, 1.9f), new Vector3(4.2f, 2f, 0.1f), white, false);
            Box("SideWall_L", root, new Vector3(-2.1f, 1.8f, 0.3f), new Vector3(0.1f, 2f, 3.2f), white, false);
            Box("SideWall_R", root, new Vector3(2.1f, 1.8f, 0.3f), new Vector3(0.1f, 2f, 3.2f), white, false);
            Box("Beam", root, new Vector3(0f, 2.75f, -1.3f), new Vector3(4.6f, 0.18f, 0.18f), red, false);
            // 入母屋風的屋頂：兩片斜板 + 屋脊
            var rl = Box("Roof_F", root, new Vector3(0f, 3.25f, -0.9f), new Vector3(6f, 0.14f, 3.2f), roof, false);
            rl.transform.localRotation = Quaternion.Euler(-28f, 0f, 0f);
            var rr = Box("Roof_B", root, new Vector3(0f, 3.25f, 1.5f), new Vector3(6f, 0.14f, 3.2f), roof, false);
            rr.transform.localRotation = Quaternion.Euler(28f, 0f, 0f);
            Box("Ridge", root, new Vector3(0f, 3.98f, 0.3f), new Vector3(6.2f, 0.2f, 0.3f), Lit("ToriiBlack", new Color(0.12f, 0.1f, 0.1f)), false);
            // 賽錢箱與鈴繩
            Box("Saisen", root, new Vector3(0f, 1.05f, -1.6f), new Vector3(0.9f, 0.45f, 0.5f), wood, false);
            Shape(root, "SuzuRope", LowPolyMeshes.Frustum(6, 0.03f, 0.03f, 1.4f), Lit("Rope", new Color(0.86f, 0.78f, 0.55f)), new Vector3(0f, 1.3f, -1.4f), Vector3.one);
            Shape(root, "Suzu", blob, Lit("Brass", new Color(0.78f, 0.6f, 0.32f), 0.6f, 0.55f), new Vector3(0f, 2.65f, -1.4f), Vector3.one * 0.22f);
            // 兩盞提燈
            foreach (float x in new[] { -1.3f, 1.3f })
            {
                var c = Shape(root, "Chochin", blob, Emissive("Chochin", new Color(1f, 0.88f, 0.7f), 1.6f), new Vector3(x, 2.35f, -1.35f), new Vector3(0.36f, 0.5f, 0.36f));
                var bb = c.AddComponent<Bobbing>(); bb.height = 0.02f; bb.speed = 0.8f;
            }
            var l = new GameObject("ShrineLight").AddComponent<Light>();
            l.transform.SetParent(root, false);
            l.transform.localPosition = new Vector3(0f, 2.2f, -1.6f);
            l.type = LightType.Point; l.range = 6f; l.intensity = 1.2f; l.color = new Color(1f, 0.78f, 0.55f); l.shadows = LightShadows.None;
            return root;
        }

        /// <summary>招財貓（約 0.5 公尺高、面向 +Z）：白貓、紅項圈、金鈴、抱著金小判，左手招手。大廳和神社共用。</summary>
        static Transform ManekiNeko(Transform r)
        {
            var b = LowPolyMeshes.Blob(10, 7);
            var white = Toon("EggWhite", new Color(0.98f, 0.97f, 0.94f));
            var red = Toon("EggRed", new Color(0.86f, 0.2f, 0.17f));
            var gold = Toon("EggGold", new Color(1f, 0.8f, 0.3f), 1.6f, new Color(0.2f, 0.14f, 0.03f), 0.5f);
            var ink = Toon("EggInk", new Color(0.12f, 0.1f, 0.1f), 0.5f, null, 0f);
            var pink = Toon("EggPink", new Color(1f, 0.66f, 0.72f));
            GameObject P(Transform par, string n, Material m, Vector3 pos, Vector3 size, Vector3 euler = default)
            {
                var go = Shape(par, n, b, m, pos, size);
                go.transform.localRotation = Quaternion.Euler(euler);
                return go;
            }

                P(r, "Body", white, new Vector3(0f, 0.15f, 0f), new Vector3(0.26f, 0.3f, 0.22f));
                P(r, "Head", white, new Vector3(0f, 0.38f, 0.01f), new Vector3(0.28f, 0.23f, 0.22f));
                foreach (float sx in new[] { -1f, 1f })
                {
                    var ear = Shape(r, "Ear", LowPolyMeshes.Frustum(4, 0.05f, 0f, 0.08f), white, new Vector3(sx * 0.08f, 0.47f, 0f), Vector3.one);
                    ear.transform.localRotation = Quaternion.Euler(0f, 45f, -sx * 15f);
                    var inner = Shape(r, "EarInner", LowPolyMeshes.Frustum(4, 0.03f, 0f, 0.055f), red, new Vector3(sx * 0.08f, 0.475f, 0.012f), Vector3.one);
                    inner.transform.localRotation = Quaternion.Euler(0f, 45f, -sx * 15f);
                    P(r, "Eye", ink, new Vector3(sx * 0.055f, 0.39f, 0.11f), new Vector3(0.04f, 0.012f, 0.01f), new Vector3(0f, 0f, sx * 8f));
                    P(r, "Cheek", pink, new Vector3(sx * 0.085f, 0.35f, 0.1f), new Vector3(0.035f, 0.02f, 0.01f));
                    P(r, "Foot", white, new Vector3(sx * 0.07f, 0.02f, 0.08f), new Vector3(0.08f, 0.05f, 0.1f));
                }
                P(r, "Nose", pink, new Vector3(0f, 0.365f, 0.115f), new Vector3(0.02f, 0.014f, 0.01f));
                P(r, "Spot", Toon("EggOrange", new Color(0.95f, 0.6f, 0.25f)), new Vector3(0.07f, 0.46f, 0.02f), new Vector3(0.09f, 0.04f, 0.12f));
                P(r, "Spot", ink, new Vector3(-0.08f, 0.2f, -0.06f), new Vector3(0.1f, 0.1f, 0.08f));
                Shape(r, "Collar", LowPolyMeshes.Frustum(10, 0.11f, 0.1f, 0.03f), red, new Vector3(0f, 0.27f, 0.01f), Vector3.one);
                P(r, "Bell", gold, new Vector3(0f, 0.25f, 0.11f), Vector3.one * 0.045f);
                // 右手抱金小判
                P(r, "Arm", white, new Vector3(0.09f, 0.17f, 0.1f), new Vector3(0.07f, 0.12f, 0.07f));
                P(r, "Koban", gold, new Vector3(0.05f, 0.14f, 0.13f), new Vector3(0.1f, 0.14f, 0.02f), new Vector3(0f, 0f, 15f));
                // 左手招手（支點在肩膀）
                var arm = new GameObject("BeckonArm").transform;
                arm.SetParent(r, false);
                arm.localPosition = new Vector3(-0.11f, 0.28f, 0.04f);
                P(arm, "Arm", white, new Vector3(0f, 0.07f, 0.01f), new Vector3(0.07f, 0.15f, 0.07f));
                P(arm, "Paw", white, new Vector3(0f, 0.15f, 0.02f), new Vector3(0.075f, 0.07f, 0.06f));
                arm.gameObject.AddComponent<Beckon>();
                P(r, "Tail", white, new Vector3(0.05f, 0.05f, -0.13f), new Vector3(0.05f, 0.05f, 0.12f), new Vector3(20f, 30f, 0f));
            return r;
        }

        /// <summary>
        /// 神社前的小彩蛋：第一關招財貓（放在神桌／賽錢箱上）、第二關再加柴犬（坐在神桌斜前方），
        /// 第三關招財貓變成真的貓，直接趴在神桌上睡覺。神社的座標：正面朝 -Z，平台頂面 y = 0.4，賽錢箱頂面 y = 1.275。
        /// </summary>
        static void ShrineEggs(Transform shrine, int level)
        {
            var b = LowPolyMeshes.Blob(10, 7);
            var white = Toon("EggWhite", new Color(0.98f, 0.97f, 0.94f));
            var red = Toon("EggRed", new Color(0.86f, 0.2f, 0.17f));
            var gold = Toon("EggGold", new Color(1f, 0.8f, 0.3f), 1.6f, new Color(0.2f, 0.14f, 0.03f), 0.5f);
            var ink = Toon("EggInk", new Color(0.12f, 0.1f, 0.1f), 0.5f, null, 0f);
            var pink = Toon("EggPink", new Color(1f, 0.66f, 0.72f));

            GameObject P(Transform par, string n, Material m, Vector3 pos, Vector3 size, Vector3 euler = default)
            {
                var go = Shape(par, n, b, m, pos, size);
                go.transform.localRotation = Quaternion.Euler(euler);
                return go;
            }
            Transform Root(string n, Vector3 localPos, float yaw)
            {
                var t = new GameObject(n).transform;
                t.SetParent(shrine, false);
                t.localPosition = localPos;
                // 朝 -Z（參道方向）再稍微轉向中間
                t.localRotation = Quaternion.Euler(0f, 180f + yaw, 0f);
                return t;
            }

            // ---- 招財貓（神桌上，稍微偏左避開鈴繩）：白貓、紅項圈、金鈴、抱著金小判，左手招手（第三關換成真的貓）
            if (level < 3)
            {
                var r = Root("Egg_ManekiNeko", new Vector3(-0.2f, 1.275f, -1.62f), 0f);
                ManekiNeko(r);
            }

            // ---- 柴犬（神桌右斜前方的平台上）：赤柴，乖乖坐著，捲尾巴、白色裏白
            if (level >= 2)
            {
                var r = Root("Egg_Shiba", new Vector3(0.95f, 0.4f, -2.2f), 25f);
                var tan = Toon("EggShiba", new Color(0.88f, 0.55f, 0.27f));
                var cream = Toon("EggCream", new Color(1f, 0.95f, 0.85f));
                P(r, "Haunch", tan, new Vector3(0f, 0.1f, -0.05f), new Vector3(0.22f, 0.2f, 0.24f));
                P(r, "Chest", tan, new Vector3(0f, 0.24f, 0.04f), new Vector3(0.17f, 0.3f, 0.16f), new Vector3(-12f, 0f, 0f));
                P(r, "Bib", cream, new Vector3(0f, 0.24f, 0.11f), new Vector3(0.11f, 0.22f, 0.05f), new Vector3(-12f, 0f, 0f));
                foreach (float sx in new[] { -1f, 1f })
                {
                    Shape(r, "Leg", LowPolyMeshes.Frustum(6, 0.02f, 0.024f, 0.2f), tan, new Vector3(sx * 0.045f, 0f, 0.1f), Vector3.one);
                    P(r, "Paw", cream, new Vector3(sx * 0.045f, 0.015f, 0.115f), new Vector3(0.045f, 0.03f, 0.06f));
                    P(r, "Thigh", tan, new Vector3(sx * 0.09f, 0.08f, -0.02f), new Vector3(0.08f, 0.13f, 0.17f));
                    var ear = Shape(r, "Ear", LowPolyMeshes.Frustum(4, 0.04f, 0f, 0.07f), tan, new Vector3(sx * 0.055f, 0.47f, 0.06f), Vector3.one);
                    ear.transform.localRotation = Quaternion.Euler(-5f, 45f, -sx * 12f);
                    P(r, "Eye", ink, new Vector3(sx * 0.04f, 0.43f, 0.15f), new Vector3(0.025f, 0.02f, 0.012f));
                    P(r, "Brow", cream, new Vector3(sx * 0.04f, 0.46f, 0.14f), new Vector3(0.022f, 0.012f, 0.01f));
                }
                P(r, "Head", tan, new Vector3(0f, 0.42f, 0.08f), new Vector3(0.17f, 0.15f, 0.15f));
                P(r, "Muzzle", cream, new Vector3(0f, 0.39f, 0.15f), new Vector3(0.09f, 0.07f, 0.08f));
                P(r, "Nose", ink, new Vector3(0f, 0.405f, 0.195f), new Vector3(0.03f, 0.02f, 0.02f));
                P(r, "Tail", tan, new Vector3(0f, 0.2f, -0.17f), new Vector3(0.09f, 0.09f, 0.07f));
                P(r, "TailCurl", cream, new Vector3(0f, 0.25f, -0.14f), new Vector3(0.06f, 0.06f, 0.05f));
                Shape(r, "Collar", LowPolyMeshes.Frustum(10, 0.065f, 0.06f, 0.025f), red, new Vector3(0f, 0.33f, 0.07f), Vector3.one).transform.localRotation = Quaternion.Euler(-15f, 0f, 0f);
            }

            // ---- 第三關：一隻圓滾滾的胖貓，跟招財貓同色（白底、橘黑花斑、紅項圈金鈴），懶懶趴在賽錢箱上睡覺
            if (level >= 3)
            {
                var r = Root("Egg_SleepingCat", new Vector3(0.05f, 1.275f, -1.62f), 0f);
                r.localRotation = Quaternion.Euler(0f, 180f + 70f, 0f);   // 側趴，臉朝參道這邊
                var orange = Toon("EggOrange", new Color(0.95f, 0.6f, 0.25f));
                var breath = new GameObject("Breath").transform;
                breath.SetParent(r, false);
                var bb = breath.gameObject.AddComponent<Bobbing>(); bb.height = 0.005f; bb.speed = 1f;
                // 圓滾滾的身體
                P(breath, "Body", white, new Vector3(0f, 0.1f, 0f), new Vector3(0.3f, 0.2f, 0.34f));
                P(breath, "Patch", orange, new Vector3(-0.05f, 0.17f, -0.06f), new Vector3(0.14f, 0.07f, 0.13f));
                P(breath, "Patch", ink, new Vector3(0.07f, 0.16f, 0.07f), new Vector3(0.1f, 0.06f, 0.09f));
                // 大圓臉靠在前腳上
                Vector3 h = new Vector3(0.01f, 0.1f, 0.2f);
                P(r, "Head", white, h, new Vector3(0.2f, 0.16f, 0.16f));
                P(r, "HeadPatch", orange, h + new Vector3(-0.05f, 0.05f, -0.01f), new Vector3(0.08f, 0.05f, 0.09f));
                P(r, "Nose", pink, h + new Vector3(0f, -0.012f, 0.08f), new Vector3(0.016f, 0.011f, 0.008f));
                foreach (float sx in new[] { -1f, 1f })
                {
                    var ear = Shape(r, "Ear", LowPolyMeshes.Frustum(4, 0.035f, 0f, 0.055f), sx < 0 ? orange : white, h + new Vector3(sx * 0.055f, 0.06f, -0.01f), Vector3.one);
                    ear.transform.localRotation = Quaternion.Euler(-10f, 45f, -sx * 22f);
                    P(r, "EyeClosed", ink, h + new Vector3(sx * 0.038f, 0.01f, 0.075f), new Vector3(0.032f, 0.006f, 0.006f), new Vector3(0f, 0f, sx * -12f));
                    P(r, "Cheek", pink, h + new Vector3(sx * 0.062f, -0.022f, 0.065f), new Vector3(0.03f, 0.016f, 0.008f));
                    P(r, "Paw", white, new Vector3(sx * 0.04f, 0.025f, 0.26f), new Vector3(0.05f, 0.04f, 0.07f));
                }
                Shape(r, "Collar", LowPolyMeshes.Frustum(10, 0.075f, 0.07f, 0.025f), red, h + new Vector3(0f, -0.04f, -0.06f), Vector3.one).transform.localRotation = Quaternion.Euler(70f, 0f, 0f);
                P(r, "Bell", gold, h + new Vector3(0f, -0.07f, 0.02f), Vector3.one * 0.035f);
                // 尾巴繞到身體前面
                P(r, "Tail", white, new Vector3(0.13f, 0.035f, -0.06f), new Vector3(0.055f, 0.05f, 0.17f), new Vector3(0f, 20f, 0f));
                P(r, "TailTip", ink, new Vector3(0.14f, 0.035f, 0.08f), new Vector3(0.05f, 0.045f, 0.09f), new Vector3(0f, -15f, 0f));
            }
        }

        enum AnimalKind { Komainu, Owl, Kyubi, Shika, Tanuki, Kirin, Usagi, Baku, Ryujin }

        /// <summary>Q 版神獸的配色。石像版和精靈版共用造型，只換配色。</summary>
        class Palette
        {
            public Material fur, accent, eye, highlight, blush, bib, gold, extra, iris, flower, leaf;
        }

        /// <summary>
        /// 一座石像：石座、Q 版石頭神獸（圍著紅色圍兜）、前面的小供燈和地上的光圈。
        /// 手上燈還亮著時走進光圈就點亮，對應的精靈冒出來跟著玩家。
        /// </summary>
        static StoneStatue Statue(Transform parent, AnimalKind kind, string name, Vector3 pathPos, Vector3 tangent, float side, Vector3 followOffset)
        {
            Vector3 right = Vector3.Cross(Vector3.up, tangent).normalized;
            Vector3 P(float across, float along) => pathPos + right * (side * across) + tangent * along;
            Vector3 pos = P(2.25f, 0f);
            var root = new GameObject("Statue_" + kind).transform;
            root.SetParent(parent);
            root.position = pos;
            root.rotation = Quaternion.LookRotation(-right * side, Vector3.up);   // 面向參道
            var stone = Toon("StatueStone", new Color(0.62f, 0.63f, 0.62f));
            var stoneDark = Toon("StatueStoneDark", new Color(0.46f, 0.47f, 0.48f));
            var moss = Toon("LanternMoss", new Color(0.42f, 0.56f, 0.34f));
            var eyeGlow = Toon("StatueEye", new Color(0.2f, 0.2f, 0.22f), 0.8f, Color.black, 0f);

            Shape(root, "Pedestal", LowPolyMeshes.Frustum(4, 0.42f, 0.36f, 0.55f), stone, Vector3.zero, Vector3.one, true).transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
            Shape(root, "PedestalTop", LowPolyMeshes.Frustum(4, 0.4f, 0.4f, 0.06f), stoneDark, new Vector3(0f, 0.55f, 0f), Vector3.one).transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
            Shape(root, "Moss", LowPolyMeshes.Blob(6, 4), moss, new Vector3(0.16f, 0.61f, -0.18f), new Vector3(0.24f, 0.06f, 0.2f));
            var pal = new Palette
            {
                fur = stone, accent = stoneDark, eye = eyeGlow, highlight = null, blush = null,
                bib = Toon("BibRed", new Color(0.86f, 0.27f, 0.2f)), gold = stoneDark, extra = stone,
                iris = eyeGlow, flower = stone, leaf = moss,
            };
            var animal = Beast(root, "Stone_" + kind, kind, pal, new Vector3(0f, 0.61f, -0.02f), StatueScale(kind), true);
            var glows = new List<Renderer>();
            foreach (var r in animal.GetComponentsInChildren<Renderer>(true)) if (r.name == "Eye") glows.Add(r);

            // 燈台：放在參道邊、胸口高度。要自己把燭火靠過去才點得亮（不用彎腰）
            var stand = new GameObject("LampStand_" + kind).transform;
            stand.SetParent(root.parent);
            stand.SetPositionAndRotation(P(1.45f, -0.1f), Quaternion.LookRotation(tangent, Vector3.up));
            var wood = Toon("StandWood", new Color(0.5f, 0.34f, 0.24f));
            var brass = Toon("Brass", new Color(0.86f, 0.66f, 0.32f));
            Shape(stand, "Base", LowPolyMeshes.Frustum(6, 0.16f, 0.12f, 0.06f), wood, Vector3.zero, Vector3.one);
            Shape(stand, "Post", LowPolyMeshes.Frustum(6, 0.035f, 0.03f, 0.98f), wood, new Vector3(0f, 0.06f, 0f), Vector3.one);
            Shape(stand, "Dish", LowPolyMeshes.Frustum(8, 0.05f, 0.08f, 0.025f), brass, new Vector3(0f, 1.04f, 0f), Vector3.one);
            Shape(stand, "Stub", LowPolyMeshes.Frustum(8, 0.022f, 0.021f, 0.05f), Toon("Wax", new Color(0.97f, 0.93f, 0.86f)), new Vector3(0f, 1.065f, 0f), Vector3.one);
            var wick = new GameObject("Wick").transform;
            wick.SetParent(stand, false);
            wick.localPosition = new Vector3(0f, 1.13f, 0f);
            var flame = Shape(stand, "DishFlame", blob, Emissive("StatueFlame", new Color(0.12f, 0.11f, 0.1f), 0f), new Vector3(0f, 1.15f, 0f), new Vector3(0.03f, 0.065f, 0.03f));
            glows.Add(flame.GetComponent<Renderer>());
            var unlitHalo = Halo(stand, "WickHint", new Vector3(0f, 1.13f, 0f), 0.22f, new Color(0.5f, 0.7f, 1f) * 0.6f);   // 淡藍小光點：這裡可以點火

            var light = new GameObject("StatueLight").AddComponent<Light>();
            light.transform.SetParent(stand, false);
            light.transform.position = P(1.15f, -0.1f) + Vector3.up * 1.2f;
            light.type = LightType.Point; light.range = 4f; light.intensity = 0f; light.color = new Color(1f, 0.78f, 0.5f);
            light.shadows = LightShadows.None; light.enabled = false;
            var halo = Halo(stand, "StatueHalo", new Vector3(0f, 1.15f, 0f), 1.2f, new Color(1f, 0.7f, 0.4f) * 0.5f);

            // 地上用一圈小石頭和注連繩（草繩＋白色紙垂）圍出點燈的位置，自然不搶戲
            var marker = new GameObject("StatueMarker_" + kind).transform;
            marker.SetParent(root.parent, false);
            marker.SetPositionAndRotation(P(0.95f, -0.1f) + Vector3.up * 0.06f, Quaternion.LookRotation(tangent, Vector3.up));
            {
                var pebble = LowPolyMeshes.Blob(6, 4);
                var pebbleA = Toon("RingPebbleA", new Color(0.58f, 0.58f, 0.56f), 1.6f);
                var pebbleB = Toon("RingPebbleB", new Color(0.47f, 0.47f, 0.48f), 1.6f);
                var ringRope = Toon("Rope", new Color(0.9f, 0.8f, 0.55f));
                var ringPaper = Toon("Shide", new Color(0.98f, 0.97f, 0.94f), 1.2f, new Color(0.15f, 0.15f, 0.14f), 0.1f);
                var prng = new System.Random(kind.GetHashCode() * 31 + 7);
                float R = 0.48f;
                int stones = 14;
                for (int i = 0; i < stones; i++)
                {
                    float a = (i + (float)prng.NextDouble() * 0.3f) / stones * Mathf.PI * 2f;
                    float r = R + ((float)prng.NextDouble() - 0.5f) * 0.05f;
                    float sz = 0.08f + (float)prng.NextDouble() * 0.05f;
                    var st0 = Shape(marker, "Pebble", pebble, i % 3 == 0 ? pebbleB : pebbleA,
                        new Vector3(Mathf.Cos(a) * r, sz * 0.3f, Mathf.Sin(a) * r), new Vector3(sz, sz * 0.62f, sz * 0.85f));
                    st0.transform.localRotation = Quaternion.Euler(0f, (float)prng.NextDouble() * 360f, 0f);
                }
                // 草繩：沿著石頭上緣繞一圈（一節一節的橢圓，看起來像擰過的繩子）
                int seg = 28;
                for (int i = 0; i < seg; i++)
                {
                    float a = (i + 0.5f) / seg * Mathf.PI * 2f;
                    var piece = Shape(marker, "RingRope", pebble, ringRope,
                        new Vector3(Mathf.Cos(a) * R, 0.065f, Mathf.Sin(a) * R), new Vector3(0.028f, 0.028f, 2f * Mathf.PI * R / seg * 1.35f));
                    piece.transform.localRotation = Quaternion.LookRotation(new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a))) * Quaternion.Euler(0f, 0f, i * 37f);
                }
                // 紙垂：四個方向各垂一片 Z 字形白紙
                for (int k = 0; k < 4; k++)
                {
                    float a = (k + 0.125f) / 4f * Mathf.PI * 2f;
                    var sh = new GameObject("RingShide").transform;
                    sh.SetParent(marker, false);
                    sh.localPosition = new Vector3(Mathf.Cos(a) * (R + 0.015f), 0.07f, Mathf.Sin(a) * (R + 0.015f));
                    sh.localRotation = Quaternion.LookRotation(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)));
                    for (int j = 0; j < 3; j++)
                        Box("Paper", sh, new Vector3((j % 2 == 0 ? 1f : -1f) * 0.012f, -0.012f - j * 0.022f, 0.004f), new Vector3(0.03f, 0.024f, 0.004f), ringPaper);
                }
            }

            var spawn = new GameObject("SpiritSpawn").transform;
            spawn.SetParent(root, false);
            spawn.localPosition = new Vector3(0f, 1.5f, 0f);
            var landing = new GameObject("SpiritLanding").transform;
            landing.SetParent(root.parent, false);
            landing.position = P(0.9f, 0.8f);

            var st = stand.gameObject.AddComponent<StoneStatue>();
            st.spiritName = name;
            st.wick = wick;
            st.spiritSpawn = spawn;
            st.spiritLanding = landing;
            st.glowParts = glows.ToArray();
            st.statueLight = light;
            st.marker = null;   // 石頭和繩子一直留著，不用點完燈就消失
            st.halo = halo.GetComponent<Renderer>();
            var hintComp = unlitHalo.AddComponent<Bobbing>(); hintComp.height = 0.01f; hintComp.speed = 2f;
            st.sparkles = Sparkles("StatueSparkles", root, new Vector3(0f, 1.1f, 0.2f), 40, 0.8f);

            // 精靈：同一個 Q 版造型，白色發光、有大眼睛和腮紅
            var spiritRoot = new GameObject("Spirit_" + kind).transform;
            spiritRoot.SetParent(parent);
            spiritRoot.position = pos + Vector3.up * 1.2f;
            spiritRoot.rotation = root.rotation;
            var look = LookOf(kind);
            var sp = new Palette
            {
                fur = Toon("SpiritFur_" + kind, look.fur, 2.4f, look.glow, 0.6f),
                accent = Toon("SpiritAccent_" + kind, look.accent, 2.2f, look.accent * 0.12f, 0.5f),
                extra = Toon("SpiritExtra_" + kind, look.extra, 1.6f, look.extra * 0.15f, 0.3f),
                iris = Toon("SpiritIris_" + kind, look.iris, 0f, look.iris * 0.35f, 0f),
                eye = Toon("SpiritEye", new Color(0.13f, 0.09f, 0.12f), 0.5f, null, 0f),
                highlight = null,
                blush = null,
                bib = Toon("SpiritBib", new Color(0.88f, 0.25f, 0.22f), 2.2f, new Color(0.1f, 0.02f, 0.02f), 0.4f),
                gold = Toon("SpiritGold", new Color(1f, 0.82f, 0.35f), 1.6f, new Color(0.25f, 0.18f, 0.05f), 0.6f),
                flower = Toon("SpiritFlower", look.flower, 1.2f, look.flower * 0.15f, 0.3f),
                leaf = Toon("SpiritLeaf", look.leaf, 1.2f, look.leaf * 0.12f, 0.3f),
            };
            Beast(spiritRoot, "Body", kind, sp, Vector3.zero, SpiritScale(kind));
            Halo(spiritRoot, "SpiritHalo", new Vector3(0f, 0.35f, 0f), 1.1f, new Color(1f, 0.92f, 0.78f) * 0.3f);
            var glow = new GameObject("SpiritGlow").AddComponent<Light>();
            glow.transform.SetParent(spiritRoot, false);
            glow.transform.localPosition = new Vector3(0f, 0.45f, 0.1f);
            glow.type = LightType.Point; glow.range = 2.2f; glow.intensity = 0.9f; glow.color = new Color(1f, 0.92f, 0.8f); glow.shadows = LightShadows.None;
            var motes = Sparkles("SpiritMotes", spiritRoot, new Vector3(0f, 0.35f, 0f), 0, 0.5f);
            var mm = motes.main; mm.loop = true; mm.playOnAwake = true;
            var em = motes.emission; em.rateOverTime = 6f;
            var comp = spiritRoot.gameObject.AddComponent<Companion>();
            comp.followOffset = followOffset;
            comp.flyHeight = FlyHeight(kind);
            comp.ghostMaterial = GhostMat();
            spiritRoot.gameObject.SetActive(false);
            st.spirit = comp;
            return st;
        }

        /// <summary>神獸配色。精靈版用這些顏色（微微自發光），石像版全部換成石頭。</summary>
        class Look
        {
            public Color fur, glow, accent, extra, iris, flower = new Color(1f, 0.68f, 0.78f), leaf = new Color(0.45f, 0.75f, 0.4f);
        }

        static Look LookOf(AnimalKind k)
        {
            switch (k)
            {
                case AnimalKind.Komainu: return new Look { fur = new Color(1f, 0.95f, 0.84f), glow = new Color(0.15f, 0.13f, 0.1f), accent = new Color(0.95f, 0.45f, 0.24f), extra = new Color(1f, 0.97f, 0.9f), iris = new Color(0.72f, 0.42f, 0.12f) };
                case AnimalKind.Owl: return new Look { fur = new Color(0.8f, 0.64f, 0.46f), glow = new Color(0.12f, 0.1f, 0.07f), accent = new Color(0.55f, 0.4f, 0.28f), extra = new Color(1f, 0.95f, 0.85f), iris = new Color(1f, 0.8f, 0.15f) };
                case AnimalKind.Kyubi: return new Look { fur = new Color(1f, 0.99f, 0.97f), glow = new Color(0.17f, 0.17f, 0.16f), accent = new Color(0.9f, 0.28f, 0.24f), extra = new Color(1f, 0.86f, 0.5f), iris = new Color(0.95f, 0.68f, 0.2f) };
                case AnimalKind.Kirin: return new Look { fur = new Color(0.97f, 0.87f, 0.6f), glow = new Color(0.16f, 0.13f, 0.07f), accent = new Color(1f, 0.68f, 0.28f), extra = new Color(1f, 0.97f, 0.88f), iris = new Color(0.15f, 0.72f, 0.45f) };
                case AnimalKind.Shika: return new Look { fur = new Color(0.82f, 0.62f, 0.44f), glow = new Color(0.12f, 0.09f, 0.06f), accent = new Color(0.62f, 0.44f, 0.3f), extra = new Color(1f, 0.95f, 0.85f), iris = new Color(0.12f, 0.42f, 0.22f) };
                case AnimalKind.Tanuki: return new Look { fur = new Color(0.7f, 0.5f, 0.32f), glow = new Color(0.12f, 0.08f, 0.05f), accent = new Color(0.32f, 0.23f, 0.17f), extra = new Color(1f, 0.97f, 0.92f), iris = new Color(0.32f, 0.2f, 0.12f) };
                case AnimalKind.Usagi: return new Look { fur = new Color(1f, 1f, 0.99f), glow = new Color(0.17f, 0.17f, 0.17f), accent = new Color(1f, 0.62f, 0.72f), extra = new Color(1f, 1f, 1f), iris = new Color(0.95f, 0.38f, 0.48f) };
                case AnimalKind.Baku: return new Look { fur = new Color(0.86f, 0.74f, 0.92f), glow = new Color(0.14f, 0.11f, 0.16f), accent = new Color(0.98f, 0.72f, 0.82f), extra = new Color(1f, 0.97f, 0.9f), iris = new Color(0.55f, 0.3f, 0.8f) };
                default: return new Look { fur = new Color(0.97f, 0.97f, 1f), glow = new Color(0.15f, 0.17f, 0.2f), accent = new Color(0.5f, 0.78f, 0.98f), extra = new Color(0.85f, 0.95f, 1f), iris = new Color(0.55f, 0.88f, 1f) };   // Ryujin
            }
        }

        static float SpiritScale(AnimalKind k)
        {
            switch (k)
            {
                case AnimalKind.Komainu: return 1.15f;
                case AnimalKind.Owl: return 1.3f;
                case AnimalKind.Kyubi: return 1.05f;
                case AnimalKind.Kirin: return 0.95f;
                case AnimalKind.Shika: return 1.0f;
                case AnimalKind.Tanuki: return 1.2f;
                case AnimalKind.Usagi: return 1.4f;
                case AnimalKind.Baku: return 1.0f;
                default: return 1.3f;
            }
        }

        static float StatueScale(AnimalKind k)
        {
            switch (k)
            {
                case AnimalKind.Komainu: return 1.3f;
                case AnimalKind.Owl: return 1.5f;
                case AnimalKind.Kyubi: return 1.05f;
                case AnimalKind.Kirin: return 0.8f;
                case AnimalKind.Shika: return 1.2f;
                case AnimalKind.Tanuki: return 1.35f;
                case AnimalKind.Usagi: return 1.6f;
                case AnimalKind.Baku: return 1.05f;
                default: return 1.4f;
            }
        }

        /// <summary>會飛的神獸（貓頭鷹、龍神）飛在玩家旁邊的高度；0 = 在地上走。</summary>
        static float FlyHeight(AnimalKind k) => k == AnimalKind.Owl ? 1.3f : k == AnimalKind.Ryujin ? 1.35f : 0f;

        /// <summary>
        /// 九隻神獸（正常比例、卡通渲染）。原點在腳底，正面朝 +Z。
        /// 走路的用 LegPivot_FL/FR/BL/BR；飛的用 Wing_L/R（拍翅）或 Wave_0..n（龍身擺動）；九尾狐的尾巴是 Sway_n。
        /// </summary>
        static Transform Beast(Transform parent, string name, AnimalKind kind, Palette p, Vector3 localPos, float scale, bool statue = false)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            root.localPosition = localPos;
            root.localScale = Vector3.one * scale;
            var b = LowPolyMeshes.Blob(10, 7);

            GameObject On(Transform par, string n, Mesh m, Material mat, Vector3 pos, Vector3 size, Vector3 euler)
            {
                var go = Shape(par, n, m, mat, pos, size);
                go.transform.localRotation = Quaternion.Euler(euler);
                return go;
            }
            GameObject Blob(string n, Material mat, Vector3 pos, Vector3 size, Vector3 euler = default) => On(root, n, b, mat, pos, size, euler);
            GameObject Cone(string n, Material mat, int seg, float r0, float r1, float h, Vector3 pos, Vector3 euler) => On(root, n, LowPolyMeshes.Frustum(seg, r0, r1, h), mat, pos, Vector3.one, euler);
            void Snout(Vector3 basePos, float r0, float r1, float len, float tiltDown, Material mat = null) => Cone("Snout", mat ?? p.fur, 7, r0, r1, len, basePos, new Vector3(90f + tiltDown, 0f, 0f));
            Transform Pivot(string n, Vector3 pos, Transform par = null)
            {
                var t = new GameObject(n).transform;
                t.SetParent(par ?? root, false);
                t.localPosition = pos;
                return t;
            }
            Transform Leg(Vector3 top, float len, float r, string tag, Material legMat = null, Material pawMat = null)
            {
                var pivot = Pivot("LegPivot_" + tag, top);
                Shape(pivot, "Leg", LowPolyMeshes.Frustum(6, r * 0.8f, r, len), legMat ?? p.fur, Vector3.down * len, Vector3.one);
                Shape(pivot, "Paw", b, pawMat ?? legMat ?? p.fur, Vector3.down * (len - 0.012f) + Vector3.forward * 0.012f, new Vector3(r * 2.2f, 0.03f, r * 3f));
                return pivot;
            }
            List<Transform> Legs(float len, float r, float x, float zf, float zb, float rBack = 1.15f, Material legMat = null, Material pawMat = null)
            {
                var list = new List<Transform>();
                foreach (float sx in new[] { -1f, 1f })
                {
                    list.Add(Leg(new Vector3(sx * x, len, zf), len, r, sx < 0 ? "FL" : "FR", legMat, pawMat));
                    list.Add(Leg(new Vector3(sx * x * 1.08f, len, zb), len, r * rBack, sx < 0 ? "BL" : "BR", legMat, pawMat));
                }
                return list;
            }
            // 眼睛：有顏色的虹膜（名稱 Eye，石像點亮時會發光）＋深色瞳孔
            void Eyes(Transform par, Vector3 head, float x, float y, float z, Vector3 size, float tilt = 0f)
            {
                foreach (float sx in new[] { -1f, 1f })
                {
                    On(par, "Eye", b, p.iris ?? p.eye, head + new Vector3(sx * x, y, z), size, new Vector3(0f, 0f, sx * -tilt));
                    On(par, "Pupil", b, p.eye, head + new Vector3(sx * x, y, z + size.z * 0.35f), new Vector3(size.x * 0.45f, size.y * 0.6f, size.z * 0.5f), new Vector3(0f, 0f, sx * -tilt));
                    On(par, "Glint", b, p.extra, head + new Vector3(sx * x + size.x * 0.18f, y + size.y * 0.2f, z + size.z * 0.5f), size * 0.22f, Vector3.zero);
                }
            }
            void Ring(string n, Material mat, Vector3 c, float rx, float ry, int count, float size, float tiltX = 0f)
            {
                for (int i = 0; i < count; i++)
                {
                    float a = i / (float)count * Mathf.PI * 2f;
                    Vector3 o = new Vector3(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry, 0f);
                    o = Quaternion.Euler(tiltX, 0f, 0f) * o;
                    Blob(n, mat, c + o, Vector3.one * size);
                }
            }
            void Bib(Vector3 pos, float r0, float r1, float h) => Cone("Bib", p.bib, 8, r0, r1, h, pos, new Vector3(215f, 0f, 0f));
            void Flower(Vector3 c, float s)
            {
                for (int i = 0; i < 5; i++)
                {
                    float a = i / 5f * Mathf.PI * 2f;
                    Blob("Petal", p.flower ?? p.accent, c + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * s, new Vector3(s * 1.1f, s * 1.1f, s * 0.5f));
                }
                Blob("FlowerHeart", p.gold, c + Vector3.forward * s * 0.2f, Vector3.one * s * 0.8f);
            }

            // 貼在身體表面的花紋（斑點、鱗片、羽紋）：沒有描邊、薄薄一層貼著曲面，看起來像畫上去的，不會凸起來
            void Patch(string n, Material mat, Vector3 center, Vector3 size, Vector3 dir, Vector3 patch)
            {
                Vector3 r = size * 0.5f;
                dir.Normalize();
                float k = 1f / Mathf.Sqrt(dir.x * dir.x / (r.x * r.x) + dir.y * dir.y / (r.y * r.y) + dir.z * dir.z / (r.z * r.z));
                Vector3 pt = dir * k;
                Vector3 nrm = new Vector3(pt.x / (r.x * r.x), pt.y / (r.y * r.y), pt.z / (r.z * r.z)).normalized;
                var go = Shape(root, n, b, Flat(mat), center + pt - nrm * 0.002f, new Vector3(patch.x, 0.004f, patch.z));
                go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, nrm);
            }
            // 小臉部花紋：只拿掉描邊
            GameObject Mark(string n, Material mat, Vector3 pos, Vector3 size, Vector3 euler = default) => On(root, n, b, Flat(mat), pos, size, euler);

            switch (kind)
            {
                case AnimalKind.Komainu:
                {
                    // 狛犬：奶油白加橘紅鬃毛、圓耳、短腿，紅繩結和金色護符，活潑的小守門員
                    Blob("Body", p.fur, new Vector3(0f, 0.23f, -0.02f), new Vector3(0.22f, 0.2f, 0.34f));
                    Blob("Chest", p.fur, new Vector3(0f, 0.25f, 0.1f), new Vector3(0.2f, 0.2f, 0.17f));
                    Legs(0.14f, 0.03f, 0.065f, 0.1f, -0.12f, 1.05f, null, p.extra);
                    Vector3 h = new Vector3(0f, 0.4f, 0.18f);
                    for (int i = 0; i < 14; i++)
                    {
                        float a = i / 14f * Mathf.PI * 2f;
                        Blob("Mane", p.accent, h + new Vector3(Mathf.Cos(a) * 0.12f, Mathf.Sin(a) * 0.105f, -0.05f), Vector3.one * 0.08f);
                    }
                    Blob("Mane", p.accent, new Vector3(0f, 0.3f, 0.2f), new Vector3(0.12f, 0.1f, 0.07f));
                    Blob("Head", p.fur, h, new Vector3(0.2f, 0.17f, 0.17f));
                    Snout(h + new Vector3(0f, -0.035f, 0.06f), 0.05f, 0.042f, 0.06f, 4f, p.extra);
                    Blob("Nose", p.eye, h + new Vector3(0f, -0.028f, 0.125f), new Vector3(0.042f, 0.026f, 0.02f));
                    Blob("Mouth", p.accent, h + new Vector3(0f, -0.07f, 0.1f), new Vector3(0.05f, 0.015f, 0.02f));
                    Eyes(root, h, 0.055f, 0.02f, 0.075f, new Vector3(0.036f, 0.034f, 0.02f));
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        Blob("Brow", p.accent, h + new Vector3(sx * 0.055f, 0.055f, 0.075f), new Vector3(0.04f, 0.016f, 0.02f), new Vector3(0f, 0f, sx * -12f));
                        Blob("Ear", p.fur, h + new Vector3(sx * 0.085f, 0.075f, 0f), new Vector3(0.05f, 0.05f, 0.03f));
                        Blob("EarInner", p.accent, h + new Vector3(sx * 0.085f, 0.075f, 0.012f), new Vector3(0.03f, 0.03f, 0.012f));
                    }
                    Blob("Tail", p.accent, new Vector3(0f, 0.3f, -0.2f), new Vector3(0.08f, 0.1f, 0.07f));
                    Blob("Tail", p.accent, new Vector3(0f, 0.38f, -0.22f), new Vector3(0.09f, 0.1f, 0.07f));
                    Blob("Tail", p.accent, new Vector3(0f, 0.45f, -0.18f), new Vector3(0.07f, 0.08f, 0.06f));
                    Ring("Cord", p.bib, new Vector3(0f, 0.32f, 0.17f), 0.09f, 0.07f, 12, 0.03f, 35f);
                    foreach (float sx in new[] { -1f, 1f }) Blob("Knot", p.bib, new Vector3(sx * 0.03f, 0.3f, 0.245f), new Vector3(0.045f, 0.03f, 0.02f), new Vector3(0f, 0f, sx * 25f));
                    Box("Omamori", root, new Vector3(0f, 0.25f, 0.255f), new Vector3(0.045f, 0.06f, 0.012f), p.gold);
                    break;
                }
                case AnimalKind.Owl:
                {
                    // 貓頭鷹：奶油白臉和肚子、淺棕羽毛、大圓眼、頭上兩撮角羽、額頭月紋、脖子小鈴鐺
                    Blob("Body", p.fur, new Vector3(0f, 0.2f, 0f), new Vector3(0.2f, 0.26f, 0.2f));
                    Blob("Belly", p.extra, new Vector3(0f, 0.18f, 0.06f), new Vector3(0.15f, 0.2f, 0.1f));
                    foreach (var d in new[] { new Vector3(-0.35f, 0.25f, 1f), new Vector3(0.35f, 0.25f, 1f), new Vector3(0f, -0.1f, 1f), new Vector3(-0.4f, -0.45f, 1f), new Vector3(0.4f, -0.45f, 1f) })
                        Patch("Chevron", p.accent, new Vector3(0f, 0.18f, 0.06f), new Vector3(0.15f, 0.2f, 0.1f), d, new Vector3(0.026f, 0f, 0.012f));
                    Vector3 h = new Vector3(0f, 0.36f, 0.01f);
                    Blob("Head", p.fur, h, new Vector3(0.2f, 0.17f, 0.18f));
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        Blob("FaceDisc", p.extra, h + new Vector3(sx * 0.046f, 0f, 0.07f), new Vector3(0.085f, 0.09f, 0.03f));
                        Cone("EarTuft", p.fur, 4, 0.025f, 0f, 0.075f, h + new Vector3(sx * 0.07f, 0.065f, 0f), new Vector3(0f, 0f, -sx * 25f));
                        var wing = Pivot(sx < 0 ? "Wing_L" : "Wing_R", new Vector3(sx * 0.1f, 0.27f, 0f));
                        On(wing, "Wing", b, p.fur, new Vector3(sx * 0.03f, -0.07f, -0.01f), new Vector3(0.05f, 0.17f, 0.13f), new Vector3(0f, 0f, sx * 8f));
                        On(wing, "WingTip", b, p.accent, new Vector3(sx * 0.035f, -0.15f, -0.03f), new Vector3(0.04f, 0.06f, 0.08f), Vector3.zero);
                        Blob("Talon", p.gold, new Vector3(sx * 0.04f, 0.075f, 0.05f), new Vector3(0.04f, 0.02f, 0.05f));
                    }
                    Eyes(root, h, 0.046f, 0.005f, 0.088f, new Vector3(0.055f, 0.055f, 0.02f));
                    Cone("Beak", p.accent, 4, 0.016f, 0f, 0.045f, h + new Vector3(0f, -0.03f, 0.09f), new Vector3(150f, 0f, 0f));
                    Mark("Moon", p.gold, h + new Vector3(0f, 0.055f, 0.08f), new Vector3(0.03f, 0.02f, 0.01f));
                    Blob("Tail", p.accent, new Vector3(0f, 0.1f, -0.11f), new Vector3(0.1f, 0.04f, 0.08f), new Vector3(-30f, 0f, 0f));
                    Ring("Cord", p.bib, new Vector3(0f, 0.29f, 0.03f), 0.08f, 0.06f, 10, 0.022f, 70f);
                    Blob("Bell", p.gold, new Vector3(0f, 0.27f, 0.11f), Vector3.one * 0.028f);
                    break;
                }
                case AnimalKind.Kyubi:
                {
                    // 九尾狐：雪白、九條蓬鬆大尾巴（尾尖淡金）、紅頸繩金鈴鐺、琥珀金眼，優雅有神明氣質
                    Blob("Body", p.fur, new Vector3(0f, 0.37f, -0.02f), new Vector3(0.18f, 0.17f, 0.44f));
                    Blob("Chest", p.fur, new Vector3(0f, 0.39f, 0.14f), new Vector3(0.17f, 0.18f, 0.18f));
                    Legs(0.3f, 0.024f, 0.055f, 0.15f, -0.17f);
                    Cone("Neck", p.fur, 7, 0.06f, 0.048f, 0.18f, new Vector3(0f, 0.4f, 0.19f), new Vector3(35f, 0f, 0f));
                    Vector3 h = new Vector3(0f, 0.58f, 0.31f);
                    Blob("Head", p.fur, h, new Vector3(0.14f, 0.12f, 0.15f));
                    Snout(h + new Vector3(0f, -0.02f, 0.05f), 0.042f, 0.012f, 0.13f, 8f);
                    Blob("Nose", p.eye, h + new Vector3(0f, -0.04f, 0.18f), Vector3.one * 0.02f);
                    Eyes(root, h, 0.042f, 0.018f, 0.065f, new Vector3(0.028f, 0.017f, 0.014f), 15f);
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        Cone("Ear", p.fur, 4, 0.04f, 0f, 0.11f, h + new Vector3(sx * 0.045f, 0.045f, 0f), new Vector3(-5f, 45f, -sx * 12f));
                        Cone("EarInner", p.accent, 4, 0.023f, 0f, 0.075f, h + new Vector3(sx * 0.046f, 0.05f, 0.012f), new Vector3(-5f, 45f, -sx * 12f));
                        Mark("Kumadori", p.accent, h + new Vector3(sx * 0.045f, 0f, 0.075f), new Vector3(0.03f, 0.008f, 0.012f), new Vector3(0f, 0f, sx * 20f));
                    }
                    Mark("Mark", p.accent, h + new Vector3(0f, 0.045f, 0.06f), new Vector3(0.012f, 0.03f, 0.01f));
                    for (int i = 0; i < 9; i++)
                    {
                        float t = i / 8f;
                        var tail = Pivot("Sway_" + i, new Vector3(0f, 0.4f, -0.2f));
                        tail.localRotation = Quaternion.Euler(30f + Mathf.Sin(t * Mathf.PI) * 30f, Mathf.Lerp(-80f, 80f, t), 0f);
                        On(tail, "Tail", b, p.fur, new Vector3(0f, 0f, -0.15f), new Vector3(0.085f, 0.085f, 0.28f), Vector3.zero);
                        On(tail, "TailTip", b, p.extra, new Vector3(0f, 0f, -0.3f), new Vector3(0.065f, 0.065f, 0.1f), Vector3.zero);
                    }
                    Ring("Cord", p.bib, new Vector3(0f, 0.47f, 0.24f), 0.07f, 0.06f, 12, 0.025f, 40f);
                    Blob("Bell", p.gold, new Vector3(0f, 0.42f, 0.3f), Vector3.one * 0.034f);
                    break;
                }
                case AnimalKind.Kirin:
                {
                    // 麒麟：高大挺拔（脖子幾乎直立）、龍形的臉配長鬚、兩支往後掠的短角、
                    // 從頭頂一路到背上的金色火焰鬃毛、胸前和背上成排的鱗片、四隻蹄踩著小雲朵、獅子般的大尾巴、翡翠綠眼
                    Blob("Body", p.fur, new Vector3(0f, 0.62f, -0.03f), new Vector3(0.24f, 0.25f, 0.56f));
                    Blob("Belly", p.extra, new Vector3(0f, 0.55f, 0f), new Vector3(0.2f, 0.15f, 0.44f));
                    Blob("Chest", p.extra, new Vector3(0f, 0.68f, 0.2f), new Vector3(0.21f, 0.27f, 0.2f));
                    foreach (var leg in Legs(0.54f, 0.03f, 0.065f, 0.19f, -0.21f, 1.15f, null, p.gold))
                    {
                        On(leg, "LegHalo", LowPolyMeshes.Frustum(10, 0.05f, 0.05f, 0.012f), p.gold, Vector3.down * 0.38f, Vector3.one, Vector3.zero);
                        for (int c = 0; c < 3; c++)
                            On(leg, "HoofCloud", b, p.extra, Vector3.down * 0.53f + new Vector3((c - 1) * 0.035f, 0f, (c == 1 ? -0.02f : 0.01f)), new Vector3(0.05f, 0.03f, 0.05f), Vector3.zero);
                    }
                    Cone("Neck", p.fur, 7, 0.08f, 0.055f, 0.36f, new Vector3(0f, 0.7f, 0.22f), new Vector3(12f, 0f, 0f));
                    Vector3 h = new Vector3(0f, 1.08f, 0.3f);
                    Blob("Head", p.fur, h, new Vector3(0.13f, 0.12f, 0.16f));
                    Snout(h + new Vector3(0f, -0.02f, 0.05f), 0.055f, 0.045f, 0.13f, 6f, p.fur);
                    Blob("Lip", p.extra, h + new Vector3(0f, -0.05f, 0.14f), new Vector3(0.09f, 0.035f, 0.06f));
                    Blob("Nose", p.gold, h + new Vector3(0f, -0.01f, 0.18f), new Vector3(0.05f, 0.03f, 0.03f));
                    Eyes(root, h, 0.05f, 0.025f, 0.05f, new Vector3(0.03f, 0.024f, 0.018f), 10f);
                    Mark("Crest", p.gold, h + new Vector3(0f, 0.055f, 0.06f), new Vector3(0.018f, 0.03f, 0.008f));
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        Blob("Brow", p.accent, h + new Vector3(sx * 0.05f, 0.055f, 0.05f), new Vector3(0.045f, 0.018f, 0.025f), new Vector3(0f, 0f, sx * -15f));
                        Cone("Horn", p.gold, 5, 0.016f, 0f, 0.13f, h + new Vector3(sx * 0.035f, 0.06f, -0.03f), new Vector3(-62f, 0f, -sx * 10f));
                        Cone("Whisker", p.accent, 4, 0.006f, 0.002f, 0.2f, h + new Vector3(sx * 0.05f, -0.03f, 0.15f), new Vector3(-105f, 0f, -sx * 55f));
                        Blob("Ear", p.fur, h + new Vector3(sx * 0.07f, 0.03f, -0.05f), new Vector3(0.06f, 0.022f, 0.03f), new Vector3(0f, sx * -25f, sx * 15f));
                        for (int i = 0; i < 6; i++)
                            Patch("Scale", p.gold, new Vector3(0f, 0.62f, -0.03f), new Vector3(0.24f, 0.25f, 0.56f), new Vector3(sx, 0.1f + (i % 2) * 0.3f, -0.75f + i * 0.28f), new Vector3(0.035f, 0f, 0.045f));
                    }
                    for (int i = 0; i < 4; i++)
                        Patch("ChestScale", p.gold, new Vector3(0f, 0.68f, 0.2f), new Vector3(0.21f, 0.27f, 0.2f), new Vector3(0f, -0.6f + i * 0.35f, 1f), new Vector3(0.06f - i * 0.007f, 0f, 0.025f));
                    // 火焰鬃毛：頭頂 → 脖子後 → 背上
                    for (int i = 0; i < 12; i++)
                    {
                        float t = i / 11f;
                        Vector3 mp = t < 0.5f
                            ? Vector3.Lerp(h + new Vector3(0f, 0.06f, -0.06f), new Vector3(0f, 0.8f, 0.14f), t * 2f)
                            : Vector3.Lerp(new Vector3(0f, 0.8f, 0.14f), new Vector3(0f, 0.76f, -0.25f), (t - 0.5f) * 2f);
                        float sz = Mathf.Lerp(0.1f, 0.06f, t);
                        Blob("Mane", p.accent, mp + new Vector3(0f, 0.03f, -0.02f), new Vector3(0.05f, sz * 1.4f, sz), new Vector3(-40f, 0f, 0f));
                    }
                    Blob("Beard", p.accent, h + new Vector3(0f, -0.1f, 0.06f), new Vector3(0.05f, 0.09f, 0.04f), new Vector3(15f, 0f, 0f));
                    Blob("Tail", p.fur, new Vector3(0f, 0.66f, -0.33f), new Vector3(0.05f, 0.05f, 0.12f), new Vector3(35f, 0f, 0f));
                    Blob("TailFlame", p.accent, new Vector3(0f, 0.58f, -0.41f), new Vector3(0.1f, 0.15f, 0.11f));
                    Blob("TailFlame", p.accent, new Vector3(0f, 0.68f, -0.44f), new Vector3(0.07f, 0.1f, 0.08f));
                    break;
                }
                case AnimalKind.Shika:
                {
                    // 小鹿神：圓滾滾的小鹿寶寶（比麒麟矮很多），大頭大耳、大眼睛、淺棕帶奶白斑點、
                    // 小小的鹿角上開著花和嫩葉、脖子一圈花環、綠色鈴鐺
                    Blob("Body", p.fur, new Vector3(0f, 0.33f, -0.02f), new Vector3(0.2f, 0.2f, 0.32f));
                    Blob("Belly", p.extra, new Vector3(0f, 0.29f, 0.02f), new Vector3(0.15f, 0.13f, 0.24f));
                    Legs(0.28f, 0.022f, 0.055f, 0.1f, -0.12f, 1.15f, null, p.accent);
                    Cone("Neck", p.fur, 7, 0.055f, 0.045f, 0.12f, new Vector3(0f, 0.38f, 0.12f), new Vector3(25f, 0f, 0f));
                    Vector3 h = new Vector3(0f, 0.53f, 0.18f);
                    Blob("Head", p.fur, h, new Vector3(0.15f, 0.14f, 0.15f));
                    Snout(h + new Vector3(0f, -0.03f, 0.05f), 0.04f, 0.028f, 0.06f, 15f, p.extra);
                    Blob("Nose", p.eye, h + new Vector3(0f, -0.045f, 0.11f), Vector3.one * 0.022f);
                    Eyes(root, h, 0.045f, 0.012f, 0.06f, new Vector3(0.036f, 0.04f, 0.02f));
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        Blob("Ear", p.fur, h + new Vector3(sx * 0.095f, 0.03f, -0.02f), new Vector3(0.1f, 0.04f, 0.055f), new Vector3(0f, sx * -15f, sx * 10f));
                        Blob("EarInner", p.flower, h + new Vector3(sx * 0.095f, 0.032f, -0.008f), new Vector3(0.065f, 0.022f, 0.025f), new Vector3(0f, sx * -15f, sx * 10f));
                        Mark("Blush", p.flower, h + new Vector3(sx * 0.055f, -0.025f, 0.06f), new Vector3(0.025f, 0.014f, 0.01f));
                        Cone("Antler", p.extra, 5, 0.011f, 0.008f, 0.06f, h + new Vector3(sx * 0.03f, 0.06f, -0.01f), new Vector3(-8f, 0f, -sx * 15f));
                        Vector3 tip = h + new Vector3(sx * 0.048f, 0.12f, -0.02f);
                        Flower(tip, 0.014f);
                        Blob("Leaf", p.leaf, tip + new Vector3(sx * 0.025f, -0.02f, -0.01f), new Vector3(0.028f, 0.011f, 0.016f), new Vector3(0f, 0f, sx * 30f));
                        Blob("Leaf", p.leaf, tip + new Vector3(-sx * 0.02f, -0.03f, 0.005f), new Vector3(0.025f, 0.01f, 0.014f), new Vector3(0f, 0f, -sx * 25f));
                    }
                    foreach (var d in new[] { new Vector3(0.7f, 0.6f, -0.2f), new Vector3(-0.7f, 0.6f, 0.15f), new Vector3(0.65f, 0.45f, -0.6f), new Vector3(-0.65f, 0.5f, -0.45f), new Vector3(0.2f, 1f, 0.1f), new Vector3(-0.2f, 1f, -0.35f), new Vector3(0.75f, 0.3f, 0.35f), new Vector3(-0.75f, 0.25f, -0.75f) })
                        Patch("Spot", p.extra, new Vector3(0f, 0.33f, -0.02f), new Vector3(0.2f, 0.2f, 0.32f), d, new Vector3(0.03f, 0f, 0.035f));
                    for (int i = 0; i < 10; i++)
                    {
                        float a = i / 10f * Mathf.PI * 2f;
                        Vector3 o = Quaternion.Euler(30f, 0f, 0f) * new Vector3(Mathf.Cos(a) * 0.07f, Mathf.Sin(a) * 0.06f, 0f);
                        if (i % 2 == 0) Flower(new Vector3(0f, 0.42f, 0.15f) + o, 0.012f);
                        else Blob("Leaf", p.leaf, new Vector3(0f, 0.42f, 0.15f) + o, new Vector3(0.026f, 0.012f, 0.016f));
                    }
                    Blob("Bell", p.leaf, new Vector3(0f, 0.37f, 0.2f), Vector3.one * 0.032f);
                    Blob("Tail", p.extra, new Vector3(0f, 0.38f, -0.18f), new Vector3(0.05f, 0.06f, 0.04f), new Vector3(-30f, 0f, 0f));
                    break;
                }
                case AnimalKind.Tanuki:
                {
                    // 狸貓：暖棕、白肚皮、圓滾滾、短耳、大尾巴、斗笠、腰邊掛小酒壺
                    Blob("Body", p.fur, new Vector3(0f, 0.22f, -0.02f), new Vector3(0.26f, 0.24f, 0.36f));
                    Blob("Belly", p.extra, new Vector3(0f, 0.19f, 0.08f), new Vector3(0.19f, 0.19f, 0.18f));
                    Legs(0.12f, 0.03f, 0.07f, 0.1f, -0.12f, 1.1f, p.accent);
                    Vector3 h = new Vector3(0f, 0.36f, 0.17f);
                    Blob("Head", p.fur, h, new Vector3(0.17f, 0.15f, 0.15f));
                    Blob("Cheek", p.extra, h + new Vector3(0f, -0.035f, 0.05f), new Vector3(0.12f, 0.06f, 0.06f));
                    Snout(h + new Vector3(0f, -0.025f, 0.06f), 0.035f, 0.018f, 0.06f, 8f, p.extra);
                    Blob("Nose", p.eye, h + new Vector3(0f, -0.032f, 0.125f), Vector3.one * 0.022f);
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        Blob("Mask", p.accent, h + new Vector3(sx * 0.042f, 0.005f, 0.056f), new Vector3(0.055f, 0.036f, 0.028f), new Vector3(0f, 0f, sx * 20f));
                        Blob("Ear", p.accent, h + new Vector3(sx * 0.06f, 0.065f, -0.01f), new Vector3(0.04f, 0.03f, 0.025f));
                    }
                    Eyes(root, h, 0.044f, 0.01f, 0.074f, new Vector3(0.022f, 0.02f, 0.012f));
                    Blob("Tail", p.fur, new Vector3(0f, 0.2f, -0.22f), new Vector3(0.12f, 0.12f, 0.12f));
                    Blob("TailStripe", p.accent, new Vector3(0f, 0.165f, -0.29f), new Vector3(0.11f, 0.1f, 0.07f));
                    Blob("Tail", p.fur, new Vector3(0f, 0.13f, -0.34f), new Vector3(0.1f, 0.09f, 0.08f));
                    Blob("TailTip", p.accent, new Vector3(0f, 0.1f, -0.385f), new Vector3(0.07f, 0.07f, 0.06f));
                    Cone("Kasa", p.gold, 10, 0.14f, 0.005f, 0.075f, h + new Vector3(0f, 0.055f, -0.01f), new Vector3(-10f, 0f, 0f));
                    Cone("KasaTop", p.accent, 10, 0.02f, 0.012f, 0.02f, h + new Vector3(0f, 0.125f, -0.02f), new Vector3(-10f, 0f, 0f));
                    // 小酒壺（德利）掛在右腰
                    Blob("Tokkuri", p.extra, new Vector3(0.14f, 0.18f, 0.03f), new Vector3(0.05f, 0.065f, 0.05f));
                    Cone("TokkuriNeck", p.extra, 7, 0.014f, 0.01f, 0.04f, new Vector3(0.14f, 0.21f, 0.03f), Vector3.zero);
                    Blob("TokkuriBand", p.accent, new Vector3(0.14f, 0.2f, 0.03f), new Vector3(0.035f, 0.012f, 0.035f));
                    Blob("Cord", p.bib, new Vector3(0.12f, 0.25f, 0.03f), new Vector3(0.01f, 0.05f, 0.01f), new Vector3(0f, 0f, 20f));
                    Bib(new Vector3(0f, 0.3f, 0.2f), 0.075f, 0.05f, 0.05f);
                    break;
                }
                case AnimalKind.Usagi:
                {
                    // 兔神：雪白、長耳、圓臉、短尾巴、粉色小花、紅色御守、淡紅眼、額頭月牙
                    Blob("Body", p.fur, new Vector3(0f, 0.17f, -0.02f), new Vector3(0.17f, 0.17f, 0.27f));
                    foreach (float sx in new[] { -1f, 1f })
                        Blob("Haunch", p.fur, new Vector3(sx * 0.06f, 0.13f, -0.08f), new Vector3(0.08f, 0.13f, 0.15f));
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        Leg(new Vector3(sx * 0.04f, 0.1f, 0.08f), 0.1f, 0.018f, sx < 0 ? "FL" : "FR");
                        Leg(new Vector3(sx * 0.055f, 0.09f, -0.07f), 0.09f, 0.024f, sx < 0 ? "BL" : "BR");
                    }
                    Vector3 h = new Vector3(0f, 0.3f, 0.1f);
                    Blob("Head", p.fur, h, new Vector3(0.13f, 0.12f, 0.12f));
                    Blob("Muzzle", p.extra, h + new Vector3(0f, -0.028f, 0.055f), new Vector3(0.06f, 0.04f, 0.04f));
                    Blob("Nose", p.accent, h + new Vector3(0f, -0.014f, 0.074f), new Vector3(0.016f, 0.011f, 0.01f));
                    foreach (float sx in new[] { -1f, 1f }) Mark("Blush", p.accent, h + new Vector3(sx * 0.05f, -0.025f, 0.045f), new Vector3(0.025f, 0.014f, 0.01f));
                    Eyes(root, h, 0.045f, 0.012f, 0.038f, new Vector3(0.022f, 0.026f, 0.018f));
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        Blob("Ear", p.fur, h + new Vector3(sx * 0.028f, 0.11f, -0.025f), new Vector3(0.036f, 0.17f, 0.022f), new Vector3(-12f, 0f, -sx * 9f));
                        Blob("EarInner", p.accent, h + new Vector3(sx * 0.028f, 0.11f, -0.013f), new Vector3(0.02f, 0.13f, 0.01f), new Vector3(-12f, 0f, -sx * 9f));
                    }
                    Flower(h + new Vector3(0.055f, 0.05f, 0.02f), 0.013f);
                    Flower(h + new Vector3(0.075f, 0.02f, 0.0f), 0.01f);
                    Mark("Moon", p.gold, h + new Vector3(0f, 0.05f, 0.05f), new Vector3(0.028f, 0.02f, 0.01f));
                    Blob("Tail", p.extra, new Vector3(0f, 0.2f, -0.17f), Vector3.one * 0.06f);
                    Ring("Cord", p.gold, new Vector3(0f, 0.24f, 0.1f), 0.05f, 0.04f, 10, 0.015f, 60f);
                    Box("Omamori", root, new Vector3(0f, 0.2f, 0.16f), new Vector3(0.035f, 0.05f, 0.01f), p.bib);
                    Box("OmamoriMark", root, new Vector3(0f, 0.205f, 0.166f), new Vector3(0.015f, 0.02f, 0.004f), p.gold);
                    break;
                }
                case AnimalKind.Baku:
                {
                    // 夢貘：淡粉紫與奶油白、短象鼻、圓耳、熊般身體、額頭星星紋、身上雲朵花紋、紫眼，慵懶療癒
                    Blob("Body", p.fur, new Vector3(0f, 0.29f, -0.02f), new Vector3(0.3f, 0.28f, 0.44f));
                    Blob("Saddle", p.extra, new Vector3(0f, 0.32f, -0.1f), new Vector3(0.31f, 0.24f, 0.26f));
                    Legs(0.16f, 0.045f, 0.09f, 0.13f, -0.16f, 1.05f);
                    Vector3 h = new Vector3(0f, 0.38f, 0.24f);
                    Blob("Head", p.fur, h, new Vector3(0.2f, 0.18f, 0.18f));
                    Cone("Trunk", p.fur, 7, 0.042f, 0.03f, 0.1f, h + new Vector3(0f, -0.03f, 0.08f), new Vector3(125f, 0f, 0f));
                    Blob("TrunkTip", p.accent, h + new Vector3(0f, -0.11f, 0.14f), new Vector3(0.04f, 0.025f, 0.035f));
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        Blob("Ear", p.fur, h + new Vector3(sx * 0.085f, 0.075f, -0.02f), new Vector3(0.065f, 0.065f, 0.03f));
                        Blob("EarInner", p.accent, h + new Vector3(sx * 0.085f, 0.075f, -0.005f), new Vector3(0.04f, 0.04f, 0.012f));
                    }
                    Eyes(root, h, 0.055f, 0.02f, 0.075f, new Vector3(0.032f, 0.022f, 0.018f), 8f);
                    for (int i = 0; i < 5; i++)
                        Mark("Star", p.gold, h + new Vector3(0f, 0.06f, 0.08f) + Quaternion.Euler(0f, 0f, i * 72f) * new Vector3(0f, 0.012f, 0f), new Vector3(0.008f, 0.024f, 0.006f), new Vector3(0f, 0f, i * 72f));
                    foreach (float sx in new[] { -1f, 1f })
                        foreach (var d in new[] { new Vector3(1f, -0.05f, 0.35f), new Vector3(1f, 0.15f, 0.15f), new Vector3(1f, -0.15f, 0f) })
                            Patch("Cloud", p.extra, new Vector3(0f, 0.29f, -0.02f), new Vector3(0.3f, 0.28f, 0.44f), new Vector3(sx * d.x, d.y, d.z), new Vector3(0.045f, 0f, 0.055f));
                    Blob("Tail", p.fur, new Vector3(0f, 0.3f, -0.24f), Vector3.one * 0.045f);
                    Bib(new Vector3(0f, 0.32f, 0.26f), 0.09f, 0.065f, 0.05f);
                    break;
                }
                default:
                {
                    // 龍神：珍珠白與淡水藍的小龍，龍角、長鬍鬚、背鰭、水滴額飾、藍色雲紋、冰藍眼。飛在空中、身體像水波一樣擺動
                    const int segs = 9;
                    Transform headSeg = null;
                    for (int i = 0; i < segs; i++)
                    {
                        float t = i / (float)(segs - 1);
                        float r = Mathf.Lerp(0.075f, 0.03f, t);
                        var seg = Pivot("Wave_" + i, new Vector3(0f, 0.28f, 0.05f - i * 0.085f));
                        if (statue)
                        {
                            // 石像：龍身從底部尾巴開始一圈圈盤上來，頭在最上面抬起看著參道
                            int k = segs - 1 - i;
                            float ang = k * 58f * Mathf.Deg2Rad + Mathf.PI;
                            float rad = Mathf.Lerp(0.2f, 0.09f, k / (float)(segs - 1));
                            seg.localPosition = new Vector3(Mathf.Cos(ang) * rad, 0.05f + k * 0.032f, Mathf.Sin(ang) * rad);
                            seg.localRotation = Quaternion.LookRotation(new Vector3(-Mathf.Sin(ang), 0.15f, Mathf.Cos(ang)), Vector3.up);
                            if (i == 0) { seg.localPosition = new Vector3(0f, 0.4f, 0.07f); seg.localRotation = Quaternion.Euler(-15f, 0f, 0f); }
                        }
                        On(seg, "Seg", b, p.fur, Vector3.zero, new Vector3(r * 2f, r * 2f, 0.12f), Vector3.zero);
                        On(seg, "Belly", b, p.extra, new Vector3(0f, -r * 0.5f, 0f), new Vector3(r * 1.6f, r * 1.1f, 0.1f), Vector3.zero);
                        On(seg, "Fin", LowPolyMeshes.Frustum(3, r * 0.5f, 0f, r * 0.9f), p.accent, new Vector3(0f, r * 0.85f, 0f), Vector3.one, new Vector3(-20f, 0f, 0f));
                        if (i % 2 == 1)
                            foreach (float sx in new[] { -1f, 1f })
                                On(seg, "Cloud", b, Flat(p.accent), new Vector3(sx * r * 0.95f, 0f, 0f), new Vector3(0.008f, r * 0.8f, 0.05f), Vector3.zero);
                        if (i == 2 || i == 6)
                            foreach (float sx in new[] { -1f, 1f })
                            {
                                On(seg, "Leg", LowPolyMeshes.Frustum(5, 0.012f, 0.016f, 0.07f), p.fur, new Vector3(sx * r * 0.8f, -r * 0.2f, 0f), Vector3.one, new Vector3(0f, 0f, 180f - sx * 25f));
                                On(seg, "Claw", b, p.gold, new Vector3(sx * (r * 0.8f + 0.03f), -r * 0.2f - 0.065f, 0.01f), new Vector3(0.025f, 0.012f, 0.03f), Vector3.zero);
                            }
                        if (i == segs - 1)
                            On(seg, "TailFin", b, p.accent, new Vector3(0f, 0.01f, -0.06f), new Vector3(0.012f, 0.08f, 0.08f), Vector3.zero);
                        if (i == 0) headSeg = seg;
                    }
                    var hs = headSeg;
                    Vector3 h = new Vector3(0f, 0.02f, 0.1f);
                    On(hs, "Head", b, p.fur, h, new Vector3(0.12f, 0.1f, 0.15f), Vector3.zero);
                    On(hs, "Snout", LowPolyMeshes.Frustum(7, 0.045f, 0.035f, 0.08f), p.fur, h + new Vector3(0f, -0.015f, 0.05f), Vector3.one, new Vector3(92f, 0f, 0f));
                    On(hs, "Nose", b, p.accent, h + new Vector3(0f, -0.005f, 0.13f), new Vector3(0.04f, 0.02f, 0.02f), Vector3.zero);
                    Eyes(hs, h, 0.04f, 0.02f, 0.05f, new Vector3(0.026f, 0.022f, 0.018f), 12f);
                    On(hs, "Drop", b, p.accent, h + new Vector3(0f, 0.045f, 0.06f), new Vector3(0.018f, 0.028f, 0.01f), Vector3.zero);
                    On(hs, "DropRim", b, p.gold, h + new Vector3(0f, 0.045f, 0.056f), new Vector3(0.024f, 0.034f, 0.008f), Vector3.zero);
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        On(hs, "Horn", LowPolyMeshes.Frustum(5, 0.012f, 0.004f, 0.11f), p.gold, h + new Vector3(sx * 0.03f, 0.04f, -0.02f), Vector3.one, new Vector3(-55f, 0f, -sx * 15f));
                        On(hs, "HornBranch", LowPolyMeshes.Frustum(5, 0.007f, 0.002f, 0.045f), p.gold, h + new Vector3(sx * 0.04f, 0.08f, -0.06f), Vector3.one, new Vector3(-10f, 0f, -sx * 35f));
                        On(hs, "Whisker", LowPolyMeshes.Frustum(4, 0.005f, 0.002f, 0.17f), p.accent, h + new Vector3(sx * 0.035f, -0.02f, 0.11f), Vector3.one, new Vector3(-100f, 0f, -sx * 50f));
                        On(hs, "Mane", b, p.accent, h + new Vector3(sx * 0.05f, 0.01f, -0.06f), new Vector3(0.04f, 0.05f, 0.06f), Vector3.zero);
                    }
                    break;
                }
            }
            return root;
        }

        /// <summary>
        /// 一圈遠山＋一圈近丘把森林圍起來，看得出這裡是山谷裡的參道，不會望向空蕩蕩的地平線。
        /// </summary>
        static void Mountains(Transform parent, System.Random rng, Vector3 center, float hillR)
        {
            var root = new GameObject("Mountains").transform;
            root.SetParent(parent);
            float farR = hillR + 22f;
            var far = new[] { Toon("MountainFarA", new Color(0.24f, 0.3f, 0.42f), 3f, null, 0.25f), Toon("MountainFarB", new Color(0.28f, 0.33f, 0.46f), 3f, null, 0.25f) };
            var near = new[] { Toon("HillA", new Color(0.24f, 0.36f, 0.32f), 2.6f, null, 0.2f), Toon("HillB", new Color(0.28f, 0.4f, 0.33f), 2.6f, null, 0.2f) };
            var snow = Toon("MountainTop", new Color(0.72f, 0.76f, 0.88f), 2f, null, 0.3f);
            // 遠山
            for (int i = 0, n = Mathf.RoundToInt(22f * farR / 55f); i < n; i++)
            {
                float a = (i + (float)rng.NextDouble() * 0.5f) / n * Mathf.PI * 2f;
                float r = farR + (float)rng.NextDouble() * 10f;
                float h = 18f + (float)rng.NextDouble() * 14f;
                float br = 13f + (float)rng.NextDouble() * 6f;
                var m = Shape(root, "Mountain", LowPolyMeshes.Frustum(7, br, br * 0.08f, h), far[i % 2], center + new Vector3(Mathf.Cos(a) * r, -1f, Mathf.Sin(a) * r), Vector3.one);
                m.transform.localRotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                if (h > 26f)
                    Shape(m.transform, "Snow", LowPolyMeshes.Frustum(7, br * 0.28f, br * 0.02f, h * 0.24f), snow, new Vector3(0f, h * 0.76f + 0.05f, 0f), Vector3.one);
            }
            // 近丘（森林後面的圓緩山坡）
            for (int i = 0, n = Mathf.RoundToInt(26f * hillR / 33f); i < n; i++)
            {
                float a = (i + (float)rng.NextDouble() * 0.6f) / n * Mathf.PI * 2f;
                float r = hillR + (float)rng.NextDouble() * 6f;
                float h = 5f + (float)rng.NextDouble() * 5f;
                var hill = Shape(root, "Hill", LowPolyMeshes.Blob(8, 5), near[i % 2], center + new Vector3(Mathf.Cos(a) * r, -h * 0.25f, Mathf.Sin(a) * r), new Vector3(16f + (float)rng.NextDouble() * 6f, h * 2f, 12f));
                hill.transform.localRotation = Quaternion.Euler(0f, a * Mathf.Rad2Deg + 90f, 0f);
            }
        }

        static void Stars(Transform parent, Vector3 center)
        {
            var go = new GameObject("Stars");
            go.transform.SetParent(parent);
            go.transform.position = center;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.playOnAwake = true; main.duration = 1f;
            main.startLifetime = 100000f;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.85f, 0.9f, 1f), new Color(1f, 0.95f, 0.8f));
            main.maxParticles = 400;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)400) });
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Hemisphere; sh.radius = 40f; sh.radiusThickness = 0f;
            sh.rotation = new Vector3(-90f, 0f, 0f);
            SetGlowRenderer(ps, GlowMat("StarGlow", new Color(0.85f, 0.9f, 1f) * 1.2f, false, 2.5f));
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.8f);
        }

        // ================================================================ 粒子

        static ParticleSystem Fireflies(Transform parent, Vector3 center, Vector3 area)
        {
            var go = new GameObject("Fireflies");
            go.transform.SetParent(parent);
            go.transform.position = center + Vector3.up * 1.2f;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true; main.playOnAwake = true; main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(6f, 10f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.045f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.95f, 0.55f), new Color(0.85f, 1f, 0.6f));
            main.maxParticles = 140;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 15f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(Mathf.Max(9f, area.x), 1.8f, Mathf.Max(9f, area.z));
            float flyScale = Mathf.Clamp(area.x * area.z / 520f, 1f, 2.5f);
            em.rateOverTime = 15f * flyScale; main.maxParticles = Mathf.RoundToInt(140f * flyScale);
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.25f; noise.frequency = 0.35f; noise.scrollSpeed = 0.2f;
            var col = ps.colorOverLifetime; col.enabled = true;
            col.color = FadeInOut(Color.white);
            SetGlowRenderer(ps, GlowMat("FireflyGlow", new Color(1f, 0.92f, 0.5f) * 1.6f, false, 1.6f));
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.14f);
            return ps;
        }

        static ParticleSystem Petals(Transform parent, Vector3 center, Vector3 area)
        {
            var go = new GameObject("SakuraPetals");
            go.transform.SetParent(parent);
            go.transform.position = center + Vector3.up * 5.5f;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true; main.playOnAwake = true; main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(10f, 14f);
            main.startSpeed = 0f;
            main.gravityModifier = 0.015f;
            main.startSize3D = true;
            main.startSizeX = new ParticleSystem.MinMaxCurve(0.03f, 0.05f);
            main.startSizeY = new ParticleSystem.MinMaxCurve(0.025f, 0.04f);
            main.startSizeZ = 1f;
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.82f, 0.88f), new Color(1f, 0.92f, 0.95f));
            main.maxParticles = 160;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 12f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(Mathf.Max(10f, area.x), 1f, Mathf.Max(10f, area.z));
            float petalScale = Mathf.Clamp(area.x * area.z / 400f, 1f, 3f);
            em.rateOverTime = 12f * petalScale; main.maxParticles = Mathf.RoundToInt(160f * petalScale);
            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.separateAxes = true;
            rot.x = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f); rot.y = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f); rot.z = new ParticleSystem.MinMaxCurve(-1f, 1f);
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.15f; noise.frequency = 0.25f;
            var col = ps.colorOverLifetime; col.enabled = true; col.color = FadeInOut(Color.white);
            var petal = Unlit("Petal", new Color(1f, 0.85f, 0.9f));
            petal.SetFloat("_Cull", 0f);   // 雙面
            SetMeshRenderer(ps, quad, petal);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.alignment = ParticleSystemRenderSpace.Local;
            return ps;
        }

        static ParticleSystem Smoke(Transform parent)
        {
            var go = new GameObject("Smoke");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false; main.playOnAwake = false; main.duration = 1.2f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.12f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.025f);
            main.startColor = new Color(0.85f, 0.85f, 0.88f);
            main.gravityModifier = -0.02f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 14f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 8f; sh.radius = 0.004f;
            sh.rotation = new Vector3(-90f, 0f, 0f);
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 2.2f));
            var col = ps.colorOverLifetime; col.enabled = true; col.color = FadeInOut(Color.white);
            SetMeshRenderer(ps, blob, Unlit("Smoke", new Color(0.86f, 0.86f, 0.9f)));
            return ps;
        }

        static ParticleSystem Sparkles(string name, Transform parent, Vector3 localPos, int burst, float radius)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false; main.playOnAwake = false; main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.3f * radius);
            main.startSize = new ParticleSystem.MinMaxCurve(0.012f * Mathf.Max(1f, radius * 2f), 0.025f * Mathf.Max(1f, radius * 2f));
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.9f, 0.6f), new Color(1f, 0.75f, 0.85f));
            main.gravityModifier = -0.03f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 0f;
            if (burst > 0) em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)burst) });
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = radius * 0.4f;
            var col = ps.colorOverLifetime; col.enabled = true; col.color = FadeInOut(Color.white);
            SetGlowRenderer(ps, GlowMat("SparkleGlow", new Color(1f, 0.88f, 0.65f) * 1.5f, false, 1.8f));
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f * Mathf.Max(1f, radius * 2f), 0.08f * Mathf.Max(1f, radius * 2f));
            return ps;
        }

        static void SetGlowRenderer(ParticleSystem ps, Material m)
        {
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        static void SetMeshRenderer(ParticleSystem ps, Mesh mesh, Material m)
        {
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = mesh;
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        /// <summary>粒子的漸入漸出（用縮放感覺，因為不透明材質看不到 alpha，只會變暗）。</summary>
        static ParticleSystem.MinMaxGradient FadeInOut(Color c)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(c * 0.2f, 0f), new GradientColorKey(c, 0.2f), new GradientColorKey(c, 0.75f), new GradientColorKey(c * 0.2f, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
            return new ParticleSystem.MinMaxGradient(g);
        }

        // ================================================================ 工具

        static T Pick<T>(System.Random rng, params T[] items) => items[rng.Next(items.Length)];

        static Mesh Primitive(PrimitiveType t)
        {
            var go = GameObject.CreatePrimitive(t);
            var m = go.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(go);
            return m;
        }

        static GameObject Shape(Transform parent, string name, Mesh mesh, Material m, Vector3 localPos, Vector3 localScale, bool collider = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (collider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            return go;
        }

        static GameObject Box(string name, Transform parent, Vector3 localPos, Vector3 size, Material m, bool collider = false)
        {
            var go = Shape(parent, name, cube, m, localPos, size);
            if (collider) go.AddComponent<BoxCollider>();
            return go;
        }

        static GameObject Part(string name, Transform parent, PrimitiveType t, Vector3 pos, Vector3 scale, Material m, bool keepCollider)
        {
            var go = GameObject.CreatePrimitive(t);
            go.name = name;
            if (!keepCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }

        static void Blocker(string name, Transform parent, Vector3 pos, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.AddComponent<BoxCollider>().size = size;
        }

        /// <summary>不會動的場景物件設成 static，讓 Unity 合批（Quest 上 draw call 少很多）。</summary>
        static void MarkStatic(Transform env)
        {
            var flags = StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic;
            foreach (var r in env.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.GetComponentInParent<Bobbing>(true) != null || r.GetComponentInParent<GoalShrine>(true) != null) continue;
                if (r.GetComponent<TMP_Text>() != null) continue;   // 文字會變，不能合批
                if (r.GetComponentInParent<Beckon>(true) != null) continue;   // 招財貓的手會動
                if (r.transform.name == "GoalGlow" || IsUnder(r.transform, "Statues") || r.name == "DishFlame" || r.name.Contains("Halo") || IsUnder(r.transform, "TutorialBoard")) continue;
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags);
            }
        }

        /// <summary>夜色調色：柔和泛光（燈籠和精靈會暈開）、偏藍紫的色調、淡淡暗角。</summary>
        static void BuildPostFx(Transform cam)
        {
            const string path = Root + "/Generated/NightVolume.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile != null) AssetDatabase.DeleteAsset(path);
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);

            var bloom = profile.Add<UnityEngine.Rendering.Universal.Bloom>(true);
            bloom.threshold.Override(0.75f);
            bloom.intensity.Override(1.1f);
            bloom.scatter.Override(0.72f);
            bloom.tint.Override(new Color(1f, 0.85f, 0.7f));
            var tone = profile.Add<UnityEngine.Rendering.Universal.Tonemapping>(true);
            tone.mode.Override(UnityEngine.Rendering.Universal.TonemappingMode.Neutral);
            var ca = profile.Add<UnityEngine.Rendering.Universal.ColorAdjustments>(true);
            ca.saturation.Override(12f);
            ca.contrast.Override(8f);
            ca.colorFilter.Override(new Color(0.96f, 0.95f, 1f));
            var wb = profile.Add<UnityEngine.Rendering.Universal.WhiteBalance>(true);
            wb.temperature.Override(-6f);
            wb.tint.Override(6f);
            var vig = profile.Add<UnityEngine.Rendering.Universal.Vignette>(true);
            vig.intensity.Override(0.28f);
            vig.smoothness.Override(0.5f);
            vig.color.Override(new Color(0.05f, 0.04f, 0.15f));
            foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            var vol = new GameObject("NightPostFX").AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = profile;

            var data = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (data != null) data.renderPostProcessing = true;
            cam.gameObject.AddComponent<PostFxSwitch>();
        }

        static bool IsUnder(Transform t, string name)
        {
            for (; t != null; t = t.parent) if (t.name == name) return true;
            return false;
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        static void AddToBuildSettings(string path, int index)
        {
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            list.RemoveAll(s => s.path == path);
            list.Insert(Mathf.Clamp(index, 0, list.Count), new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        // ================================================================ 材質

        /// <summary>卡通著色材質（色階光影＋描邊＋邊緣光）。整個場景統一用它，風格才一致。</summary>
        static Material Lit(string name, Color c, float metallic = 0f, float smoothness = 0.15f) => Toon(name, c);

        static Material Toon(string name, Color c, float outline = 2.2f, Color? emission = null, float rim = 0.35f)
        {
            var m = GetMat(name, "ForestLantern/Toon", "Universal Render Pipeline/Lit");
            Set(m, "_BaseColor", c);
            // 陰影偏紫藍，夜裡比較夢幻（不是死黑）
            Set(m, "_ShadeColor", new Color(0.5f, 0.48f, 0.72f));
            Set(m, "_OutlineColor", new Color(c.r * 0.22f + 0.04f, c.g * 0.18f + 0.03f, c.b * 0.25f + 0.07f));
            if (m.HasProperty("_OutlineWidth")) m.SetFloat("_OutlineWidth", outline);
            if (m.HasProperty("_RimStrength")) m.SetFloat("_RimStrength", rim);
            Set(m, "_EmissionColor", emission ?? Color.black);
            m.enableInstancing = true;
            return Done(m);
        }

        /// <summary>同色、沒有描邊的版本（貼在身上的花紋用，才不會看起來凸起來）。</summary>
        static Material Flat(Material m)
        {
            if (m == null) return null;
            Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
            Color e = m.HasProperty("_EmissionColor") ? m.GetColor("_EmissionColor") : Color.black;
            return Toon(m.name + "_Flat", c, 0f, e, 0.15f);
        }

        static Material Emissive(string name, Color c, float intensity) => Toon(name, c, 1.6f, c * intensity * 0.7f, 0.2f);

        /// <summary>加法光暈材質。billboard = 一般 Quad 自動面向玩家；粒子用 false。</summary>
        static Material GlowMat(string name, Color c, bool billboard, float softness = 2.2f)
        {
            var m = GetMat(name, "ForestLantern/Glow", null);
            if (m == null) return null;
            Set(m, "_Color", c);
            m.SetFloat("_Softness", softness);
            m.SetFloat("_Billboard", billboard ? 1f : 0f);
            m.enableInstancing = !billboard;
            return Done(m);
        }

        /// <summary>召喚時的靈魂分身：半透明、邊緣發亮的金黃色。</summary>
        static Material GhostMat()
        {
            var m = GetMat("SpiritGhost", "ForestLantern/Ghost", null);
            if (m == null) return null;
            Set(m, "_Color", new Color(1f, 0.76f, 0.28f) * 1.4f);   // 金黃色
            m.SetFloat("_Alpha", 1f);
            m.SetFloat("_Rim", 2.2f);
            return Done(m);
        }

        /// <summary>柔光光暈（面向玩家的發光圓）。</summary>
        static GameObject Halo(Transform parent, string name, Vector3 localPos, float size, Color c)
        {
            var go = Shape(parent, name, quad, GlowMat("Halo_" + ColorUtility.ToHtmlStringRGB(c), c, true), localPos, Vector3.one * size);
            return go;
        }

        static Material Unlit(string name, Color c)
        {
            var m = GetMat(name, "Universal Render Pipeline/Unlit", "Unlit/Color");
            Set(m, "_BaseColor", c); Set(m, "_Color", c);
            m.enableInstancing = true;
            return Done(m);
        }

        static Material Transparent(string name, Color c)
        {
            var m = Unlit(name, c);
            if (m.HasProperty("_Surface"))
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                m.renderQueue = (int)RenderQueue.Transparent;
            }
            return Done(m);
        }

        static Material SkyMaterial()
        {
            var m = GetMat("NightSky", "Skybox/Procedural", null);
            if (m == null) return null;
            // 太陽圓盤當月亮用；曝光壓低就是深藍的夜空
            if (m.HasProperty("_SunDisk")) m.SetFloat("_SunDisk", 1f);
            Set(m, "_SkyTint", new Color(0.25f, 0.3f, 0.6f));
            Set(m, "_GroundColor", new Color(0.05f, 0.06f, 0.1f));
            if (m.HasProperty("_AtmosphereThickness")) m.SetFloat("_AtmosphereThickness", 0.55f);
            if (m.HasProperty("_Exposure")) m.SetFloat("_Exposure", 0.32f);
            if (m.HasProperty("_SunSize")) m.SetFloat("_SunSize", 0.05f);
            return Done(m);
        }

        static Material GetMat(string name, string shaderName, string fallback)
        {
            if (mats.TryGetValue(name, out var cached)) return cached;
            var shader = Shader.Find(shaderName);
            if (shader == null && fallback != null) shader = Shader.Find(fallback);
            if (shader == null) { Debug.LogWarning("[點燈人] 找不到 shader：" + shaderName); return null; }
            string path = MatDir + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
            else m.shader = shader;
            mats[name] = m;
            return m;
        }

        static void Set(Material m, string prop, Color c) { if (m != null && m.HasProperty(prop)) m.SetColor(prop, c); }

        static Material Done(Material m) { if (m != null) EditorUtility.SetDirty(m); return m; }
    }
}
