using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace ABPlayer.Editor
{
    internal static class AudienceChecks
    {
        internal static void CheckVenue(GameObject root)
        {
            var seat = root.GetComponent<FixedVenueAdapter>();
            if (!seat || !seat.room || !seat.panel || seat.panel.enabled || seat.bundledAmbience ||
                seat.panel.transform.localPosition != AudienceHall.Centre ||
                Vector3.Distance(seat.panel.transform.localScale, new Vector3(10.8f,6.075f,1)) > .001f)
                throw new InvalidDataException("Invalid audience screen or adapter");
            var mesh = seat.room.GetComponent<MeshFilter>().sharedMesh;
            var mats = seat.room.sharedMaterials;
            if (!mesh || mesh.vertexCount < 20000 || mesh.vertexCount > 265000 || mesh.subMeshCount != 2 ||
                mesh.GetIndexCount(0)+mesh.GetIndexCount(1)>390000*3 ||
                !mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Tangent) ||
                !mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord3) ||
                mats.Length!=2 || mats.Any(m=>!m || !m.shader || m.renderQueue>=VirtualEnvironmentAdapter.ForbiddenQueueThreshold) ||
                mats[0].shader.name!="ABPlayer/Screening Hall" || mats[1].shader.name!="ABPlayer/AudienceHall")
                throw new InvalidDataException("Missing auditorium geometry, tangents or viewer draw");
            var cloth=mats[0].GetTexture("_MainTex") as Texture2D;
            var detail=mats[0].GetTexture("_SurfaceMap") as Texture2D;
            var light=mats[0].GetTexture("_RoomLight") as Texture2D;
            if (!cloth || !detail || !light || cloth==detail || cloth==light || light==detail ||
                cloth.width!=2048 || detail.width!=2048 || light.width!=2048 || light.height!=2048 ||
                cloth.mipmapCount<8 || detail.mipmapCount<8 || light.mipmapCount!=1 ||
                mats[1].GetTexture("_MainTex")!=cloth)
                throw new InvalidDataException("Missing auditorium PBR maps or lightmap");
        }

        // Use the same scheduler and SDF meshes as the player. Include a dense
        // burst, a paused frame, all seat pairs, a seek, and both exit styles.
        internal static void Verify()
        {
            void Check(bool ok,string message)
            {
                if (!ok) throw new InvalidOperationException("Audience " + message);
            }
            var engine = new DanmakuLayoutEngine { LaneCount = 8, FontSizeScale = 1.02f, MinWeight = 3, AllowTop = false };
            var words = new[] { "哈哈哈哈", "太帅了", "前方高能", "泪目", "居然", "普通留言" };
            var moods = new[] { DanmakuReaction.Laugh, DanmakuReaction.Cheer, DanmakuReaction.Tension,
                DanmakuReaction.Moved, DanmakuReaction.Surprise, DanmakuReaction.Speech };
            for (int i=0; i<words.Length; i++)
                Check(DanmakuKeywords.Classify(words[i]) == moods[i], words[i]);
            engine.SetPresentation(DanmakuDisplayMode.Overlay, false, true);
            engine.AddItems(new[] {
                new DanmakuItem { Id=81, ProgressMs=0, Weight=2, Content="filtered" },
                new DanmakuItem { Id=82, ProgressMs=0, Weight=9, Mode=5, Content="filtered" },
                new DanmakuItem { Id=83, ProgressMs=15000, Weight=8, Content="普通留言" }
            });
            engine.AddItems(words.Select((text,i) => new DanmakuItem {
                Id=i+1, ProgressMs=100, Weight=8, FontSize=40, Content=text+new string('长',50)
            }).ToArray());
            var active = engine.Step(450,.01f,false,1);
            Check(engine.InAudience && active.Count==5 && active.Select(a=>a.Seat/2).Distinct().Count()==5 &&
                active.All(a=>a.Id<7) && active[0].Reaction==DanmakuReaction.Laugh,"collision, shield or classification");
            var start = active[0].AgeSec;
            int seat = active[0].Seat;
            engine.Step(450,.09f,false,1);
            Check(active[0].AgeSec==start && active[0].Seat==seat,"paused drift");

            using var renderer = new DanmakuMeshRenderer(null);
            var authored = VenueTuning.LoadEditorTuningForFolder(AudienceImporter.Folder);
            foreach (var cfg in new[] { VenueTuning.Identity.audience, authored.audience })
            {
                renderer.RebuildAudience(active, true, cfg);
                Check(renderer.ActiveBubbleCount == 5 && renderer.ActiveDrawCallCount <= 3 &&
                    renderer.ActiveQuadCount > 70, "missing text or unbatched audience");
                var all = renderer.Transform.GetComponentsInChildren<MeshFilter>();
                Check(all.Length == 2, "bubble geometry missing");
                Vector3 origin = cfg.originOffset != null ? cfg.originOffset.ToVector3() : Vector3.zero;
                foreach (var filter in all)
                foreach (var p in filter.sharedMesh.vertices)
                {
                    // At a low, forward-leaning eye the nearest edge must still
                    // project below the full 16:9 opening in both eyes.
                    float eye = FixedVenueAdapter.EyeHeight - .12f;
                    float py = p.y + origin.y;
                    float pz = AudienceHall.BubbleZ + origin.z + p.z;
                    float upper = (py - eye) / (pz - .1f);
                    float lower = (AudienceHall.Centre.y - 3.0375f - eye) / (AudienceHall.Centre.z - .1f);
                    Check(upper < lower && py > .015f && Mathf.Abs(p.x + origin.x) < AudienceHall.Pitch * 5,
                        $"screen or aisle overlap p=({p.x:F3},{py:F3},{pz:F3}) upper={upper:F4} lower={lower:F4}");
                }
            }
            var hall = new AudienceHall();
            var block = new MaterialPropertyBlock();
            hall.React(active,true);
            hall.Apply(block);
            Check(block.GetVectorArray("_Gestures").Count(v=>v.w>0)==5,"actor activation");
            hall.Apply(block);
            Check(block.GetVectorArray("_Gestures").All(v=>v==Vector4.zero),"stale gesture");
            engine.Step(15100,.01f,false,1);
            Check(active.Count==1 && active[0].Id==83,"seek");
            engine.SetPresentation(DanmakuDisplayMode.Overlay,false);
            Check(!engine.InAudience && engine.DisplayMode==DanmakuDisplayMode.Overlay && active.Count==0,"restore overlay");
            engine.SetPresentation(DanmakuDisplayMode.DualWing,false,true);
            engine.LaneCount=3;
            engine.Step(520,.01f,false,1);
            Check(active.Count==2,"low density");
            engine.SetPresentation(DanmakuDisplayMode.DualWing,false);
            engine.Step(520,.01f,false,1);
            renderer.RebuildMesh(active,3,.8f,.1f,1,-.2f,.74f,false);
            Check(renderer.ActiveBubbleCount>0 && !engine.InAudience,"restore wing bubbles");
            Debug.Log("[Audience] Verified scheduling, reactions, aperture, pause, seek and restoration");
        }
    }
}
