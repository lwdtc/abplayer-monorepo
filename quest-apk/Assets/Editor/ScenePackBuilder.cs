using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace ABPlayer.Editor
{
    public static class ScenePackBuilder
    {
        const string CatalogAsset = "Assets/Resources/" + ScenePackCatalog.ResourceName + ".json";

        // Build all external roots together, so both implicit duplicates and
        // explicit bundle dependencies are visible to the checks.
        internal static AssetBundleBuild[] Validate(VirtualEnvironmentCatalog catalog)
        {
            var ids = new HashSet<string>();
            var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var builds = new List<AssetBundleBuild>();
            var apk = new HashSet<string>(AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(catalog), true));
            foreach (var scene in catalog.environments)
            {
                if (!scene || !Regex.IsMatch(scene.id, @"\A[a-z0-9][a-z0-9-]{0,62}\z") || !ids.Add(scene.id))
                    throw new InvalidDataException("Missing, invalid or duplicate scene id: " + scene);
                if (!scene.IsExternal) continue;
                var path = EnvironmentContent.EditorPath(scene);
                if (scene.isPassthrough || scene.ambienceLoop || !scene.thumbnail || apk.Contains(path) ||
                    !EnvironmentContent.EditorPrefab(scene))
                    throw new InvalidDataException("Invalid external scene or catalog embeds its payload: " + scene.id);
                foreach (var dependency in AssetDatabase.GetDependencies(path, true))
                {
                    if (!dependency.StartsWith("Assets/", StringComparison.Ordinal) ||
                        dependency.EndsWith(".cs") || dependency.EndsWith(".cginc") || dependency.EndsWith(".hlsl")) continue;
                    if (dependency.Contains("/Resources/") || apk.Contains(dependency))
                        throw new InvalidDataException(scene.id + " references bundled APK content: " + dependency);
                    if (owners.TryGetValue(dependency, out string other))
                        throw new InvalidDataException(scene.id + " and " + other + " share " + dependency);
                    owners.Add(dependency, scene.id);
                }
                var assetNames = new List<string> { path };
                var addressableNames = new List<string> { SceneKit.SceneManifest.Address };
                string tuningPath = VenueTuning.EditorPath(scene);
                if (!string.IsNullOrEmpty(tuningPath) && File.Exists(tuningPath))
                {
                    if (apk.Contains(tuningPath))
                        throw new InvalidDataException(scene.id + " tuning references APK content: " + tuningPath);
                    if (owners.TryGetValue(tuningPath, out string other))
                        throw new InvalidDataException(scene.id + " and " + other + " share " + tuningPath);
                    owners.Add(tuningPath, scene.id);
                    assetNames.Add(tuningPath);
                    addressableNames.Add(SceneKit.SceneManifest.TuningAsset);
                }
                builds.Add(new AssetBundleBuild
                {
                    assetBundleName = scene.id + ".abscene",
                    assetNames = assetNames.ToArray(),
                    addressableNames = addressableNames.ToArray()
                });
            }
            if (builds.Count == 0) throw new InvalidDataException("No external environments in the catalog");
            return builds.ToArray();
        }

        [MenuItem("ABPlayer/Environments/Build Quest scene packs")]
        public static void Build()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new InvalidOperationException("Switch the active build target to Android first.");
            string scratch = Environment.GetEnvironmentVariable("ABPLAYER_VERIFY_SCRATCH");
            BuildPacks(string.IsNullOrEmpty(scratch) ? "Build" : Path.Combine(scratch, "Build"), out _);
        }

        // Separate artifact smoke test. PlayMode uses authoring assets and can run before any bundle exists.
        public static void VerifyPacks()
        {
            var folder = Environment.GetEnvironmentVariable("ABPLAYER_SCENE_PACK_DIR");
            if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("Set ABPLAYER_SCENE_PACK_DIR");
            var index = JsonUtility.FromJson<ScenePackCatalog>(File.ReadAllText(Path.Combine(folder, "catalog.json")));
            var catalog = VirtualEnvironmentCatalog.LoadOrCreateFallback();
            if (index.scene_protocol_version != ScenePackCatalog.Version || index.unity_version != Application.unityVersion ||
                index.scenes.Count(s => s.external) != Validate(catalog).Length)
                throw new InvalidDataException("Pack catalog mismatch");
            foreach (var entry in index.scenes.Where(s => s.external))
            {
                var source = catalog.FindById(entry.id);
                var file = Path.Combine(folder, entry.id + ".abscene");
                if (!source || !source.IsExternal || new FileInfo(file).Length != entry.bytes ||
                    ScenePackCatalog.Digest(file) != entry.sha256) throw new InvalidDataException(file);
                var bundle = AssetBundle.LoadFromFile(file);
                if (!bundle) throw new InvalidDataException("Cannot open " + file);
                try
                {
                    var root = bundle.LoadAsset<GameObject>("environment");
                    var adapter = root ? root.GetComponent<VirtualEnvironmentAdapter>() : null;
                    var original = EnvironmentContent.EditorPrefab(source).GetComponent<VirtualEnvironmentAdapter>();
                    if (!adapter || !original || adapter.GetType() != original.GetType() ||
                        (original.bundledAmbience && (!adapter.bundledAmbience ||
                            adapter.bundledAmbience.name != original.bundledAmbience.name)))
                        throw new InvalidDataException("Missing scene root, adapter or ambience in " + file);
                    if (adapter is FixedVenueAdapter seat && (!seat.panel || !seat.room ||
                        !seat.room.GetComponent<MeshFilter>().sharedMesh || !seat.room.sharedMaterial ||
                        (entry.id == "rain-crossing" && (!seat.room.sharedMaterial.GetTexture("_SeatLight") ||
                            !seat.room.sharedMaterial.GetTexture("_Walls")))))
                        throw new InvalidDataException("Invalid bundled venue in " + file);
                    if (entry.id == LastBell.Id) CheckRooftop(root);
                    if (entry.id == InkFrame.Id) CheckInkFrame(root, androidBundle: true);
                    if (entry.id == AudienceHall.Id) AudienceChecks.CheckVenue(root);
                    var packedTuning = bundle.LoadAsset<TextAsset>(SceneKit.SceneManifest.TuningAsset);
                    if (packedTuning)
                    {
                        var resolved = VenueTuning.Resolve(packedTuning.text, null);
                        if (resolved == null) throw new InvalidDataException("Invalid packed tuning in " + file);
                        Debug.Log($"[ScenePack] Verified packed tuning in {entry.id} ({packedTuning.text.Length} chars)");
                    }
                    else if (!string.IsNullOrEmpty(VenueTuning.EditorPath(source)) && File.Exists(VenueTuning.EditorPath(source)))
                        throw new InvalidDataException("Missing expected packed tuning asset in " + file);
                    Debug.Log($"[ScenePack] Loaded {entry.id}: {root.name} ({adapter.GetType().Name})");
                }
                finally { bundle.Unload(true); }
            }
        }

        internal static void CheckInkFrame(GameObject root, bool androidBundle = false)
        {
            var seat = root.GetComponent<FixedVenueAdapter>();
            if (!seat || !seat.panel || seat.panel.enabled || !seat.room ||
                seat.panel.transform.localPosition != InkFrame.Centre ||
                Vector3.Distance(seat.panel.transform.localScale,new Vector3(5.4f,3.0375f,1))>.001f)
                throw new InvalidDataException("Missing InkFrame aperture");
            var mesh = seat.room.GetComponent<MeshFilter>().sharedMesh;
            var materials = seat.room.sharedMaterials;
            if (!mesh || mesh.subMeshCount != 2 || materials.Length != 2)
                throw new InvalidDataException("Missing InkFrame page or lettering layer");
            if (mesh.vertexCount >= 4096 || mesh.GetIndexCount(1) < 600)
                throw new InvalidDataException($"InkFrame vertices={mesh.vertexCount} lettering indices={mesh.GetIndexCount(1)}");
            for (int i = 0; i < materials.Length; i++)
            {
                var material = materials[i];
                if (!material || !material.shader || material.shader.name != "ABPlayer/InkFrame")
                    throw new InvalidDataException($"InkFrame layer {i} missing shader on {material}");
                if (material.renderQueue != (i == 0 ? 2000 : 2420))
                    throw new InvalidDataException($"InkFrame {material.name} queue={material.renderQueue}");
                // An Android shader cannot execute on the editor's D3D device.
                // Check the packed material's own saved properties against a
                // local compile of the same shader without editing the bundle.
                Material probe = null;
                try
                {
                    if (androidBundle)
                    {
                        probe = new Material(material);
                        probe.shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Environments/InkFrame/InkFrame.shader");
                    }
                    var check = probe ? probe : material;
                    if (!check.shader || !check.shader.isSupported || !check.HasProperty("_Effects") ||
                        check.GetFloat("_Effects") != i || check.GetFloat("_Src") != (i == 0 ? 1 : 5) ||
                        check.GetFloat("_Dst") != (i == 0 ? 0 : 10))
                        throw new InvalidDataException($"InkFrame {material.name} supported={material.shader.isSupported} " +
                            $"effects={check.GetFloat("_Effects")} src={check.GetFloat("_Src")} dst={check.GetFloat("_Dst")}");
                }
                finally { if (probe) UnityEngine.Object.DestroyImmediate(probe); }
            }
        }

        internal static void CheckRooftop(GameObject root)
        {
            var seat = root.GetComponent<FixedVenueAdapter>();
            if (!seat || !seat.panel || seat.panel.enabled || !seat.room || !seat.bundledAmbience ||
                seat.panel.transform.localPosition != new Vector3(0,1.9f,4.05f) ||
                Vector3.Distance(seat.panel.transform.localScale,new Vector3(5.4f,3.0375f,1))>.001f)
                throw new InvalidDataException("Invalid LastBell seat, clock or soundtrack");
            var mesh = seat.room.GetComponent<MeshFilter>().sharedMesh;
            var mats = seat.room.sharedMaterials;
            if (!mesh || mesh.vertexCount>=65536 || mesh.subMeshCount!=6 || mats.Length!=6 ||
                !mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Tangent) ||
                mats.Any(m => !m || !m.shader || m.shader.name!="ABPlayer/LastBell" ||
                    m.renderQueue >= VirtualEnvironmentAdapter.ForbiddenQueueThreshold ||
                    !m.mainTexture || m.mainTexture.mipmapCount<=1 || m.mainTexture.isReadable) ||
                mats[0].GetTexture("_Detail") is not Texture2D relief || relief.isDataSRGB || relief.width!=2048 ||
                !mats[0].GetTexture("_Extra") || !mats[1].GetTexture("_Extra") ||
                mats[1].GetTexture("_Detail") is not Texture2D dusk || dusk.width!=8192 ||
                mats[1].mainTexture.width!=dusk.width || mats[1].mainTexture.height!=dusk.height ||
                mats[3].mainTexture.name!="Digits" || mats[4].mainTexture.width!=4096)
                throw new InvalidDataException("Missing LastBell geometry, normals, coast, LED atlas or comet");
        }

        static string BuildPacks(string output, out string json)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<VirtualEnvironmentCatalog>(
                "Assets/Resources/" + VirtualEnvironmentCatalog.ResourcesPath + ".asset");
            var builds = Validate(catalog);
            var contract = JsonUtility.FromJson<ScenePackCatalog>(File.ReadAllText("../contracts/schema_version.json"));
            if (contract.scene_protocol_version != ScenePackCatalog.Version ||
                contract.android_package != PlayerSettings.GetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android))
                throw new InvalidDataException("Scene pack contract mismatch");
            contract.apk_version = PlayerSettings.bundleVersion;
            contract.creator_package_version = SceneKit.ScenePackage.Version;
            contract.platform = "quest-android";
            contract.unity_version = Application.unityVersion;
            // Building bundles can unload the catalog and invalidate its Unity objects.
            contract.scenes = catalog.GetOrderedEntries().Where(s => !s.isPassthrough).Select(s =>
                new ScenePackCatalog.Scene { id = s.id, title = s.displayName, external = s.IsExternal }).ToArray();
            if (contract.scenes.Count(s => s.external) != builds.Length)
                throw new InvalidDataException("Scene catalog and build roots disagree");
            var directory = Path.Combine(output, "ScenePacks");
            var scratch = Path.Combine(output, "SceneBundleData");
            Directory.CreateDirectory(directory);
            Directory.CreateDirectory(scratch);
            var manifest = BuildPipeline.BuildAssetBundles(scratch, builds,
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
                BuildTarget.Android);
            if (!manifest || manifest.GetAllAssetBundles().Length != builds.Length)
                throw new InvalidDataException("Incomplete Android environment bundle build");
            foreach (var entry in contract.scenes.Where(s => s.external))
            {
                string name = entry.id + ".abscene";
                if (manifest.GetAllDependencies(name).Length != 0)
                    throw new InvalidDataException("Cross-bundle dependency in " + name);
                string file = Path.Combine(directory, name);
                File.Copy(Path.Combine(scratch, name), file, true);
                entry.bytes = new FileInfo(file).Length;
                entry.sha256 = ScenePackCatalog.Digest(file);
                Debug.Log($"[ScenePack] {name} {entry.bytes} bytes SHA256={entry.sha256}");
            }
            json = JsonUtility.ToJson(contract, true);
            File.WriteAllText(Path.Combine(directory, "catalog.json"), json, new UTF8Encoding(false));
            return Path.Combine(scratch, "SceneBundleData.manifest");
        }

        internal static UnityEditor.Build.Reporting.BuildReport BuildPlayer(BuildPlayerOptions options, string output)
        {
            options.assetBundleManifestPath = BuildPacks(output, out var json);
            if (File.Exists(CatalogAsset) || File.Exists(CatalogAsset + ".meta"))
                throw new IOException("Cannot overwrite an existing build input: " + CatalogAsset);
            try
            {
                File.WriteAllText(CatalogAsset, json, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(CatalogAsset, ImportAssetOptions.ForceSynchronousImport);
                if (!AssetDatabase.LoadAssetAtPath<TextAsset>(CatalogAsset))
                    throw new InvalidDataException("Scene catalog import failed");
                return BuildPipeline.BuildPlayer(options);
            }
            finally
            {
                if (File.Exists(CatalogAsset) && !AssetDatabase.MoveAssetToTrash(CatalogAsset))
                    throw new IOException("Could not recycle generated scene catalog");
            }
        }
    }
}
