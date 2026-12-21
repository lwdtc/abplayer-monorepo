#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace ABPlayer
{
    internal sealed partial class LoungeSet
    {
        // Editor-only CPU lightmapper for the procedural room. All coordinates are in room space.
        // Only the resulting textures ship. Re-centering never changes the light in room space.
        List<Bounds> solids;
        List<Chart> charts;
        readonly List<(Chart chart, Node tree, int y)> scanlines = new();
        void FinishBakeGroup()
        {
            if (charts==null) return;
            var tree=new Node(new List<Bounds>(solids),0,solids.Count);
            foreach (var c in charts)
                for(int y=0;y<c.h;y++) scanlines.Add((c,tree,y));
            charts.Clear();
        }
        readonly struct Chart
        {
            internal readonly int x,y,w,h;
            internal readonly Vector3 p,u,v,n;
            internal Chart(int x,int y,int w,int h,Vector3 p,Vector3 u,Vector3 v,Vector3 n)
            {
                this.x=x; this.y=y; this.w=w; this.h=h;
                this.p=p; this.u=u; this.v=v; this.n=n;
            }
        }

        sealed class Node
        {
            readonly Vector3 lo, hi;
            readonly Node left, right;
            internal Node(List<Bounds> objects, int start, int count)
            {
                var bounds=objects[start];
                for (int i=1;i<count;i++) bounds.Encapsulate(objects[start+i]);
                lo=bounds.min; hi=bounds.max;
                if (count==1) return;
                int axis=bounds.size.x>bounds.size.y ? 0 : 1;
                if (bounds.size[axis]<bounds.size.z) axis=2;
                objects.Sort(start,count,Comparer<Bounds>.Create((a,b)=>a.center[axis].CompareTo(b.center[axis])));
                left=new Node(objects,start,count/2);
                right=new Node(objects,start+count/2,count-count/2);
            }
            public bool Hits(Vector3 p,Vector3 inv)
            {
                float min=0, max=1;
                for (int i=0;i<3;i++)
                {
                    float a=(lo[i]-p[i])*inv[i], b=(hi[i]-p[i])*inv[i];
                    if (a>b) (a,b)=(b,a);
                    if (min<a) min=a;
                    if (max>b) max=b;
                    if (min>max) return false;
                }
                return left==null || left.Hits(p,inv) || right.Hits(p,inv);
            }
            public bool Shadow(Vector3 point,Vector3 delta)
            {
                static float Inv(float f)=>Math.Abs(f)<.000001f ? 1e7f : 1/f;
                return Hits(point,new Vector3(Inv(delta.x),Inv(delta.y),Inv(delta.z)));
            }
        }

        static readonly Vector3[] Disk=DiskPoints();
        static Vector3[] DiskPoints()
        {
            var points=new Vector3[32];
            for(int i=0;i<points.Length;i++)
            {
                float r=(float)Math.Sqrt((i+.5)/points.Length);
                points[i]=new Vector3(r*(float)Math.Cos(i*2.39996),r*(float)Math.Sin(i*2.39996),
                    (float)Math.Sqrt(1-r*r));
            }
            return points;
        }

        // The hinged deck and removable bookcase must not leave their shadows behind.
        // Encode their attenuations in opposite halves of the lightmap alpha channel.
        static float Furniture(Vector3 p,Vector3 n)
        {
            if (p.y<-.54f || p.y>-.52f || n.y<.9f) return .5f;
            if (p.x>.48f && p.z<1.31f)
            {
                Vector3 q=Quaternion.Inverse(DeckAngle)*(p-DeckPosition);
                Vector3 up=Quaternion.Inverse(DeckAngle)*Vector3.up;
                float closest=1;
                for(int i=0;i<12;i++)
                {
                    var point=q+up*(i*.024f);
                    var edge=new Vector3(Math.Max(0,Math.Abs(point.x)-.235f),
                        Math.Max(0,Math.Abs(point.y)-.195f),Math.Max(0,Math.Abs(point.z-.015f)-.039f));
                    closest=Math.Min(closest,edge.magnitude+i*.008f);
                }
                return .5f+.4f*(float)Math.Exp(-closest*18);
            }
            if (p.z<1.15f || p.z>1.87f) return .5f;
            float side=Math.Max(0,Math.Abs(Math.Abs(p.x)-.737f)-.021f);
            float end=Math.Max(0,Math.Abs(p.z-1.55f)-.095f);
            float back=Math.Max(0,Math.Abs(p.z-1.637f)-.03f);
            float dist=Math.Min((float)Math.Sqrt(side*side+end*end),Math.Max(back,Math.Abs(p.x)-.74f));
            return .5f-.39f*(float)Math.Exp(-dist*22);
        }

        static Color32 Illuminate(Vector3 p,Vector3 n,Node tree,out Color32 visibility)
        {
            p+=.0015f*n;
            // A trim edge can be exactly coplanar with this point. Only step out if the
            // next 0.05 mm clears the solid. Preserve the contact bias everywhere else.
            var step=.00005f*n;
            if (tree.Shadow(p,step) && !tree.Shadow(p+step,step)) p+=step;
            var tx=Math.Abs(n.y)>.5f ? Vector3.right : Vector3.up;
            var ty=Vector3.Cross(n,tx);
            float visible=0;
            foreach (var s in Disk)
            {
                var dir=tx*s.x+ty*s.y+n*s.z;
                if (!tree.Shadow(p,dir*.225f)) visible++;
                else if (!tree.Shadow(p,dir*.048f)) visible+=.46f;
            }
            float ao=visible/Disk.Length;
            Vector3 energy=new Vector3(.079f,.078f,.101f)*(.1f+.9f*ao);
            float Light(Vector3 center,Vector3 color,Vector3 axisA,Vector3 axisB,float intensity,float falloff,bool direct=false)
            {
                var delta=center-p;
                float cos=Vector3.Dot(n,delta);
                if(cos<=0) return 0;
                float r2=delta.sqrMagnitude;
                float power=intensity*cos/((float)Math.Sqrt(r2)*(1+falloff*r2));
                if(!direct && power<.009f) return 0;
                int open=0;
                foreach (var s in Disk)
                    if (!tree.Shadow(p,delta+axisA*s.x+axisB*s.y)) open++;
                if (power>=.009f) energy+=color*(power*open/Disk.Length);
                return (float)open/Disk.Length;
            }
            // Wide cool window, diffused warm table lamp, overhead bounce and shelf picture lights.
            float window=Light(WindowLight,new(.28f,.54f,1f),Vector3.right*1.34f,Vector3.up*.72f,1.54f,.84f,true);
            float beam=Vector3.Dot((LampLight-p).normalized,new Vector3(-.175f,.966f,.18f));
            float cone=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.49f,.91f,beam));
            float lamp=Light(LampLight,new(1f,.59f,.205f),Vector3.right*.104f,Vector3.forward*.106f,2.1f+12*cone,9.6f,true);
            // Keep the two sources separate even when their diffuse light overlaps.
            visibility=new Color(lamp,window,ao,1);
            Light(new(.45f,1.52f,.25f),new(.92f,.84f,.76f),Vector3.right*.74f,Vector3.forward*.69f,.48f,.67f);
            Light(new(-.85f,-.46f,1.14f),new(1,.46f,.19f),Vector3.right*.3f,Vector3.forward*.3f,.6f,4);
            float side=p.x>0 ? 1 : -1;
            Light(new(side*2.08f,1.46f,1.94f),new(1f,.62f,.33f),Vector3.right*.38f,Vector3.up*.08f,side>0?.68f:1.46f,3.6f);
            // Warm pools from recessed linear lighting under each lip.
            if(Math.Abs(p.x)<.75f && p.z>1.39f && p.z<1.69f && p.y<.30f)
            {
                float top=.275f-.33f*(float)Math.Floor((.275f-p.y)/.33f);
                Light(new(p.x,top,1.418f),new(1,.64f,.28f),Vector3.right*.165f,Vector3.forward*.013f,1.22f,53);
            }
            if(Math.Abs(p.x)>1.435f && p.z>2.36f && p.z<2.85f && p.y<1.68f)
            {
                float top=1.304f-.407f*(float)Math.Floor((1.304f-p.y)/.407f);
                Light(new(p.x,top,2.447f),new(1,.60f,.26f),Vector3.right*.18f,Vector3.forward*.015f,side>0?.50f:1.04f,78);
            }
            // Store square-root encoded irradiance at half scale, with headroom for light pools.
            float gain=(.39f+.61f*ao)*.5f;
            return new Color(gain*(float)Math.Sqrt(energy.x),gain*(float)Math.Sqrt(energy.y),gain*(float)Math.Sqrt(energy.z),Furniture(p,n));
        }

        void BakeLighting(Color32[] buffer,Color32[] visibility)
        {
            Parallel.ForEach(scanlines, new ParallelOptions { MaxDegreeOfParallelism=Math.Min(16,Environment.ProcessorCount) }, row=>
            {
                var (c,tree,y)=row;
                for(int x=0;x<c.w;x++)
                {
                    var p=c.p+c.u*((x+.12f)/(c.w-.76f))+c.v*((y+.12f)/(c.h-.76f));
                    int index=(c.y+y)*Atlas+c.x+x;
                    buffer[index]=Illuminate(p,c.n,tree,out visibility[index]);
                }
            });
            foreach(var row in scanlines)
            {
                if (row.y!=0) continue;
                var c=row.chart;
                for(int y=-Border;y<c.h+Border;y++)
                    for(int x=-Border;x<c.w+Border;x++)
                    {
                        if (x>=0 && y>=0 && x<c.w && y<c.h) continue;
                        int xx=Math.Min(c.w-1,Math.Max(0,x)), yy=Math.Min(c.h-1,Math.Max(0,y));
                        int src=(c.y+yy)*Atlas+c.x+xx, dst=(c.y+y)*Atlas+c.x+x;
                        buffer[dst]=buffer[src];
                        visibility[dst]=visibility[src];
                    }
            }
        }

        // Linear data, in the same UV space as Materials. RG are signed surface slopes,
        // B is perceptual roughness. Remove broad illumination before estimating pores.
        static Color32[] SurfaceData(Color32[] albedo)
        {
            const int size=Atlas/2;
            var data=new Color32[albedo.Length];
            var luma=new float[albedo.Length];
            for (int i=0;i<albedo.Length;i++)
            {
                var c=albedo[i];
                luma[i]=(c.r+2*c.g+c.b)*.25f;
            }
            Parallel.For(0,4,tile=>
            {
                int left=(tile%2)*size, bottom=(tile/2)*size;
                // Bottom to top in Unity UV space. Brushing runs along U.
                (float u,float v,float rough,float pores)=tile switch
                {
                    0 => (.0045f,.0045f,.78f,.002f),  // linen
                    1 => (.0015f,.0045f,.27f,.004f),  // brass
                    2 => (.0036f,.0031f,.41f,.004f),  // cut walnut
                    _ => (.0072f,.0072f,.54f,.006f)   // pressed leather
                };
                for(int y=bottom;y<bottom+size;y++)
                    for(int x=left;x<left+size;x++)
                    {
                        // Clamp to each swatch. No neighbouring material may bleed into its slopes.
                        int i=y*Atlas+x;
                        int p=Math.Clamp(y,bottom+4,bottom+size-5)*Atlas+Math.Clamp(x,left+4,left+size-5);
                        float Slope(int axis,int across)
                        {
                            float near=(2*(luma[p-axis]-luma[p+axis])+luma[p-axis+across]-luma[p+axis+across]
                                +luma[p-axis-across]-luma[p+axis-across])*.25f;
                            return near+.22f*(luma[p-3*axis]-luma[p+3*axis]);
                        }
                        float pit=(luma[p-4]+luma[p+4]+luma[p-4*Atlas]+luma[p+4*Atlas])*.25f-luma[p];
                        float r=rough+Mathf.Clamp(pit*pores,-.125f,.16f);
                        data[i]=new Color(.5f+Slope(1,Atlas)*u,.5f+Slope(Atlas,1)*v,r,1);
                    }
            });
            return data;
        }

        [MenuItem("ABPlayer/Bake lounge lighting")]
        public static void Bake()
        {
            const string folder="Assets/Resources/Lounge/";
            var root=new GameObject("Lounge bake");
            var scene=new LoungeSet { charts = new(), solids = new() };
            var image=new Texture2D(Atlas,Atlas,TextureFormat.RGBA32,false,true);
            try
            {
                scene.Build(root.transform);
                var buffer=new Color32[Atlas*Atlas];
                var visibility=new Color32[buffer.Length];
                Debug.Log($"Baking {scene.scanlines.Count} lounge scanlines, {scene.nextRow} rows");
                scene.BakeLighting(buffer,visibility);
                void Save(string file,Color32[] data)
                {
                    image.SetPixels32(data);
                    image.Apply();
                    File.WriteAllBytes(folder+file,image.EncodeToPNG());
                    AssetDatabase.ImportAsset(folder+file,ImportAssetOptions.ForceSynchronousImport);
                }
                Save("Light.png",buffer);
                Save("Visibility.png",visibility);
                if (!image.LoadImage(File.ReadAllBytes(folder+"Materials.jpg")) || image.width!=Atlas || image.height!=Atlas)
                    throw new InvalidDataException("Expected a 2048 square lounge material atlas");
                Save("SurfaceDetail.png",SurfaceData(image.GetPixels32()));
                foreach (var file in new[]{"Materials.jpg","Spines.jpg","Twilight.jpg","Covers.jpg","Light.png","Visibility.png","SurfaceDetail.png"})
                {
                    var importer=(TextureImporter)AssetImporter.GetAtPath(folder+file);
                    importer.sRGBTexture=file=="Covers.jpg";
                    importer.mipmapEnabled=file!="Light.png" && file!="Visibility.png";
                    importer.wrapMode=TextureWrapMode.Clamp;
                    importer.filterMode=FilterMode.Bilinear;
                    importer.anisoLevel=file is "Materials.jpg" or "SurfaceDetail.png" ? 4 : 1;
                    importer.isReadable=false;
                    importer.maxTextureSize=Atlas;
                    var android=importer.GetPlatformTextureSettings("Android");
                    android.overridden=true;
                    android.maxTextureSize=Atlas;
                    android.format=file is "Light.png" or "Visibility.png" ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6;
                    importer.SetPlatformTextureSettings(android);
                    importer.SaveAndReimport();
                }
                Debug.Log("Lounge lightmap and material atlases ready");
            }
            finally
            {
                foreach (var mesh in scene.owned) UnityEngine.Object.DestroyImmediate(mesh);
                foreach (var mat in scene.materials) UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(image);
            }
        }
    }
}
#endif
