using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ABPlayer.Editor
{
    public static partial class FixedVenueBuilder
    {
        [MenuItem("ABPlayer/Environments/Rebuild 弹幕观众席")]
        public static void BuildAudience()
        {
            BakeAudience();
            var catalog = AssetDatabase.LoadAssetAtPath<VirtualEnvironmentCatalog>(Library+"VirtualEnvironmentCatalog.asset");
            AppendVenues(catalog);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        static void BakeAudience()
        {
            const string folder = AudienceImporter.Folder;
            const string source = folder + "AudienceHall.abstalls";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(source);
            var assets = AssetDatabase.LoadAllAssetsAtPath(source).OfType<Material>().ToArray();
            var mats = AudienceImporter.Parts.Select(p=>assets.Single(m=>m.name==p)).ToArray();
            if (!mesh) throw new InvalidDataException("Missing hall");
            foreach (var shader in mats.Select(m=>m.shader))
                if (!shader || ShaderUtil.ShaderHasError(shader))
                    throw new InvalidDataException("Invalid auditorium " + string.Join("\n",
                        ShaderUtil.GetShaderMessages(shader).Select(m=>$"{m.platform} line {m.line} {m.message}")));
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("AudienceHall");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,scene);
                var venue = root.AddComponent<FixedVenueAdapter>();
                venue.room = AddMesh(root,mesh);
                venue.room.sharedMaterials = mats;
                var screen = new GameObject("FixedScreen");
                screen.transform.SetParent(root.transform,false);
                screen.transform.localPosition = AudienceHall.Centre;
                screen.transform.localScale = new Vector3(FixedVenueAdapter.Width*AudienceHall.Scale,
                    FixedVenueAdapter.Height*AudienceHall.Scale,1);
                venue.panel = AddMesh(screen,Resources.GetBuiltinResource<Mesh>("Quad.fbx"));
                venue.panel.enabled = false;
                venue.panel.sharedMaterials = Array.Empty<Material>();
                var row = new GameObject(SceneKit.SceneManifest.Speakers);
                row.transform.SetParent(root.transform,false);
                row.transform.localPosition = Vector3.forward * AudienceHall.RowZ;
                PrefabUtility.SaveAsPrefabAsset(root,folder+"AudienceHall.prefab",out bool saved);
                if (!saved) throw new IOException("Cannot write AudienceHall.prefab");
                var cam = new GameObject("Box").AddComponent<Camera>();
                cam.transform.SetParent(root.transform,false);
                cam.scene = scene;
                cam.enabled = false;
                cam.nearClipPlane = .04f;
                cam.farClipPlane = 36;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                const string thumb = Library+"Thumbnails/"+AudienceHall.Id+".png";
                PreviewAudience(cam,venue,thumb);
                const string asset = Library+"Descriptors/"+AudienceHall.Id+".asset";
                var d = AssetDatabase.LoadAssetAtPath<VirtualEnvironmentDescriptor>(asset);
                if (!d)
                {
                    d = ScriptableObject.CreateInstance<VirtualEnvironmentDescriptor>();
                    AssetDatabase.CreateAsset(d,asset);
                }
                d.id = AudienceHall.Id;
                d.displayName = "弹幕观众席";
                d.subtitle = "前排气泡 · 固定银幕";
                d.sortOrder = 170;
                d.thumbnail = Thumbnail(thumb);
                d.accentColor = new Color(.86f,.79f,.68f);
                d.transitionVeilColor = new Color(.083f,.078f,.071f);
                d.SetContent("AudienceHall", EnvironmentContentSource.AssetBundle);
                d.commentPlacement = SceneKit.CommentPlacement.Audience;
                d.usesAmbientFilmTint = d.supportsFilmLink = true;
                d.requiresFilmMirrorTexture = false;
                d.hasReverb = true;
                d.reverbName = "满座影厅";
                d.reverbRoomDb = -24;
                d.reverbDecay = .56f;
                d.reverbSize = 1.12f;
                EditorUtility.SetDirty(d);
                Debug.Log($"[Audience] {mesh.vertexCount} vertices, {mesh.triangles.Length/3} triangles, {mats.Length} batches");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        // Synthetic comments and the render camera are created only after saving
        // the prefab. The bundled venue has neither mock comments nor a player.
        static void PreviewAudience(Camera cam, FixedVenueAdapter venue, string thumb)
        {
            var block = new MaterialPropertyBlock();
            var hall = new AudienceHall();
            var layout = new DanmakuLayoutEngine { LaneCount=5, Opacity=.96f };
            layout.SetPresentation(DanmakuDisplayMode.Overlay,false,true);
            layout.AddItems(new[] {
                new DanmakuItem { Id=1, ProgressMs=10, Content="这就是浪漫吧" },
                new DanmakuItem { Id=2, ProgressMs=370, Content="太美了！！" },
                new DanmakuItem { Id=3, ProgressMs=780, Content="泪目了" }
            });
            var tuning = VenueTuning.LoadEditorTuningForFolder(AudienceImporter.Folder);
            var aud = tuning.audience;
            using var bubbles = new DanmakuMeshRenderer(venue.transform);
            bubbles.Transform.localPosition = Vector3.forward * AudienceHall.BubbleZ + aud.originOffset.ToVector3();
            bubbles.PrewarmStringImmediate("这就是浪漫吧太美了！！泪目了哈哈哈前方高能");
            var items = layout.Step(1140,.01f,false,1);
            void Display(bool chat, float level)
            {
                if (chat)
                {
                    bubbles.RebuildAudience(items,true,aud);
                    hall.React(items,true);
                }
                else bubbles.ClearMesh();
                hall.Apply(block);
                block.SetVector("_VenueLighting",new Vector4(0,0,0,1));
                block.SetFloat("_House",level);
                venue.room.SetPropertyBlock(block);
            }
            cam.transform.localPosition = Vector3.up*FixedVenueAdapter.EyeHeight - tuning.roomOffset.ToVector3();
            Display(false,1);
            string dir = Environment.GetEnvironmentVariable("ABPLAYER_VERIFY_SCRATCH");
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            void Shot(string name,float pitch,float yaw,float fov,int w=1920,int h=1200)
            {
                if (!string.IsNullOrEmpty(dir)) Capture(cam,Path.Combine(dir,name+".png"),w,h,fov,pitch,yaw);
            }
            Shot("House",-1,0,67);
            Shot("Stalls",16,0,38);
            Shot("Aisle",4,64,76,1248,830);
            Shot("Booth",-2,180,81,1248,830);
            Shot("Balcony",41,-31,72,1248,830);
            Shot("Detail",28,83,66,1248,830);
            AudiencePreview.WithFilm(cam,venue,"mist-meadow",()=>
            {
                Display(true,.048f);
                Shot("Film",0,0,66);
                Display(true,.32f);
                Shot("Paused",0,0,66);
                // Keep both dimensions on 4-pixel boundaries for Android
                // block compression. The picker crops to its banner aspect.
                Capture(cam,thumb,528,176,43,3);
            });
            Display(false,1);
            AudiencePreview.WithFilm(cam,venue,"obsidian-lake",()=>
            {
                Display(true,.048f);
                Shot("Lake",0,0,66);
                Display(true,.32f);
                Shot("Audience",0,0,66);
            });
            layout.LaneCount=8;
            layout.FontSizeScale=1.02f;
            layout.AddItems(new[] {
                new DanmakuItem { Id=4, ProgressMs=1170, Content="哈哈哈哈哈哈" },
                new DanmakuItem { Id=5, ProgressMs=1210, Content="前方高能" }
            });
            items=layout.Step(1540,.02f,false,1);
            Display(true,1);
            cam.transform.localPosition += new Vector3(.15f,-.12f,.1f);
            Shot("Lean",9,0,57,1550,960);
        }
    }
}
