using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEditor.AssetImporters;
using UnityEngine;
using static UnityEngine.Mathf;

namespace ABPlayer.Editor
{
    [ScriptedImporter(2,"abink")]
    public sealed class InkFrameImporter : ScriptedImporter
    {
        [Serializable] sealed class Page { public float[][] panels = null; }
        public override void OnImportAsset(AssetImportContext ctx)
        {
            var data = JsonConvert.DeserializeObject<Page>(File.ReadAllText(ctx.assetPath));
            var mesh = new InkDrawing().Draw(data.panels);
            ctx.AddObjectToAsset("InkFrame",mesh);
            ctx.SetMainObject(mesh);
        }
    }

    // All page coordinates are in metres, relative to the middle of the film.
    // The four distances at each corner are interpolated to obtain true-width
    // pen strokes even on trapezoids. There is no atlas or screen-space noise.
    sealed class InkDrawing
    {
        // Panel art codes, matching the branches of Art() in InkFrame.shader
        // and the last value of each panel in InkFrame.abink.
        const float Dots=0, Focus=1, Speed=2, Urchin=3, Burst=4, Wires=5, Skyline=6, Clouds=7, Hatch=8, Sand=9;
        readonly List<Vector3> position = new();
        readonly List<Vector4> edges = new(), ink = new();
        readonly List<int> paper = new(), marks = new();
        readonly System.Random rng = new(1703);
        float Next() => (float)rng.NextDouble();
        Vector4 stroke;

        void Vertex(Vector3 v,Vector4 distances)
        {
            position.Add(v + Vector3.up*InkFrame.Centre.y);
            edges.Add(distances);
            ink.Add(stroke);
        }

        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,bool effect=false)
        {
            float Distance(Vector3 p,Vector3 u,Vector3 v) =>
                Vector3.Cross(v-u,p-u).magnitude / (u-v).magnitude;
            int n = position.Count;
            Vertex(a,new Vector4(0,Distance(a,b,c),Distance(a,c,d),0));
            Vertex(b,new Vector4(0,0,Distance(b,c,d),Distance(b,d,a)));
            Vertex(c,new Vector4(Distance(c,a,b),0,0,Distance(c,d,a)));
            Vertex(d,new Vector4(Distance(d,a,b),Distance(d,b,c),0,0));
            var indices = effect ? marks : paper;
            indices.Add(n); indices.Add(n+2); indices.Add(n+1);
            indices.Add(n); indices.Add(n+3); indices.Add(n+2);
        }

        void Panel(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float style,float value=1)
        {
            stroke = new Vector4(0,style,Next(),value);
            Quad(a,b,c,d);
        }

        public Mesh Draw(float[][] plans)
        {
            // Split the page at the gutter and hinge the large outer leaves
            // inward. The central aperture stays exactly planar.
            foreach (var p in plans)
            {
                Vector3 Fold(int i) => new(p[i],p[i+1],4.24f-.37f*Max(0,Abs(p[i])-2.84f));
                Panel(Fold(0),Fold(2),Fold(4),Fold(6),p[8]);
            }
            float w=2.84f,h=1.655f;
            stroke = new Vector4(1,0,0,1);
            Quad(new(-w,-h,4.11f),new(w,-h,4.11f),new(w,h,4.11f),new(-w,h,4.11f));

            // Close the folded page at all seams, including above and below.
            // The caps run a little past the side walls to avoid light leaks.
            stroke = new Vector4(2,0,0,0);
            Quad(new(-3,-2,4.25f),new(3,-2,4.25f),new(3,2,4.25f),new(-3,2,4.25f));
            for(int side=-1;side<=1;side+=2)
            {
                Vector3 Corner(float z,float h) => new(side*(5.85f+.07f*(z-3.1263f)), h,z);
                float cut=side>0 ? 1.65f : -1.62f;
                Panel(Corner(3.1263f,-3.5f),Corner(-3,-3.5f),Corner(-3,.39f*side),Corner(3.1263f,cut),Hatch,.62f);
                Panel(Corner(3.1263f,cut),Corner(-3,.39f*side),Corner(-3,3.5f),Corner(3.1263f,3.5f),side>0 ? Clouds : Speed,.62f);
                Panel(Corner(-3,-3.5f),new(2.3f*side,-3.5f,-5.1f),new(2.3f*side,3.5f,-5.1f),Corner(-3,3.5f),Speed,.50f);
                float plane = 3.5f*side;
                Panel(new(-6,plane,4.5f),new(1.05f*side,plane,4.5f),
                    new(-1.35f*side,plane,-5.35f),new(-6,plane,-5.35f),Sand,.45f);
                Panel(new(1.05f*side,plane,4.5f),new(6,plane,4.5f),
                    new(6,plane,-5.35f),new(-1.35f*side,plane,-5.35f),Dots,.4f);
            }
            Panel(new(2.3f,-3.5f,-5.1f),new(-2.3f,-3.5f,-5.1f),new(-2.3f,-.52f,-5.1f),new(2.3f,.62f,-5.1f),Skyline,.56f);
            Panel(new(2.3f,.62f,-5.1f),new(-2.3f,-.52f,-5.1f),new(-2.3f,3.5f,-5.1f),new(2.3f,3.5f,-5.1f),Focus,.56f);
            Emphasis();
            Lettering();
            var mesh = new Mesh { name="InkFrame" };
            mesh.SetVertices(position);
            mesh.SetUVs(0,edges);
            mesh.SetUVs(1,ink);
            mesh.subMeshCount=2;
            mesh.SetTriangles(paper,0);
            mesh.SetTriangles(marks,1);
            mesh.RecalculateBounds();
            return mesh;
        }

