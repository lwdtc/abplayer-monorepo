using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

namespace ABPlayer.Editor
{
    [ScriptedImporter(2, "abstalls")]
    public sealed class AudienceImporter : ScriptedImporter
    {
        public const string Folder = "Assets/Environments/AudienceHall/";
        const string Studio = "Assets/Environments/FixedVenues/";
        public static readonly string[] Parts = { "Hall", "Audience" };
        [Serializable] class Plan { public int seed; }

        public override void OnImportAsset(AssetImportContext ctx)
        {
            foreach (var file in new[] { "Auditorium", "Spectators", "Stalls", "AuditoriumBake", "HallLightmap", "HallSurfaces" })
                ctx.DependsOnSourceAsset(Folder+"Editor/"+file+".cs");
            foreach (var file in new[] { "ScreeningRoomImporter", "ScreeningBake", "ScreeningLounge", "ScreeningStage", "VenueBake" })
                ctx.DependsOnSourceAsset(Studio+"Editor/"+file+".cs");
            ctx.DependsOnSourceAsset("Assets/ABPlayer/Scripts/Environments/AudienceHall.cs");
            var plan = JsonUtility.FromJson<Plan>(File.ReadAllText(ctx.assetPath));
            var builder = new VenueGeometry.ScreeningMesh();
            var mesh = builder.BuildAuditorium(plan.seed);
            ctx.AddObjectToAsset("AudienceHall",mesh);
            ctx.SetMainObject(mesh);
            HallSurfaces.Create(ctx,out var albedo,out var materialMap);
            ctx.AddObjectToAsset("Albedo",albedo);
            ctx.AddObjectToAsset("Materials",materialMap);
            ctx.AddObjectToAsset("RoomLight",builder.HallLightmap);
            var yarn=builder.Fibres();
            ctx.AddObjectToAsset("Yarn",yarn);
            for (int i=0; i<Parts.Length; ++i)
            {
                string path=Folder+(i==0 ? "ScreeningHall.shader" : "AudienceHall.shader");
                ctx.DependsOnArtifact(path);
                var shader=AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (!shader) throw new InvalidDataException(path);
                var material=new Material(shader) { name=Parts[i], renderQueue=2000+i, mainTexture=albedo };
                if(i==0)
                {
                    material.SetTexture("_SurfaceMap",materialMap);
                    material.SetTexture("_RoomLight",builder.HallLightmap);
                    material.SetTexture("_Yarn",yarn);
                }
                ctx.AddObjectToAsset(material.name,material);
            }
        }
    }

    sealed partial class VenueGeometry
    {
        internal sealed partial class ScreeningMesh
        {
            readonly List<Vector4> cues = new();
            System.Random variety;
            float Between(float a,float b) => Mathf.Lerp(a,b,(float)variety.NextDouble());

            public Mesh BuildAuditorium(int seed)
            {
                variety=new System.Random(seed);
                charts=new List<Chart>();
                House();
                Stalls();
                BoxSeat();
                int firstViewer=index.Count;
                cues.AddRange(new Vector4[pos.Count]);
                charting=false;
                Viewers();
                if (cues.Count!=pos.Count) throw new InvalidDataException("Missing spectator attributes");
                BakeHall(out var lamps, out var transfer);
                firstViewer=CompactForBox(firstViewer,lamps,transfer);
                var mesh=new Mesh { name="AudienceHall", indexFormat=IndexFormat.UInt32 };
                mesh.SetVertices(pos);
                mesh.SetNormals(norm);
                mesh.SetColors(paint);
                mesh.SetUVs(0,coords);
                mesh.SetUVs(1,lamps,0,pos.Count);
                mesh.SetUVs(2,transfer,0,pos.Count);
                mesh.SetUVs(3,cues);
                mesh.subMeshCount=2;
                mesh.SetTriangles(index,0,firstViewer,0,false);
                mesh.SetTriangles(index,firstViewer,index.Count-firstViewer,1,false);
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                return mesh;
            }

            // Shade the complete model first so out-of-view geometry still
            // casts shadows and reflects light. Only discard back-facing
            // triangles which cannot turn towards any eye in the seating box.
            int CompactForBox(int start,Vector4[] lamps,Vector4[] transfer)
            {
                int cursor=0, split=0;
                var remap=new int[pos.Count];
                var centre=new Vector3(0,1.25f,-.39f);
                for(int i=0;i<index.Count;i+=3)
                {
                    if(i==start) split=cursor;
                    var a=pos[index[i]];
                    var normal=Vector3.Cross(pos[index[i+1]]-a,pos[index[i+2]]-a);
                    float margin=3.64f*Mathf.Abs(normal.x)+1.81f*Mathf.Abs(normal.y)+2.41f*Mathf.Abs(normal.z);
                    if(i>=start) margin+=.49f*normal.magnitude;
                    if(Vector3.Dot(normal,centre-a)<-margin) continue;
                    for(int k=0;k<3;k++)
                    {
                        int v=index[i+k];
                        remap[v]=1;
                        index[cursor++]=v;
                    }
                }
                index.RemoveRange(cursor,index.Count-cursor);
                int count=0;
                for(int v=0;v<remap.Length;v++)
                {
                    if(remap[v]==0) continue;
                    remap[v]=count;
                    pos[count]=pos[v]; norm[count]=norm[v]; coords[count]=coords[v];
                    paint[count]=paint[v]; cues[count]=cues[v];
                    lamps[count]=lamps[v]; transfer[count]=transfer[v];
                    count++;
                }
                for(int i=0;i<index.Count;i++) index[i]=remap[index[i]];
                int excess=pos.Count-count;
                pos.RemoveRange(count,excess); norm.RemoveRange(count,excess);
                coords.RemoveRange(count,excess); paint.RemoveRange(count,excess);
                cues.RemoveRange(count,excess);
                return split;
            }
        }
    }
}
