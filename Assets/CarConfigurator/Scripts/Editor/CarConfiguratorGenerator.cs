using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace CarConfig.EditorTools
{
    /// <summary>
    /// Generates every asset of the car configurator: rim meshes and prefabs, rim preview icons, paint / rim /
    /// caliper / interior materials, option + catalog + preset data, UI panel settings and the showroom scene.
    /// The car itself is the HMI template's UnityCar prefab. Re-running updates assets in place (GUIDs are kept).
    /// </summary>
    public static class CarConfiguratorGenerator
    {
        const string Root = "Assets/CarConfigurator";
        const string MeshDir = Root + "/Meshes";
        const string MatDir = Root + "/Materials";
        const string PaintDir = MatDir + "/Paint";
        const string RimMatDir = MatDir + "/Rims";
        const string InteriorDir = MatDir + "/Interior";
        const string PrefabDir = Root + "/Prefabs/Rims";
        const string IconDir = Root + "/Textures/Icons";
        const string DataDir = Root + "/Data";
        const string OptDir = DataDir + "/Options";
        const string PresetDir = DataDir + "/Presets";
        const string UIDir = Root + "/UI";
        const string SettingsDir = Root + "/Settings";
        const string SceneDir = Root + "/Scenes";
        public const string ScenePath = SceneDir + "/CarConfigurator.unity";

        const string CarPrefabPath = "Assets/Modules/Shared/Prefabs/UnityCar.prefab";
        const string SourceScenePath = "Assets/Scenes/BodyControl.unity";
        const string BodyMatDir = "Assets/Materials/BodyControl";
        const int IconLayer = 30;

        [MenuItem("Tools/Car Configurator/Generate All")]
        public static void GenerateAllMenu() => Debug.Log(GenerateAll());

        public static string GenerateAll()
        {
            foreach (var d in new[] { MeshDir, PaintDir, RimMatDir, InteriorDir, PrefabDir, IconDir, OptDir, PresetDir, UIDir, SettingsDir, SceneDir })
                Directory.CreateDirectory(d);
            AssetDatabase.Refresh();

            // NewScene(Single) unloads unused assets, so open it before creating anything we keep references to.
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var mats = CreateMaterials();
            var rims = CreateRimPrefabs(mats);
            var data = CreateData(mats, rims);
            var ui = CreateUIAssets();
            AssetDatabase.SaveAssets();

            var report = CreateScene(scene, data, ui, mats, rims);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return report;
        }

        // ================================================================== helpers

        static T SaveAsset<T>(T obj, string path) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing && existing != obj)
            {
                EditorUtility.CopySerialized(obj, existing);
                Object.DestroyImmediate(obj);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }

        static T CreateSO<T>(string path) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing) return existing;
            var so = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(so, path);
            return so;
        }

        static Material Load(string path)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) throw new Exception("Missing material " + path);
            return m;
        }

        /// <summary>Creates (or refreshes in place) a material copied from a template, then customises it.</summary>
        static Material DeriveMaterial(string path, Material template, Action<Material> setup = null)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            Material m;
            if (existing)
            {
                m = existing;
                m.shader = template.shader;
                m.CopyPropertiesFromMaterial(template);
                m.shaderKeywords = template.shaderKeywords;
            }
            else
            {
                m = new Material(template);
                AssetDatabase.CreateAsset(m, path);
            }
            m.name = Path.GetFileNameWithoutExtension(path);
            setup?.Invoke(m);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Color Scale(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

        static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.magenta;

        // ================================================================== materials

        public class Mats
        {
            public readonly List<(string name, Material mat, Color swatch, int price)> paints = new();
            public readonly List<(string name, Material mat, Color swatch, int price)> rimFinishes = new();
            public readonly List<(string name, Material mat, Color swatch, int price)> calipers = new();
            public readonly List<(string name, Material mat, Color swatch, Color accent, int price)> upholstery = new();
            public readonly List<(string name, Material mat, Color swatch, int price)> inserts = new();
            public readonly List<(string name, Material mat, Color swatch, int price)> trims = new();
            public Material barrel, lugs, accent, disc;
        }

        /// <summary>
        /// Sets the CarPaint_VertexAO_Simple shader from one base colour.
        /// The shader computes BaseColor = lerp(_color01, _color02, fresnel) * lerp((0.1,0,0), (0.6,1,1), lerp(_color03, _color04, fresnel)).
        /// The second factor's red channel only spans 0.1..0.6, so any grey in _color03/04 shifts the hue toward
        /// cyan. (1, 0.28, 0.28) was measured (rendered rim, studio lighting) to give a neutral result;
        /// _color01/02 are pre-scaled to compensate for the factor's darkening.
        /// </summary>
        static void CarPaint(Material m, Color baseColor, float metallic, float smoothness, float coatMask,
            float coatSmooth = 0.98f)
        {
            var neutral = new Color(1f, 0.28f, 0.28f, 1f);
            var face = Scale(baseColor, 1.6f);
            face.a = 1f;
            m.SetColor("_color01", face);
            m.SetColor("_color02", Scale(face, 0.62f));
            m.SetColor("_color03", neutral);
            m.SetColor("_color04", neutral);
            m.SetFloat("_saturate", 1f);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Coat_Mask", coatMask);
            m.SetFloat("_Coat_Smoothness", coatSmooth);
            m.SetFloat("_AO", 1f);
        }

        /// <summary>Tints a Fabric-shader material (leather / microfiber). Base colour = texture x lerp(c1, c2, mask).</summary>
        static void Fabric(Material m, Color c1, Color c2, float saturate = 1f)
        {
            c1.a = 0f; c2.a = 0f;
            m.SetColor("_baseColor01", c1);
            m.SetColor("_baseColor02", c2);
            m.SetFloat("_saturate", saturate);
        }

        /// <summary>
        /// Leather on the neutral grain texture. The template's leather is a near-black texture lit mostly by a strong
        /// grey specular, which hides any tint; here the albedo carries the colour and the specular is realistic.
        /// </summary>
        static void Leather(Material m, Texture2D neutral, Color c)
        {
            m.SetTexture("_baseMap", neutral);
            Fabric(m, c, Scale(c, 1.1f));
            m.SetColor("_SpecColor01", new Color(0.09f, 0.09f, 0.09f, 0f));
            m.SetColor("_SpecColor02", new Color(0.16f, 0.16f, 0.16f, 0f));
            m.SetFloat("_smoothness", 0.34f);
        }

        /// <summary>
        /// Builds a light, neutral copy of a dark texture that keeps its grain: out = mean' + (v - mean) * gain.
        /// </summary>
        static Texture2D NeutralizeTexture(string srcPath, string dstPath, float targetMean, float targetStd)
        {
            var src = AssetDatabase.LoadAssetAtPath<Texture2D>(srcPath);
            int w = src.width, h = src.height;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(src, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);

            var px = tex.GetPixels();
            double sum = 0, sq = 0;
            var lum = new float[px.Length];
            for (int i = 0; i < px.Length; i++)
            {
                lum[i] = px[i].r * 0.299f + px[i].g * 0.587f + px[i].b * 0.114f;
                sum += lum[i];
            }
            float mean = (float)(sum / px.Length);
            for (int i = 0; i < px.Length; i++) sq += (lum[i] - mean) * (lum[i] - mean);
            float std = Mathf.Max(1e-4f, Mathf.Sqrt((float)(sq / px.Length)));
            float gain = targetStd / std;
            for (int i = 0; i < px.Length; i++)
            {
                float v = Mathf.Clamp01(targetMean + (lum[i] - mean) * gain);
                px[i] = new Color(v, v, v, 1f);
            }
            tex.SetPixels(px);
            tex.Apply();
            File.WriteAllBytes(dstPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceSynchronousImport);
            var srcImp = (TextureImporter)AssetImporter.GetAtPath(srcPath);
            var imp = (TextureImporter)AssetImporter.GetAtPath(dstPath);
            imp.sRGBTexture = true;
            imp.wrapMode = srcImp.wrapMode;
            imp.mipmapEnabled = true;
            imp.maxTextureSize = srcImp.maxTextureSize;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(dstPath);
        }

        static Mats CreateMaterials()
        {
            var mt = new Mats();

            // ---- paints: the template's own car paints, copied so the configurator can tweak them freely
            // Swatches are picked to match how each paint renders, not its raw shader colour.
            (string file, string name, string swatch, int price)[] paints =
            {
                ("CarPaint_gray_00", "Studio Gray", "#8B8E93", 0),
                ("CarPaint_PearlWhite", "Pearl White", "#E9E6DF", 1500),
                ("CarPaint_Black", "Obsidian Black", "#121316", 900),
                ("CarPaint_CandyRed", "Candy Red", "#B5121B", 1500),
                ("CarPaint_BurntOrange", "Burnt Orange", "#D0561C", 900),
                ("CarPaint_green_metallic_00", "Racing Green", "#1F5534", 900),
                ("CarPaint_AquaTeal", "Aqua Teal", "#1E8C95", 900),
                ("CarPaint_GulfBlue", "Gulf Blue", "#5E9CC9", 900),
                ("CarPaint_LongBeachBlue", "Long Beach Blue", "#1F5FA8", 900),
                ("CarPaint_MidnightBlue", "Midnight Blue", "#1A2D6B", 900),
                ("CarPaint_Purple", "Royal Purple", "#4B2A7A", 900),
            };
            foreach (var (file, name, swatch, price) in paints)
            {
                var src = Load($"{BodyMatDir}/{file}.mat");
                var m = DeriveMaterial($"{PaintDir}/Paint_{name.Replace(" ", "")}.mat", src);
                if (name == "Racing Green") // the template's green is lime; make it a deep metallic green
                    CarPaint(m, Hex("#1C4A2E"), 0.5f, 0.9f, 0.85f, 0.96f);
                mt.paints.Add((name, m, Hex(swatch), price));
            }

            // ---- rim finishes (CarPaint shader, so they share the car's clear-coat look)
            var rimTemplate = Load($"{BodyMatDir}/Metal_rim_outter_02.mat");
            (string name, string hex, float met, float smooth, float coat, int price)[] finishes =
            {
                ("Brilliant Silver", "#B8BABD", 0.85f, 0.80f, 0.70f, 0),
                ("Gunmetal", "#3C3E42", 0.85f, 0.78f, 0.75f, 600),
                ("Gloss Black", "#0B0B0C", 0.35f, 0.92f, 1.00f, 600),
                ("Satin Black", "#151515", 0.25f, 0.42f, 0.10f, 600),
                ("Bronze", "#8A6437", 0.90f, 0.80f, 0.70f, 900),
                ("Polished", "#E8E8E8", 1.00f, 0.96f, 0.90f, 1200),
            };
            foreach (var f in finishes)
            {
                var c = Hex(f.hex);
                var m = DeriveMaterial($"{RimMatDir}/Rim_{f.name.Replace(" ", "")}.mat", rimTemplate,
                    x => CarPaint(x, c, f.met, f.smooth, f.coat));
                mt.rimFinishes.Add((f.name, m, c, f.price));
            }

            // ---- calipers
            (string name, string hex, int price)[] calipers =
            {
                ("Black", "#101010", 0), ("Racing Red", "#B3121A", 500), ("Signal Yellow", "#E7B416", 500),
                ("Electric Blue", "#1C6FD1", 500), ("Silver", "#AAAAAA", 300),
            };
            foreach (var c in calipers)
            {
                var col = Hex(c.hex);
                var m = DeriveMaterial($"{RimMatDir}/Caliper_{c.name.Replace(" ", "")}.mat", rimTemplate,
                    x => CarPaint(x, col, 0.3f, 0.85f, 0.9f));
                mt.calipers.Add((c.name, m, col, c.price));
            }

            // ---- fixed rim parts
            mt.barrel = DeriveMaterial($"{RimMatDir}/Rim_Barrel.mat", rimTemplate, x => CarPaint(x, Hex("#2A2A2B"), 0.6f, 0.5f, 0.1f));
            mt.accent = DeriveMaterial($"{RimMatDir}/Rim_CenterCap.mat", rimTemplate, x => CarPaint(x, Hex("#0E0E0F"), 0.3f, 0.93f, 1f));
            mt.lugs = DeriveMaterial($"{RimMatDir}/Rim_LugNuts.mat", rimTemplate, x => CarPaint(x, Hex("#D9D9D9"), 1f, 0.95f, 0.9f));
            mt.disc = DeriveMaterial($"{RimMatDir}/Rim_BrakeDisc.mat", rimTemplate, x => CarPaint(x, Hex("#6E6E6E"), 0.95f, 0.55f, 0f));

            // ---- upholstery (leather, Fabric shader on a neutral copy of the template's leather grain)
            var neutralLeather = NeutralizeTexture("Assets/Materials/Textures/Black_leather_fine_base.png",
                $"{Root}/Textures/T_Leather_Neutral.png", 0.80f, 0.008f);
            var leather = Load($"{BodyMatDir}/Interior_leather_fine_seat_gray.mat");
            (string name, string hex, int price)[] leathers =
            {
                ("Slate Gray", "#6F7276", 0),
                ("Onyx Black", "#262729", 0),
                ("Ivory", "#E8DECB", 1200),
                ("Cognac", "#9C5530", 1200),
                ("Oxblood", "#6E1A20", 1500),
                ("Midnight Navy", "#26314A", 1200),
            };
            foreach (var l in leathers)
            {
                var c = Hex(l.hex);
                var m = DeriveMaterial($"{InteriorDir}/Leather_{l.name.Replace(" ", "")}.mat", leather, x => Leather(x, neutralLeather, c));
                mt.upholstery.Add((l.name, m, c, Color.clear, l.price));
            }

            // ---- seat inserts (microfiber, Fabric shader)
            var micro = Load($"{BodyMatDir}/Interior_microfiber_mat.mat");
            (string name, string c1, string c2, int price)[] micros =
            {
                ("Charcoal", "#4A4B4F", "#3A3B3E", 0),
                ("Ash Gray", null, null, 0),
                ("Ivory", "#EFE6D6", "#D8CFBF", 400),
                ("Cognac", "#A86038", "#8A4C2B", 400),
                ("Racing Red", "#A3161D", "#7E1016", 400),
                ("Glacier Blue", "#2E86B8", "#22678F", 400),
            };
            foreach (var mi in micros)
            {
                var m = DeriveMaterial($"{InteriorDir}/Insert_{mi.name.Replace(" ", "")}.mat", micro, x =>
                {
                    if (mi.c1 != null) Fabric(x, Hex(mi.c1), Hex(mi.c2));
                });
                var sw = mi.c1 != null ? Hex(mi.c1) : Hex("#9B9C9F");
                mt.inserts.Add((mi.name, m, sw, mi.price));
            }

            // ---- dashboard & door trim (leather, Fabric shader)
            var dash = Load($"{BodyMatDir}/Interior_leather_fine_dash_gray.mat");
            (string name, string hex, int price)[] trims =
            {
                ("Graphite", "#4A4C50", 0),
                ("Black", "#1E1F21", 0),
                ("Sand", "#BFA987", 600),
                ("Cognac", "#8E4D2B", 600),
                ("Navy", "#232C42", 600),
            };
            foreach (var t in trims)
            {
                var c = Hex(t.hex);
                var m = DeriveMaterial($"{InteriorDir}/Trim_{t.name.Replace(" ", "")}.mat", dash, x => Leather(x, neutralLeather, c));
                mt.trims.Add((t.name, m, c, t.price));
            }

            return mt;
        }

        // ================================================================== rims

        public class Rim
        {
            public RimGeometry.Design design;
            public string name;
            public GameObject prefab;
            public Texture2D icon;
            public int price;
        }

        static List<Rim> CreateRimPrefabs(Mats mt)
        {
            (RimGeometry.Design d, string name, int price)[] designs =
            {
                (RimGeometry.Design.Aero, "Aero", 0),
                (RimGeometry.Design.FiveSpoke, "Five Spoke", 0),
                (RimGeometry.Design.TwinSpoke, "Twin Spoke", 1100),
                (RimGeometry.Design.YSpoke, "Y-Spoke", 1400),
                (RimGeometry.Design.Turbine, "Turbine", 1900),
            };

            var list = new List<Rim>();
            foreach (var (d, name, price) in designs)
            {
                string id = name.Replace(" ", "").Replace("-", "");
                var mesh = SaveAsset(RimGeometry.Build(d, $"Rim_{id}"), $"{MeshDir}/Rim_{id}.asset");

                var go = new GameObject($"Rim_{id}");
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { mt.rimFinishes[0].mat, mt.barrel, mt.lugs, mt.accent, mt.disc, mt.calipers[0].mat };
                var part = go.AddComponent<CarPartRenderer>();
                part.roles = new[]
                {
                    MaterialRole.RimFinish, MaterialRole.Fixed, MaterialRole.Fixed, MaterialRole.Fixed, MaterialRole.Fixed, MaterialRole.Caliper
                };
                var prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabDir}/Rim_{id}.prefab");
                Object.DestroyImmediate(go);
                list.Add(new Rim { design = d, name = name, prefab = prefab, price = price });
            }
            return list;
        }

        // ================================================================== data

        public class Data
        {
            public CarCatalog catalog;
            public CarPreset defaultPreset;
            public readonly Dictionary<string, PartOption> rimOptions = new();
        }

        static Data CreateData(Mats mt, List<Rim> rims)
        {
            var data = new Data();
            var catalog = CreateSO<CarCatalog>($"{DataDir}/CarCatalog.asset");
            catalog.modelName = "Unity EV";
            catalog.basePrice = 54900;
            catalog.currencySymbol = "$";

            MaterialOption MatOpt(string prefix, string name, Material m, Color swatch, int price, Color accent = default)
            {
                var o = CreateSO<MaterialOption>($"{OptDir}/{prefix}_{name.Replace(" ", "").Replace("-", "")}.asset");
                o.displayName = name;
                o.material = m;
                o.swatch = swatch;
                o.swatchAccent = accent;
                o.price = price;
                EditorUtility.SetDirty(o);
                return o;
            }

            catalog.paints = mt.paints.Select(p => MatOpt("Paint", p.name, p.mat, p.swatch, p.price)).ToList();
            catalog.rimFinishes = mt.rimFinishes.Select(p => MatOpt("RimFinish", p.name, p.mat, p.swatch, p.price)).ToList();
            catalog.calipers = mt.calipers.Select(p => MatOpt("Caliper", p.name, p.mat, p.swatch, p.price)).ToList();
            catalog.upholstery = mt.upholstery.Select(p => MatOpt("Upholstery", p.name, p.mat, p.swatch, p.price, p.accent)).ToList();
            catalog.seatInserts = mt.inserts.Select(p => MatOpt("Insert", p.name, p.mat, p.swatch, p.price)).ToList();
            catalog.interiorTrims = mt.trims.Select(p => MatOpt("Trim", p.name, p.mat, p.swatch, p.price)).ToList();

            catalog.rimStyles = new List<PartOption>();
            foreach (var r in rims)
            {
                var o = CreateSO<PartOption>($"{OptDir}/Rim_{r.name.Replace(" ", "").Replace("-", "")}.asset");
                o.displayName = r.name;
                o.prefab = r.prefab;
                o.price = r.price;
                o.swatch = Color.gray;
                EditorUtility.SetDirty(o);
                catalog.rimStyles.Add(o);
                data.rimOptions[r.name] = o;
            }

            T Find<T>(List<T> list, string name) where T : CarOption
            {
                var o = list.FirstOrDefault(x => x.displayName == name);
                if (!o) throw new Exception($"Option '{name}' not found");
                return o;
            }

            CarPreset Preset(string file, string name, string desc, string paint, string rim, string finish, string caliper,
                string uph, string insert, string trim)
            {
                var p = CreateSO<CarPreset>($"{PresetDir}/{file}.asset");
                p.displayName = name;
                p.description = desc;
                p.configuration = new CarConfiguration
                {
                    paint = Find(catalog.paints, paint),
                    rimStyle = Find(catalog.rimStyles, rim),
                    rimFinish = Find(catalog.rimFinishes, finish),
                    calipers = Find(catalog.calipers, caliper),
                    upholstery = Find(catalog.upholstery, uph),
                    seatInserts = Find(catalog.seatInserts, insert),
                    interiorTrim = Find(catalog.interiorTrims, trim),
                };
                EditorUtility.SetDirty(p);
                return p;
            }

            catalog.presets = new List<CarPreset>
            {
                Preset("Preset_Signature", "Signature", "The standard specification.",
                    "Studio Gray", "Five Spoke", "Brilliant Silver", "Black", "Slate Gray", "Ash Gray", "Graphite"),
                Preset("Preset_Eco", "Eco", "Low-drag aero wheels and a light, airy cabin.",
                    "Pearl White", "Aero", "Gloss Black", "Electric Blue", "Ivory", "Ivory", "Sand"),
                Preset("Preset_Sport", "Sport", "Dark, aggressive and red-accented.",
                    "Obsidian Black", "Y-Spoke", "Gloss Black", "Racing Red", "Onyx Black", "Racing Red", "Black"),
                Preset("Preset_Grand", "Grand Touring", "Deep blue paint, polished turbine wheels, warm cognac leather.",
                    "Midnight Blue", "Turbine", "Polished", "Silver", "Cognac", "Charcoal", "Black"),
                Preset("Preset_Heritage", "Heritage", "Racing green with bronze wheels.",
                    "Racing Green", "Twin Spoke", "Bronze", "Black", "Cognac", "Cognac", "Cognac"),
            };
            data.defaultPreset = catalog.presets[0];
            EditorUtility.SetDirty(catalog);
            data.catalog = catalog;
            return data;
        }

        // ================================================================== UI

        public class UIAssets
        {
            public PanelSettings panel;
            public VisualTreeAsset tree;
        }

        static UIAssets CreateUIAssets()
        {
            AssetDatabase.ImportAsset($"{UIDir}/CarConfiguratorTheme.tss", ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.ImportAsset($"{UIDir}/CarConfigurator.uss", ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.ImportAsset($"{UIDir}/CarConfigurator.uxml", ImportAssetOptions.ForceSynchronousImport);
            var ps = CreateSO<PanelSettings>($"{UIDir}/CarConfiguratorPanel.asset");
            ps.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>($"{UIDir}/CarConfiguratorTheme.tss");
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1920, 1080);
            ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            ps.match = 0.5f;
            EditorUtility.SetDirty(ps);
            return new UIAssets
            {
                panel = ps,
                tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>($"{UIDir}/CarConfigurator.uxml")
            };
        }

        // ================================================================== scene

        static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root)
            {
                var r = FindDeep(c, name);
                if (r) return r;
            }
            return null;
        }

        static MaterialRole RoleFor(Renderer r, Material m)
        {
            if (!m) return MaterialRole.Fixed;
            string n = r.name;
            switch (m.name)
            {
                case "CarPaint_gray_00":
                    return MaterialRole.Paint;
                case "Interior_leather_fine_seat_gray":
                    if (n.Contains("seat_leather_panels") || n.Contains("rear_seatback") || n.Contains("inner_panel"))
                        return MaterialRole.Upholstery;
                    return MaterialRole.Fixed; // headliner
                case "Interior_microfiber_mat":
                    return n.Contains("seat_fabric_inserts") ? MaterialRole.SeatInsert : MaterialRole.Fixed;
                case "Interior_leather_fine_dash_gray":
                case "Interior_leather_fine_center_console_gray":
                case "Interior_leather_fine_inner_door_gray":
                    return MaterialRole.InteriorTrim;
            }
            return MaterialRole.Fixed;
        }

        static string CreateScene(Scene scene, Data data, UIAssets ui, Mats mt, List<Rim> rims)
        {
            var log = new List<string>();
            SceneManager.SetActiveScene(scene);

            // ---- studio environment, lighting and post-processing borrowed from the BodyControl screen
            var src = EditorSceneManager.OpenScene(SourceScenePath, OpenSceneMode.Additive);
            var srcRoots = src.GetRootGameObjects();
            GameObject SrcRoot(string n) => srcRoots.FirstOrDefault(g => g.name == n);

            SceneManager.SetActiveScene(src);
            var ambientMode = RenderSettings.ambientMode;
            var ambientSky = RenderSettings.ambientSkyColor;
            var ambientEq = RenderSettings.ambientEquatorColor;
            var ambientGround = RenderSettings.ambientGroundColor;
            var ambientIntensity = RenderSettings.ambientIntensity;
            var srcCam = SrcRoot("MainCamera").GetComponent<Camera>();
            var bg = srcCam.backgroundColor;
            SceneManager.SetActiveScene(scene);

            const float carLift = 0.58f; // BodyControl places the car at y = -0.58; ours sits at y = 0
            var env = Object.Instantiate(SrcRoot("Environment"));
            env.name = "Environment";
            SceneManager.MoveGameObjectToScene(env, scene);
            env.transform.position += Vector3.up * carLift;
            var bgMesh = FindDeep(env.transform, "BackgroundMesh");
            if (bgMesh) Object.DestroyImmediate(bgMesh.gameObject);

            var srcVolume = SrcRoot("Global Volume");
            VolumeProfile profile = srcVolume ? srcVolume.GetComponent<Volume>().sharedProfile : null;
            EditorSceneManager.CloseScene(src, true);
            SceneManager.SetActiveScene(scene);

            if (profile)
            {
                string profPath = $"{SettingsDir}/CarConfiguratorVolume.asset";
                if (!AssetDatabase.LoadAssetAtPath<VolumeProfile>(profPath))
                    AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(profile), profPath);
                profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profPath);
            }
            var volGo = new GameObject("Global Volume");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = profile;

            RenderSettings.ambientMode = ambientMode;
            RenderSettings.ambientSkyColor = ambientSky;
            RenderSettings.ambientEquatorColor = ambientEq;
            RenderSettings.ambientGroundColor = ambientGround;
            RenderSettings.ambientIntensity = ambientIntensity;
            RenderSettings.skybox = null;
            RenderSettings.fog = false;

            // ---- lights (BodyControl relies on baked probes; this scene is lit in real time)
            var key = new GameObject("Key Light").AddComponent<Light>();
            key.type = LightType.Directional;
            key.transform.rotation = Quaternion.Euler(58f, 150f, 0f);
            key.intensity = 1.6f;
            key.color = new Color(1f, 0.97f, 0.93f);
            key.shadows = LightShadows.Soft;
            key.shadowStrength = 0.85f;
            key.GetUniversalAdditionalLightData();

            var fill = new GameObject("Fill Light").AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.transform.rotation = Quaternion.Euler(28f, -35f, 0f);
            fill.intensity = 0.55f;
            fill.color = new Color(0.85f, 0.9f, 1f);
            fill.shadows = LightShadows.None;
            fill.GetUniversalAdditionalLightData();

            var cabin = new GameObject("Cabin Light").AddComponent<Light>();
            cabin.type = LightType.Point;
            cabin.transform.position = new Vector3(-0.1f, 1.25f, 0f);
            cabin.range = 2.6f;
            cabin.intensity = 1.6f;
            cabin.color = new Color(1f, 0.95f, 0.88f);
            cabin.shadows = LightShadows.None;
            cabin.GetUniversalAdditionalLightData();

            // ---- car (HMI template prefab instance)
            var carPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CarPrefabPath);
            var car = (GameObject)PrefabUtility.InstantiatePrefab(carPrefab, scene);
            car.name = "UnityCar";
            car.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            if (car.GetComponent("CarTheming") is Behaviour theming) theming.enabled = false; // the HMI theme would override the paint

            // Tag renderers with material roles.
            int tagged = 0;
            foreach (var r in car.GetComponentsInChildren<MeshRenderer>(true))
            {
                var roles = r.sharedMaterials.Select(m => RoleFor(r, m)).ToArray();
                if (roles.All(x => x == MaterialRole.Fixed)) continue;
                var part = r.GetComponent<CarPartRenderer>();
                if (!part) part = r.gameObject.AddComponent<CarPartRenderer>();
                part.roles = roles;
                tagged++;
            }
            log.Add($"tagged renderers: {tagged}");

            // Replace the stock rims: hide them and add a slot per wheel at the wheel centre.
            var slots = new List<Transform>();
            foreach (var wheelName in new[] { "Wheel_Front_Left", "Wheel_Front_Right", "Wheel_Rear_Left", "Wheel_Rear_Right" })
            {
                var wheel = FindDeep(car.transform, wheelName);
                if (!wheel) { log.Add("missing " + wheelName); continue; }
                Renderer tire = null;
                foreach (var r in wheel.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (r.name.Contains("tire")) tire = r;
                    else r.gameObject.SetActive(false);
                }
                var centre = tire ? tire.bounds.center : wheel.position;
                var slot = new GameObject("RimSlot").transform;
                slot.SetParent(wheel, false);
                slot.position = centre;
                slot.rotation = car.transform.rotation;
                bool right = car.transform.InverseTransformPoint(centre).z < 0f;
                slot.localScale = new Vector3(1f, 1f, right ? -1f : 1f); // mirror: +Z always points out of the car
                slot.gameObject.layer = wheel.gameObject.layer;
                slots.Add(slot);
            }

            // Doors
            var configGo = new GameObject("Car Configurator");
            var doors = configGo.AddComponent<CarDoors>();
            var doorList = new List<CarDoors.Door>();
            foreach (var (n, euler) in new[]
                     {
                         ("door_left_front_GRP_00", new Vector3(0f, 62f, 0f)), ("door_right_front_GRP_00", new Vector3(0f, -62f, 0f)),
                         ("door_left_rear_GRP_00", new Vector3(0f, 58f, 0f)), ("door_right_rear_GRP_00", new Vector3(0f, -58f, 0f)),
                         // boot lid: hinged at the top, lifts 60 degrees (same as the template's BodyControl screen)
                         ("trunk_GRP_00", new Vector3(0f, 0f, -60f)),
                     })
            {
                var t = FindDeep(car.transform, n);
                if (t) doorList.Add(new CarDoors.Door { pivot = t, openEuler = euler });
                else log.Add("missing door " + n);
            }
            doors.doors = doorList.ToArray();

            var cfg = configGo.AddComponent<CarConfigurator>();
            cfg.catalog = data.catalog;
            cfg.startPreset = data.defaultPreset;
            cfg.carRoot = car.transform;
            cfg.wheelSlots = slots.ToArray();

            // ---- camera
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = bg;
            cam.usePhysicalProperties = true;
            cam.sensorSize = new Vector2(36f, 20.25f);
            cam.gateFit = Camera.GateFitMode.Vertical;
            cam.lensShift = new Vector2(0.1f, 0f); // keep the car clear of the right-hand panel
            cam.nearClipPlane = 0.03f;
            cam.farClipPlane = 200f;
            camGo.AddComponent<AudioListener>();
            var camData = cam.GetUniversalAdditionalCameraData();
            camData.renderPostProcessing = true;
            camData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            camData.antialiasingQuality = AntialiasingQuality.High;
            var rig = camGo.AddComponent<CarCameraRig>();
            rig.car = car.transform;
            rig.exterior.target = new Vector3(0.05f, 0.6f, 0f);
            rig.exterior.yaw = 214f;
            rig.exterior.pitch = 10f;
            rig.exterior.distance = 8.4f;
            rig.exterior.fov = 30f;
            rig.interior.seats = new[]
            {
                // driver's seat (left-hand drive: +Z side), looking over the steering wheel at the dashboard
                new CarCameraRig.Seat { name = "Front", eye = new Vector3(0.18f, 1.16f, 0.42f), yaw = 90f, pitch = 9f },
                // centre of the rear bench, looking forward between the front seats
                new CarCameraRig.Seat { name = "Rear", eye = new Vector3(-0.95f, 1.17f, 0f), yaw = 90f, pitch = 14f },
            };
            rig.interior.fov = 68f;
            var blackout = FindDeep(car.transform, "blackout");
            rig.hideInInterior = blackout && blackout.GetComponent<Renderer>() ? new[] { blackout.GetComponent<Renderer>() } : Array.Empty<Renderer>();
            rig.SnapToDefaultPose();

            // ---- UI
            var uiGo = new GameObject("Configurator UI");
            var doc = uiGo.AddComponent<UIDocument>();
            doc.panelSettings = ui.panel;
            doc.visualTreeAsset = ui.tree;
            var cui = uiGo.AddComponent<CarConfiguratorUI>();
            cui.configurator = cfg;
            cui.cameraRig = rig;
            cui.doors = doors;

            // Populate rims + materials so the scene also looks right in Edit Mode.
            cfg.ApplyPreset(data.defaultPreset);
            log.Add($"rim slots: {slots.Count}, rims spawned: {slots.Sum(s => s.childCount)}");

            // Neutral studio reflections (the template's probe is warm/brown, which turns silver rims copper).
            BakeStudioReflections(car, env);

            // Rim preview icons for the UI (rendered in this scene, on an isolated layer).
            RenderRimIcons(data, rims, mt);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);

            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (scenes.All(s => s.path != ScenePath))
            {
                scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }
            log.Add("scene saved: " + ScenePath);
            return string.Join("\n", log);
        }

        // ================================================================== reflections

        /// <summary>
        /// Builds a temporary photo studio (emissive softboxes inside the showroom), bakes it into a cubemap and
        /// assigns it to the showroom's reflection probe and to the scene's default reflections.
        /// </summary>
        static void BakeStudioReflections(GameObject car, GameObject env)
        {
            var studio = new GameObject("_Studio");
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            void Softbox(string n, Vector3 pos, Vector2 size, float intensity, Color tint)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = n;
                Object.DestroyImmediate(q.GetComponent<Collider>());
                q.transform.SetParent(studio.transform, false);
                q.transform.position = pos;
                q.transform.rotation = Quaternion.LookRotation(pos - new Vector3(0f, 0.6f, 0f)); // quad faces -forward
                q.transform.localScale = new Vector3(size.x, size.y, 1f);
                var m = new Material(shader);
                m.SetColor("_BaseColor", tint * intensity);
                var r = q.GetComponent<MeshRenderer>();
                r.sharedMaterial = m;
                r.shadowCastingMode = ShadowCastingMode.Off;
                GameObjectUtility.SetStaticEditorFlags(q, StaticEditorFlags.ReflectionProbeStatic); // baked probes only see static objects
            }
            foreach (var r in env.GetComponentsInChildren<MeshRenderer>(true))
                GameObjectUtility.SetStaticEditorFlags(r.gameObject,
                    GameObjectUtility.GetStaticEditorFlags(r.gameObject) | StaticEditorFlags.ReflectionProbeStatic);
            Softbox("Overhead", new Vector3(0f, 6.5f, 0f), new Vector2(9f, 4.5f), 1.8f, Color.white);
            Softbox("Strip Left", new Vector3(0.5f, 2.6f, 6.2f), new Vector2(10f, 1.1f), 3.2f, new Color(1f, 0.98f, 0.95f));
            Softbox("Strip Right", new Vector3(-0.5f, 2.4f, -6.2f), new Vector2(10f, 1.1f), 2.8f, new Color(0.95f, 0.97f, 1f));
            Softbox("Front", new Vector3(7f, 2.2f, 1.5f), new Vector2(4f, 3f), 1.6f, Color.white);
            Softbox("Rear", new Vector3(-7f, 2.4f, -1.5f), new Vector2(4f, 2.5f), 1.2f, Color.white);
            Softbox("Low Left", new Vector3(1.5f, 0.6f, 7f), new Vector2(8f, 0.6f), 1.4f, Color.white);
            Softbox("Low Right", new Vector3(-1.5f, 0.6f, -7f), new Vector2(8f, 0.6f), 1.2f, Color.white);

            var probeGo = new GameObject("_BakeProbe");
            probeGo.transform.position = new Vector3(0f, 0.8f, 0f);
            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Baked;
            probe.size = new Vector3(40f, 40f, 40f);
            probe.resolution = 512;
            probe.hdr = true;
            probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
            probe.backgroundColor = new Color(0.06f, 0.065f, 0.075f);
            probe.nearClipPlane = 0.1f;
            probe.farClipPlane = 60f;

            bool carWasActive = car.activeSelf;
            car.SetActive(false);
            string cubePath = $"{SettingsDir}/StudioReflection.exr";
            bool ok = Lightmapping.BakeReflectionProbe(probe, cubePath);
            car.SetActive(carWasActive);
            Object.DestroyImmediate(probeGo);
            foreach (var r in studio.GetComponentsInChildren<MeshRenderer>()) Object.DestroyImmediate(r.sharedMaterial);
            Object.DestroyImmediate(studio);
            if (!ok) { Debug.LogWarning("[CarConfigurator] Reflection bake failed; keeping the template probe."); return; }

            AssetDatabase.ImportAsset(cubePath, ImportAssetOptions.ForceSynchronousImport);
            var cube = AssetDatabase.LoadAssetAtPath<Cubemap>(cubePath);
            foreach (var p in env.GetComponentsInChildren<ReflectionProbe>(true))
            {
                p.mode = ReflectionProbeMode.Custom;
                p.customBakedTexture = cube;
            }
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = cube;
            RenderSettings.reflectionIntensity = 1f;
        }

        // ================================================================== icons

        static void RenderRimIcons(Data data, List<Rim> rims, Mats mt)
        {
            const int size = 256;
            var camGo = new GameObject("_IconCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.cullingMask = 1 << IconLayer;
            cam.fieldOfView = 17f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 10f;
            var camData = cam.GetUniversalAdditionalCameraData();
            camData.renderPostProcessing = false;
            camData.antialiasing = AntialiasingMode.None;

            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
            cam.targetTexture = rt;

            var pivot = new Vector3(0f, 3f, 3.2f);
            foreach (var rim in rims)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(rim.prefab);
                go.transform.position = pivot;
                go.transform.rotation = Quaternion.Euler(0f, 0f, 0f);
                foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = IconLayer;
                var mr = go.GetComponent<MeshRenderer>();
                var mats = mr.sharedMaterials;
                mats[0] = mt.rimFinishes[0].mat;
                mats[5] = mt.calipers[1].mat;
                mr.sharedMaterials = mats;

                var camPos = pivot + new Vector3(0.38f, 0.18f, 1.95f);
                cam.transform.position = camPos;
                cam.transform.LookAt(pivot + new Vector3(0f, 0f, 0.04f));

                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                tex.Apply();
                RenderTexture.active = null;

                string path = $"{IconDir}/RimIcon_{rim.prefab.name}.png";
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(go);

                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                imp.textureType = TextureImporterType.Default;
                imp.alphaIsTransparency = true;
                imp.mipmapEnabled = false;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.SaveAndReimport();

                var option = data.rimOptions[rim.name];
                option.icon = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                EditorUtility.SetDirty(option);
            }

            cam.targetTexture = null;
            rt.Release();
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);
        }
    }
}