        void Emphasis()
        {
            // Focus lines converge on the film from every side. Each starts
            // outside the guarded aperture; scaling about the seated eye keeps
            // its outline but moves it in front of the folded leaves.
            Vector3 Project(Vector3 p) => (p + Vector3.up*.53f)*.81f-Vector3.up*.53f;
            const int count = 360;
            for(int i=0;i<count;i++)
            {
                float t=(i+.8f*Next())*2*PI/count;
                var u=new Vector3(Cos(t),Sin(t),0);
                var v=new Vector3(-u.y,u.x,0);
                float inner=Min(2.97f/Max(1e-3f,Abs(u.x)),1.77f/Max(1e-3f,Abs(u.y)));
                bool key=Next()<.2f;
                float start=inner+.04f+.45f*Next()*Next();
                float reach=key ? .95f+1.1f*Next() : .3f+.85f*Next();
                // Stop short of the side walls, the ceiling and the floor.
                float limit=Min(6.3f/Max(1e-3f,Abs(u.x)),(u.y>0 ? 4f : 3.85f)/Max(1e-3f,Abs(u.y)));
                reach=Min(reach,limit-start);
                float end=key ? .015f+.008f*Next() : .0045f+.0055f*Next();
                float grey=key ? .22f : .10f+.06f*Next();
                if(reach<.12f) continue;
                var a=u*start+Vector3.forward*4.01f;
                var b=a+u*reach;
                stroke=new Vector4(5,0,0,grey);
                Quad(Project(a+v*.0015f),Project(b+v*end),Project(b-v*end),Project(a-v*.0015f),true);
            }
        }

        // Custom angular katakana as flat, tapered nibs (no system CJK font).
        // Each outline is the same nib grown and set back along the glyph
        // normal, so the depth test keeps every face above every outline.
        static readonly float[][] Don =
        {
            new[]{-.77f,.46f,-.81f,-.53f,.119f,.077f},
            new[]{-.75f,.18f,-.18f,-.19f,.052f,.13f},
            new[]{-.06f,.27f,.21f,.072f,.056f,.121f},
            new[]{-.07f,-.38f,.43f,-.20f,.124f,.075f},
            new[]{.38f,-.24f,.84f,.29f,.094f,.018f},
            new[]{-.52f,.53f,-.37f,.30f,.061f,.027f},
            new[]{-.35f,.58f,-.21f,.38f,.053f,.022f},
        };
        static readonly float[][] Go =
        {
            new[]{-.45f,.23f,.41f,.295f,.093f,.070f},
            new[]{.32f,.3f,.27f,-.45f,.099f,.082f},
            new[]{-.47f,-.40f,.32f,-.33f,.092f,.076f},
            new[]{.02f,.59f,.16f,.38f,.047f,.025f},
            new[]{.21f,.63f,.33f,.43f,.052f,.021f},
        };

        void Lettering()
        {
            // Layers run outermost first: growth in glyph units, set-back in
            // metres, face grey. Yaw turns each word towards the seat.
            void Word(Vector3 centre,float size,float yaw,float roll,int kind,(float grow,float back,float grey)[] layers)
            {
                var turn=Quaternion.Euler(0,yaw,roll);
                foreach (var (grow,back,grey) in layers)
                {
                    stroke=new Vector4(kind,centre.x,centre.y,grey);
                    foreach (var n in kind==3 ? Don : Go)
                    {
                        var along=new Vector2(n[2]-n[0],n[3]-n[1]).normalized;
                        var side=new Vector2(-along.y,along.x);
                        var s=new Vector2(n[0],n[1])-along*grow;
                        var e=new Vector2(n[2],n[3])+along*grow;
                        float a=n[4]+grow, b=n[5]+grow;
                        Vector3 Map(Vector2 p) => centre+turn*new Vector3((p.x+.17f*p.y)*size,p.y*size,back);
                        Quad(Map(s+side*a),Map(e+side*b),Map(e-side*b),Map(s-side*a),true);
                    }
                }
            }
            // ドン: pale face, black keyline, pale halo.
            Word(new Vector3(3.55f,1.30f,3.40f),.80f,24,-9,3,
                new[]{(.085f,.03f,.26f),(.05f,.015f,0f),(0f,0f,.52f)});
            // ゴゴゴ columns: black faces with a pale keyline.
            var rumble=new[]{(.075f,.012f,.32f),(0f,0f,0f)};
            for(int i=0;i<6;i++)
                Word(new Vector3(-3.50f-.05f*i,-.35f-.48f*i,3.42f+.05f*i),.34f+.02f*i,-22,7,4,rumble);
            for(int i=0;i<5;i++)
                Word(new Vector3(3.62f+.05f*i,-.95f-.48f*i,3.45f+.05f*i),.34f+.02f*i,22,-6,4,rumble);
        }
    }
}
