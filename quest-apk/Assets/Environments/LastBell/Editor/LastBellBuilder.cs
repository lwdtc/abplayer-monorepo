using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ABPlayer.Editor
{
    public static partial class FixedVenueBuilder
    {
        const string RoofPath = "Assets/Environments/LastBell/";

        [MenuItem("ABPlayer/Environments/Rebuild 世界末日倒计时")]
        public static void BuildLastBell()
        {
            BakeLastBell();
            var catalog = AssetDatabase.LoadAssetAtPath<VirtualEnvironmentCatalog>(Library+"VirtualEnvironmentCatalog.asset");
            AppendVenues(catalog);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        static Texture2D RoofMap(string name, int size, bool linear = false)
        {
            var path = RoofPath + name;
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!importer) throw new FileNotFoundException(path);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = !linear;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.maxTextureSize = size;
            importer.npotScale = TextureImporterNPOTScale.ToNearest;
            importer.isReadable = false;
            importer.mipmapEnabled = true;
            importer.mipmapFilter = TextureImporterMipFilter.KaiserFilter;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = size == 8192 ? 2 : 4;
            var settings = importer.GetPlatformTextureSettings("Android");
            settings.overridden = true;
            settings.maxTextureSize = size;
            settings.format = size <= 1024 ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6;
            importer.SetPlatformTextureSettings(settings);
            AssetDatabase.WriteImportSettingsIfDirty(path);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static AudioClip SchoolLoop()
        {
            const string file = "Assets/Environments/Ambience/LastBell.ogg";
            var importer = (AudioImporter)AssetImporter.GetAtPath(file);
            var settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.CompressedInMemory;
            settings.preloadAudioData = false;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = .62f;
            importer.defaultSampleSettings = settings;
            importer.loadInBackground = true;
            importer.forceToMono = false;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<AudioClip>(file);
        }

        static void BakeLastBell()
        {
            const string id = LastBell.Id;
            var dusk = RoofMap("Sunset.jpg",8192);
            var night = RoofMap("BlueHour.jpg",8192);
            var hills = RoofMap("Hills.jpg",8192);
            var roof = RoofMap("Roof.jpg",4096);
            var dust = RoofMap("Ion.jpg",4096);
            LastBellMaps.Bake(RoofPath);
            var relief = RoofMap("Relief.png",2048,true);
            var clock = RoofMap("Digits.png",1024,true);
            const string source = RoofPath+"LastBell.abroof";
            AssetDatabase.ImportAsset(source,ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(source);
            if (!mesh || mesh.subMeshCount != LastBellMesh.Batches.Length)
                throw new InvalidDataException("Invalid roof geometry");
            LastBellMaps.Shadows(mesh,RoofPath+"Shadows.png");
            var shadows = RoofMap("Shadows.png",1024,true);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(RoofPath+"LastBell.shader");
            if (!shader) throw new FileNotFoundException("LastBell.shader");
            if (ShaderUtil.ShaderHasError(shader)) throw new InvalidDataException(string.Join("\n",
                Array.ConvertAll(ShaderUtil.GetShaderMessages(shader), m => $"{m.platform} line {m.line} {m.message}")));
            var materials = new Material[LastBellMesh.Batches.Length];
            for (int i=0; i<materials.Length; i++)
            {
                string file = RoofPath + LastBellMesh.Batches[i] + ".mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(file);
                if (!m)
                {
                    m = new Material(shader);
                    AssetDatabase.CreateAsset(m,file);
                }
                materials[i] = m;
                m.shader = shader;
                m.SetFloat("_Style", i);
                m.mainTexture = i switch { 1 => dusk, 3 => clock, 4 or 5 => dust, _ => roof };
                if (i == 0) m.SetTexture("_Detail",relief);
                if (i == 1) m.SetTexture("_Detail",night);
                if (i == 0) m.SetTexture("_Extra",shadows);
                if (i == 1) m.SetTexture("_Extra",hills);
                bool transparent = i == 2 || i == 5;
                m.SetFloat("_Write",transparent ? 0 : 1);
                m.SetFloat("_Dest",i == 2 ? 10 : i == 5 ? 1 : 0);
                m.renderQueue = i == 2 ? 2590 : i == 5 ? 2540 : i == 1 ? 2450 : 2000;
                EditorUtility.SetDirty(m);
            }
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("LastBell");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,scene);
                var seat = root.AddComponent<FixedVenueAdapter>();
                seat.room = AddMesh(root,mesh);
                seat.room.sharedMaterials = materials;
                seat.bundledAmbience = SchoolLoop();
                var screen = new GameObject("FixedScreen");
                screen.transform.SetParent(root.transform,false);
                screen.transform.localPosition = LastBell.Centre;
                screen.transform.localScale = new Vector3(FixedVenueAdapter.Width * LastBell.Scale,
                    FixedVenueAdapter.Height * LastBell.Scale,1);
                seat.panel = AddMesh(screen,Resources.GetBuiltinResource<Mesh>("Quad.fbx"));
                seat.panel.enabled = false;
                seat.panel.sharedMaterials = Array.Empty<Material>();
                PrefabUtility.SaveAsPrefabAsset(root,RoofPath+"LastBell.prefab",out bool saved);
                if (!saved) throw new IOException("Failed to save LastBell");
                var cam = new GameObject("Seat").AddComponent<Camera>();
                cam.transform.SetParent(root.transform,false);
                cam.scene = scene;
                cam.transform.localPosition = Vector3.up * FixedVenueAdapter.EyeHeight;
                cam.enabled = false;
                cam.nearClipPlane = .04f;
                cam.farClipPlane = 360;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                const string thumb = Library+"Thumbnails/"+id+".png";
                PreviewLastBell(cam,seat,thumb);
                const string asset = Library+"Descriptors/"+id+".asset";
                var d = AssetDatabase.LoadAssetAtPath<VirtualEnvironmentDescriptor>(asset);
                if (!d)
                {
                    d = ScriptableObject.CreateInstance<VirtualEnvironmentDescriptor>();
                    AssetDatabase.CreateAsset(d,asset);
                }
                d.id = id;
                d.displayName = "世界末日倒计时";
                d.subtitle = "黄昏天台 · 固定银幕";
                d.sortOrder = 150;
                d.thumbnail = Thumbnail(thumb);
                d.accentColor = new Color(1,.55f,.42f);
                d.transitionVeilColor = new Color(.06f,.06f,.15f);
                d.SetContent("LastBell", EnvironmentContentSource.AssetBundle);
                d.usesAmbientFilmTint = d.supportsFilmLink = true;
                d.requiresFilmMirrorTexture = false;
                d.hasReverb = true;
                d.reverbName = "学校天台";
                d.reverbRoomDb = -27;
                d.reverbDecay = .21f;
                d.reverbSize = 1.8f;
                EditorUtility.SetDirty(d);
                Debug.Log($"[LastBell] {mesh.vertexCount} vertices, {mesh.subMeshCount} batches, " +
                    $"{dusk.width}x{dusk.height} {dusk.format} / {night.width}x{night.height}, deck {roof.width}, relief {relief.width}, dust {dust.width}");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        static void PreviewLastBell(Camera cam, FixedVenueAdapter seat, string thumb)
        {
            var block = new MaterialPropertyBlock();
            void Set(int seconds,float t)
            {
                new LastBell.Moment(5400000L-seconds*1000L,5400000L).Apply(block,t);
                block.SetVector("_VenueLighting",new Vector4(0,0,0,1));
                seat.room.SetPropertyBlock(block);
            }
            Set(2292,1.9f);
            Capture(cam,thumb,528,174,53,-22);
            string dir = Environment.GetEnvironmentVariable("ABPLAYER_VERIFY_SCRATCH");
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            void Shot(string name, float pitch=-9, float yaw=0, float fov=74) =>
                Capture(cam, Path.Combine(dir,name+".png"),1760,990,fov,pitch,yaw);
            var tex = new Texture2D(2,2);
            var material = new Material(Shader.Find("Unlit/Texture"));
            try
            {
                // Optional review stills are bound only after the prefab and
                // thumbnail have been saved. They are never part of a bundle.
                void Frame(string name)
                {
                    string file = Path.Combine(dir,name + "-frame.png");
                    seat.panel.enabled = File.Exists(file) && tex.LoadImage(File.ReadAllBytes(file));
                    if (!seat.panel.enabled) return;
                    material.mainTexture = tex;
                    string rect = Environment.GetEnvironmentVariable("ABPLAYER_VENUE_FRAME_RECT");
                    if (!string.IsNullOrEmpty(rect))
                    {
                        int[] r = Array.ConvertAll(rect.Split(','), int.Parse);
                        material.mainTextureOffset = new Vector2((float)r[0]/tex.width,(float)r[1]/tex.height);
                        material.mainTextureScale = new Vector2((float)r[2]/tex.width,(float)r[3]/tex.height);
                    }
                    seat.panel.sharedMaterial = material;
                }
                Frame("Sunset");
                Shot("Sunset");
                Shot("Desk",25,46,57);
                Shot("Back",0,180,79);
                Shot("Clock",3,40,20);
                Frame("Approach");
                Set(206,4);
                Shot("Approach");
                Set(146,8);
                Shot("Breakup",-47,8,88);
                Frame("Farewell");
                Set(0,17);
                Shot("Farewell");
                Shot("Zenith",-78,0,87);
            }
            finally { Object.DestroyImmediate(material); Object.DestroyImmediate(tex); }
        }
    }
}
