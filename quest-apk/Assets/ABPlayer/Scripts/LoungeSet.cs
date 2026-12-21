using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ABPlayer
{
    // All furniture shares one material atlas. Separate submeshes for the skyline and gilt spines.
    internal sealed partial class LoungeSet : IDisposable
    {
        const int Atlas = 2048, Border = 3;
        const int Walnut = 0xbfaaa3, Oak = 0xfff6dc, Brass = 0xffd69c, Iron = 0x352a27;
        // UV0.z is shared with LoungeStudy.shader. UV1 is exclusively the existing bake layout.
        enum Finish { Wood=0, Enamel=1, Vinyl=2, Shade=3, Leather=4, Metal=5, Spine=6, View=7, Linen=8, Paper=9 }
        readonly List<Mesh> owned = new();
        readonly List<Material> materials = new();
        readonly List<Vector3> vertices = new();
        readonly List<Vector3> normals = new();
        readonly List<Color32> colors = new();
        readonly List<Vector3> uv = new();
        readonly List<Vector2> lightUV = new();
        readonly List<Vector4> panels = new();
        readonly List<int>[] indices = { new(), new(), new() };
        readonly System.Random rng = new(193);
        readonly Dictionary<int, Vector2Int> rows = new();
        int nextRow = 8;
        float density;
        Vector3 origin;
        internal Transform Platter, Shelf, Deck, Book;
        Transform fullShelf, singleShelf;
        readonly Dictionary<int, Transform> volumes = new();
        Transform displayed;
        static readonly Vector3 DeckPosition = new(.887f,-.354f,1.02f);
        static readonly Quaternion DeckAngle = Quaternion.Euler(43,36,0);
        static readonly Vector3 ArmElbow = new(.111f,-.027f,-.087f);
        static readonly Vector3 ArmHead = new(.059f,-.073f,-.081f);
        static readonly Vector3 LampPosition = new(-1.047f,0,1.275f);
        static readonly Vector3 LampLight = LampPosition+Vector3.up*.008f;
        static readonly Vector3 WindowLight = new(.35f,.93f,2.88f);
        internal void AlignLighting(Transform room)
        {
            var fromWorld = room.worldToLocalMatrix;
            foreach (var material in materials) material.SetMatrix("_RoomFromWorld", fromWorld);
        }
        internal void ShowFurniture(bool shelf, bool deck)
        {
            Shelf.gameObject.SetActive(shelf);
            Deck.gameObject.SetActive(deck);
            materials[0].SetVector("_Furniture", new Vector4(shelf ? 1 : 0,deck ? 1 : 0,0,0));
        }
        internal static float Column(int index,int count) => (index-(count-1)*.5f)*347;
        internal void SetRows(int visible)
        {
            bool single=visible<=4;
            materials[0].SetFloat("_CaseTop",single ? .235f : .565f);
            fullShelf.gameObject.SetActive(!single);
            singleShelf.gameObject.SetActive(single);
            if (displayed) displayed.gameObject.SetActive(false);
            if (visible==0) return;
            if (!volumes.TryGetValue(visible,out displayed))
            {
                // A single mesh behind the cover graphics. Only the number of occupied slots matters.
                density=0;
                origin=singleShelf.localPosition;
                for (int i=0;i<visible;i++)
                {
                    float x=Column(i%4,Math.Min(4,visible-i/4*4))*.001f;
                    float bottom=single || i>=4 ? -.3725f : -.0425f;
                    Box(x,bottom+.146f,-.032f,.314f,.292f,.058f,0xb5a188,Finish.Paper);
                    Box(x-.153f,bottom+.146f,-.033f,.012f,.292f,.061f,0x402924,Finish.Enamel);
                    Box(x,bottom+.009f,-.086f,.197f,.018f,.04f,0x966d50);
                    Box(x,bottom+.018f,-.086f,.196f,.002f,.04f,0xc89e66,Finish.Metal);
                }
                displayed=End(Shelf,"Book supports");
                volumes.Add(visible,displayed);
            }
            displayed.gameObject.SetActive(true);
        }
        internal Texture2D Covers { get; private set; }
        internal static Color Tint(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        float Random(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());

        // Same deterministic unwrap in the offline baker and the player, with gutters for filtering.
        void LightChart(Vector3 a, Vector3 b, Vector3 d, Vector3 normal)
        {
            if (density == 0)
            {
                for (int i = 0; i < 4; i++) lightUV.Add(Vector2.zero);
                return;
            }
            int w = Math.Max(2, Mathf.RoundToInt((b-a).magnitude * density));
            int h = Math.Max(2, Mathf.RoundToInt((d-a).magnitude * density));
            int band = (h + Border*2 + 7) & ~7;
            if (!rows.TryGetValue(band, out var pos) || pos.x + w + Border*2 > Atlas)
            {
                pos = new Vector2Int(0, nextRow);
                nextRow += band;
                if (nextRow > Atlas) throw new InvalidOperationException("Lounge lightmap is full");
            }
            rows[band] = pos + new Vector2Int(w+Border*2, 0);
            int x = pos.x + Border, y = pos.y + Border;
            Vector2 at = new Vector2(x+.5f, y+.5f) / Atlas;
            Vector2 u = Vector2.right*((w-1f)/Atlas), v = Vector2.up*((h-1f)/Atlas);
            lightUV.Add(at); lightUV.Add(at+u); lightUV.Add(at+u+v); lightUV.Add(at+v);
#if UNITY_EDITOR
            charts?.Add(new Chart(x, y, w, h, origin+a, b-a, d-a, normal));
#endif
        }

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int rgb, Finish type, Vector3 normal,
            int motif = 0, float gloss = 0, bool rotate = false)
        {
            int start = vertices.Count;
            Color color = Tint(rgb);
            color.a = gloss;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            for (int i = 0; i < 4; i++) { colors.Add(color); normals.Add(normal); }
            var tris = indices[type == Finish.Spine ? 1 : type == Finish.View ? 2 : 0];
            tris.Add(start); tris.Add(start+1); tris.Add(start+2);
            tris.Add(start); tris.Add(start+2); tris.Add(start+3);
            float w = (b-a).magnitude, h = (d-a).magnitude;
            panels.Add(new Vector4(0,0,w,h));
            panels.Add(new Vector4(1,0,w,h));
            panels.Add(new Vector4(1,1,w,h));
            panels.Add(new Vector4(0,1,w,h));
            if (rotate) (w,h) = (h,w);
            Vector2 size = new(.477f,.477f);
            Vector2 corner = type switch
            {
                Finish.Wood => new(.011f,.511f),
                Finish.Leather => new(.511f,.511f),
                Finish.Linen or Finish.Shade or Finish.Paper => new(.011f,.011f),
                _ => new(.511f,.011f)
            };
            if (type == Finish.Spine)
            {
                corner = new Vector2(motif%12 / 12f+.003f, motif<12 ? .506f : .006f);
                size = new Vector2(1f/12f-.006f,.488f);
            }
            else if (type is Finish.View or Finish.Vinyl)
            {
                corner = Vector2.zero;
                size = Vector2.one;
            }
            else if (type == Finish.Wood)
            {
                // Keep the grain at a consistent scale, with a different cut on each board.
                var span = new Vector2(Mathf.Clamp(w/.95f,.08f,1),Mathf.Clamp(h/.95f,.03f,1))*.477f;
                corner += (.477f*Vector2.one-span)*((start*37%167)/167f);
                size = span;
            }
            Vector3 Tex(float x, float y) => new(corner.x+x*size.x,corner.y+y*size.y,(int)type);
            uv.Add(Tex(0,0)); uv.Add(rotate ? Tex(0,1) : Tex(1,0));
            uv.Add(Tex(1,1)); uv.Add(rotate ? Tex(1,0) : Tex(0,1));
            LightChart(a,b,d,normal);
            if (type==Finish.Spine) RoundSpine(start,w,tris);
        }

        // Subdivide only the visible binding. Interpolate inside its original lightmap chart.
        void RoundSpine(int start, float width, List<int> tris)
        {
            int bottom=start, top=start+3;
            tris.RemoveRange(tris.Count-6,6);
            for (int k=0;k<=4;k++)
            {
                float t=k*.25f;
                int low=start, high=start+3;
                Vector3 n=new Vector3((2*t-1)*.56f,0,-1).normalized;
                if (k==4) { low=start+1; high=start+2; }
                else if (k>0)
                {
                    low=vertices.Count;
                    high=low+1;
                    AddPoint(start,start+1);
                    AddPoint(start+3,start+2);
                }
                normals[low]=normals[high]=n;
                if (k>0)
                {
                    tris.Add(bottom); tris.Add(low); tris.Add(high);
                    tris.Add(bottom); tris.Add(high); tris.Add(top);
                }
                bottom=low;
                top=high;
                void AddPoint(int left,int right)
                {
                    vertices.Add(Vector3.Lerp(vertices[left],vertices[right],t)+Vector3.back*(.56f*width*t*(1-t)));
                    colors.Add(colors[left]);
                    normals.Add(n);
                    uv.Add(Vector3.Lerp(uv[left],uv[right],t));
                    lightUV.Add(Vector2.Lerp(lightUV[left],lightUV[right],t));
                    panels.Add(Vector4.Lerp(panels[left],panels[right],t));
                }
            }
        }

        void Box(float x, float y, float z, float w, float h, float depth, int rgb,
            Finish type = Finish.Wood, int spine = -1, bool cast = true)
        {
            Vector3 p = new(x-w*.5f,y-h*.5f,z-depth*.5f);
            Vector3 u = Vector3.right*w, v = Vector3.up*h, d = Vector3.forward*depth;
            float gloss = type == Finish.Metal ? .8f : type == Finish.Wood ? .16f : .07f;
#if UNITY_EDITOR
            if (cast && density > 0) solids?.Add(new Bounds(origin+new Vector3(x,y,z),new Vector3(w,h,depth)));
#endif
            if (spine >= 0)
                Quad(p,p+u,p+u+v,p+v,0xffffff,Finish.Spine,Vector3.back,spine,.12f);
            else
                Quad(p,p+u,p+u+v,p+v,rgb,type,Vector3.back,0,gloss,h>w);
            Quad(p+d,p+d+u,p+d+u+v,p+d+v,rgb,type,Vector3.forward,0,gloss,h>w);
            Quad(p+v,p+u+v,p+u+v+d,p+v+d,rgb,type,Vector3.up,0,gloss,depth>w);
            Quad(p,p+u,p+u+d,p+d,rgb,type,Vector3.down,0,gloss,depth>w);
            Quad(p,p+v,p+v+d,p+d,rgb,type,Vector3.left,0,gloss,depth>h);
            Quad(p+u,p+u+v,p+u+v+d,p+u+d,rgb,type,Vector3.right,0,gloss,depth>h);
        }

        // Use one swatch for the entire circumference, including across profile transitions.
        void WrapQuad(int i,int count,float v0,float v1)
        {
            Vector3 start=uv[^4], span=uv[^2]-start;
            Vector3 At(int u,float v) => start+new Vector3(span.x*u/count,span.y*v,0);
            uv[^4]=At(i,v0); uv[^3]=At(i+1,v0);
            uv[^2]=At(i+1,v1); uv[^1]=At(i,v1);
        }

        // Turned profiles for lamp, spindle and machined knobs.
        void Lathe(Vector3 center, int rgb, Finish type, bool upright, params (float at, float radius)[] rings)
        {
            float radius=0, length=0;
            foreach (var ring in rings) radius=Mathf.Max(radius,ring.radius);
            float Step(int r) => new Vector2(rings[r].at-rings[r-1].at,rings[r].radius-rings[r-1].radius).magnitude;
            for (int r=1;r<rings.Length;r++) length+=Step(r);
            int count = radius<.012f ? 16 : radius<.05f ? 32 : 56;
            var rot = upright ? Quaternion.identity : Quaternion.Euler(-90,0,0);
            Vector3 At(int n, int r)
            {
                float angle = 2*Mathf.PI*n/count;
                return center+rot*new Vector3(Mathf.Cos(angle)*rings[r].radius,rings[r].at,Mathf.Sin(angle)*rings[r].radius);
            }
            float v=0;
            for (int r = 1; r<rings.Length; r++)
            {
                float next=v+Step(r)/length;
                // Profile normals also work at a pole and on sub-millimetre bevels.
                float height=rings[r].at-rings[r-1].at, taper=rings[r-1].radius-rings[r].radius;
                Vector3 Normal(int n)
                {
                    float angle=2*Mathf.PI*n/count;
                    return rot*new Vector3(height*Mathf.Cos(angle),taper,height*Mathf.Sin(angle)).normalized;
                }
                for (int i = 0; i<count; i++)
                {
                    var a = At(i,r-1); var b = At(i+1,r-1);
                    var c = At(i+1,r); var d = At(i,r);
                    Quad(a,b,c,d,rgb,type,Normal(i),0,type==Finish.Metal ? .94f : .11f);
                    WrapQuad(i,count,v,next);
                    normals[^3]=normals[^2]=Normal(i+1);
                }
                v=next;
            }
        }

        void Tonearm()
        {
            // The stylus sits on the lead-in groove. Only the platter rotates under it.
            Vector3 pivot=new(.14f,.118f,-.084f);
            Vector3 elbow=ArmElbow, head=ArmHead;
            Vector3 stylus=new(.047f,-.083f,-.060f);
            void Tube(Vector3 a,Vector3 b,float radius,int rgb)
            {
                int first=vertices.Count;
                Lathe(Vector3.zero,rgb,Finish.Metal,true,(0,radius),((b-a).magnitude,radius));
                var rot=Quaternion.FromToRotation(Vector3.up,b-a);
                for (int i=first;i<vertices.Count;i++)
                {
                    vertices[i]=a+rot*vertices[i];
                    normals[i]=rot*normals[i];
                }
            }
            Lathe(new(.14f,.118f,0),Iron,Finish.Metal,false,
                (.041f,.039f),(.048f,.039f),(.055f,.032f),(.075f,.032f),(.079f,0));
            Lathe(new(.14f,.118f,0),Brass,Finish.Metal,false,
                (.075f,.019f),(.094f,.019f),(.096f,.014f),(.096f,0));
            Tube(pivot,elbow,.0054f,Brass);
            Tube(elbow,head,.0054f,Brass);
            Tube(pivot,pivot+new Vector3(.008f,.041f,0),.012f,0xb7a28b);
            Tube(elbow,elbow+(head-elbow)*.19f,.0062f,0xac8662);
            int start=vertices.Count;
            Box(0,0,0,.034f,.046f,.01f,0xb79667,Finish.Metal);
            Box(0,0,.010f,.025f,.034f,.014f,Iron,Finish.Enamel);
            Box(.018f,-.018f,-.006f,.029f,.003f,.006f,Brass,Finish.Metal);
            for (int i=-1;i<=1;i+=2)
                Lathe(new(.009f*i,0,0),Iron,Finish.Metal,false,(.005f,.0027f),(.006f,.0027f),(.006f,0));
            var angle=Quaternion.Euler(0,0,-49);
            for(int i=start;i<vertices.Count;i++)
            {
                vertices[i]=head+angle*vertices[i];
                normals[i]=angle*normals[i];
            }
            Tube(head+new Vector3(-.01f,-.009f,.016f),stylus,.0012f,0xb5a18c);
            Lathe(new(-.188f,-.137f,0),Brass,Finish.Metal,false,
                (.041f,.016f),(.049f,.016f),(.055f,.0135f),(.056f,0));
        }

        Transform End(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = origin;
            var mesh = new Mesh { name = name, indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,uv);
            mesh.SetUVs(1,lightUV);
            mesh.SetUVs(2,panels);
            mesh.subMeshCount = indices[2].Count>0 ? 3 : indices[1].Count>0 ? 2 : 1;
            for (int i=0;i<mesh.subMeshCount;i++) mesh.SetTriangles(indices[i],i);
            // Tangents follow the final grain direction, including rotated cuts, curved spines and turnings.
            mesh.RecalculateTangents();
            mesh.UploadMeshData(true);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials.GetRange(0,mesh.subMeshCount).ToArray();
            renderer.receiveShadows = false;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            owned.Add(mesh);
            vertices.Clear(); colors.Clear(); normals.Clear(); uv.Clear(); lightUV.Clear(); panels.Clear();
            foreach (var list in indices) list.Clear();
            origin = Vector3.zero;
            return go.transform;
        }

        void Books(float x, float z, float width)
        {
            density = 47;
            Box(x,.24f,z+.22f,width,2.92f,.07f,0x725557);
            for (int i = 0; i < 7; i++)
            {
                float y = -1.08f + i*.407f;
                Box(x,y,z,width,.044f,.46f,Walnut);
                Box(x,y-.008f,z-.233f,width,.008f,.008f,Brass,Finish.Metal);
                Box(x,y+.016f,z-.23f,width,.009f,.018f,Oak);
                float edge = x-width*.5f+.066f;
                for (float p=edge; p < x+width*.5f-.134f;)
                {
                    if (i%3 == (x<0 ? 1 : 2) && p-edge<.01f)
                    {
                        for (int j=0;j<4;j++)
                        {
                            float off = Random(-.02f,.02f);
                            Box(p+.145f+off,y+.05f+j*.056f,z,.268f,.052f,.278f,0xb29981,Finish.Paper);
                            Box(p+.145f+off,y+.076f+j*.056f,z,.276f,.008f,.29f,Walnut);
                        }
                        p+=.315f;
                    }
                    float w=Random(.036f,.071f), h=Random(.236f,.36f), fb=Random(-.056f,.004f);
                    int motif=rng.Next(24);
                    Box(p+w*.5f,y+.022f+h*.5f,z+fb,w,h,.28f,0xb6a58f,Finish.Paper,motif);
                    p+=w+.0025f;
                }
            }
            foreach (int s in new[]{-1,1})
            {
                Box(x+s*(width-.05f)*.5f,.26f,z,.055f,2.92f,.47f,Walnut);
                Box(x+s*(width-.05f)*.5f,.26f,z-.248f,.075f,2.96f,.039f,Oak);
                Box(x+s*(width-.05f)*.5f,.26f,z-.269f,.023f,2.96f,.011f,Walnut);
            }
            Box(x,1.72f,z,width+.07f,.1f,.55f,Oak);
            Box(x,1.79f,z,width+.115f,.035f,.618f,Walnut);
        }

        void Room()
        {
            density = 24;
            Box(0,.32f,-2.6f,6,3.5f,.1f,0x555b58,Finish.Linen);
            Box(0,-.99f,3.18f,6,.81f,.1f,0x353f45,Finish.Linen);
            Box(0,1.97f,.3f,6,.12f,6,0xb9a298);
            for (int i=-14;i<=14;i++)
                Box(i*.21f,-1.27f,.27f,.208f,.08f,5.95f,i%2==0 ? Walnut : 0xaf9894);
            Box(0,-1.218f,0,3.6f,.02f,3.4f,0x863f39,Finish.Linen);
            Box(0,-1.205f,0,3.49f,.01f,3.27f,0xb59161,Finish.Linen);
            Box(0,-1.195f,0,3.41f,.01f,3.19f,0x5a2c30,Finish.Linen);
            for (int i=-2;i<=2;i++)
            {
                Box(i*.724f,.55f,3f,.041f,2.75f,.115f,Iron);
                Box(i*.724f,.55f,2.94f,.014f,2.75f,.014f,Walnut);
                Box(0,1.85f,i*1.14f,5.9f,.135f,.105f,Walnut);
                Box(i*1.19f,.33f,-2.51f,.13f,3.45f,.15f,Walnut);
            }
            Box(0,1.84f,3f,6,.12f,.15f,Walnut);
            Box(0,.36f,3f,3,.035f,.084f,Iron);
            Box(0,-.54f,2.94f,3,.085f,.41f,Oak);
            foreach (int s in new[]{-1,1})
            {
                Box(2.94f*s,.32f,.25f,.14f,3.46f,6f,0x475559,Finish.Linen);
                Box(2.2f*s,.32f,3.21f,1.5f,3.46f,.12f,Walnut);
                Box(s*2.81f,-.75f,.23f,.185f,.98f,5.8f,Walnut);
                Box(s*2.79f,-.245f,.23f,.24f,.05f,5.8f,Oak);
                for (int i=-2;i<=2;i++) Box(s*2.83f,.34f,i*1.16f,.18f,3.38f,.108f,Walnut);
                Box(s*1.08f,-.92f,1.25f,.115f,.72f,.67f,Walnut);
                density = 24;
            }
            Box(0,-.75f,-2.46f,5.85f,.98f,.185f,Walnut);
            Box(0,-.245f,-2.46f,5.85f,.05f,.24f,Oak);
            Books(-2.15f,2.67f,1.42f);
            Books(2.15f,2.67f,1.42f);
            // Set the landscape beyond the real mullions so stereo motion separates the two.
            density = 0;
            Quad(new(-12.9f,-5.6f,24),new(15.1f,-5.6f,24),new(15.1f,14.5f,24),new(-12.9f,14.5f,24),
                0xeef3ff,Finish.View,Vector3.back);
        }

        void Desk()
        {
            density = 70;
            Box(0,-.605f,1.26f,2.59f,.095f,1.25f,Walnut);
            density = 190;
            Box(0,-.553f,1.26f,2.62f,.032f,1.27f,0xcfbda8);
            Box(0,-.531f,1.06f,1.34f,.014f,.80f,0xfff6ef,Finish.Leather);
            density = 0;
            for (int s=-1;s<=1;s+=2)
            {
                Box(s*.649f,-.5235f,1.06f,.002f,.001f,.76f,Brass,Finish.Metal);
                Box(0,-.5235f,1.06f+s*.38f,1.3f,.001f,.002f,Brass,Finish.Metal);
            }
            density = 78;
            for (int i=0;i<3;i++)
            {
                int cover = i==0 ? 0x73372f : i==1 ? 0x203c40 : 0x754d34;
                float y=-.505f+.064f*i, x=-.976f+.016f*i;
                Box(x,y,1.64f,.268f,.047f,.302f,0xdfc295,Finish.Paper);
                Box(x-.132f,y,1.64f,.018f,.061f,.315f,cover,Finish.Enamel);
                for (int j=-1;j<=1;j+=2)
                    Box(x,y+j*.0275f,1.64f,.284f,.009f,.318f,cover,Finish.Enamel);
            }
            density = 0;
            Vector3 lamp = LampPosition;
#if UNITY_EDITOR
            if (solids!=null)
                for (int i=-12; i<=12; i++)
                {
                    float x=i*.01f;
                    float length=2*Mathf.Sqrt(.125f*.125f-x*x);
                    solids.Add(new Bounds(lamp+new Vector3(x,-.518f,0),new Vector3(.01f,.04f,length)));
                }
            solids?.Add(new Bounds(lamp+Vector3.down*.252f,new Vector3(.024f,.47f,.024f)));
#endif
            Lathe(lamp,Brass,Finish.Metal,true,(-.537f,.117f),(-.518f,.126f),(-.512f,.122f),
                (-.512f,.105f),(-.504f,.103f),(-.484f,.06f),(-.469f,.031f),(-.449f,.024f),
                (-.443f,.032f),(-.436f,.031f),(-.433f,.014f),(-.17f,.014f),(-.169f,.025f),
                (-.16f,.025f),(-.154f,.015f),(-.116f,.032f),(-.075f,.032f),(-.073f,.014f),(.194f,.009f),(.203f,0));
            Lathe(lamp+new Vector3(.09f,0,-.042f),Brass,Finish.Metal,true,
                (-.207f,0),(-.2f,.008f),(-.194f,.007f),(-.19f,.002f),(.02f,.002f));
            const int folds=112;
            for (int i=0;i<folds;i++)
            {
                Vector3 At(int n,float h,float radius)
                {
                    float r=radius+(n%2)*.007f;
                    return lamp+new Vector3(r*Mathf.Cos(n*2*Mathf.PI/folds),h,r*Mathf.Sin(n*2*Mathf.PI/folds));
                }
                var a=At(i,-.07f,.199f); var b=At(i+1,-.07f,.199f);
                var c=At(i+1,.18f,.125f); var d=At(i,.18f,.125f);
                Quad(a,b,c,d,i%2==0 ? 0xffdfae : 0xf3ba84,Finish.Shade,Vector3.Cross(d-a,b-a).normalized);
                WrapQuad(i,folds,0,1);
            }
            Lathe(lamp,Brass,Finish.Metal,true,(-.077f,.207f),(-.066f,.207f));
            Lathe(lamp,Brass,Finish.Metal,true,(.175f,.134f),(.184f,.134f));
        }

        Transform Case(bool single)
        {
            float shift = single ? .33f : 0;
            origin = new Vector3(0,.024f,1.55f);
            density = 86;
            Box(0,-shift*.5f,.087f,1.48f,1.04f-shift,.065f,0x98857f);
            Box(0,.402f-shift,.046f,1.44f,.209f,.012f,0xd5af8c,Finish.Leather);
            for (int i=single ? 1 : 0;i<3;i++)
            {
                Box(0,.272f-i*.33f,-.02f,1.51f,.031f,.19f,Walnut);
                Box(0,.276f-i*.33f,-.117f,1.47f,.005f,.01f,Brass,Finish.Metal);
            }
            foreach (int s in new[]{-1,1})
            {
                Box(.737f*s,-shift*.5f,0,.036f,1.04f-shift,.18f,Walnut);
                Box(.737f*s,-shift*.5f,-.094f,.044f,1.034f-shift,.015f,Oak);
            }
            Box(0,.522f-shift,0,1.555f,.024f,.224f,Walnut);
            Box(0,.537f-shift,0,1.57f,.008f,.238f,Oak);
            density=0;
            // Finished panel and key caps sit behind the existing canvas, which owns the hit targets.
            Box(0,.443f-shift,0,1.425f,.114f,.088f,0xb3917d);
            Box(0,-.451f,0,1.425f,.094f,.088f,0x755747);
            void Keycap(float x,float y,float w)
            {
                Box(x,y,-.049f,w+.006f,.073f,.012f,0x291b15,Finish.Enamel);
                Box(x,y,-.058f,w,.066f,.01f,0xdab391);
            }
            Keycap(-.626f,.443f-shift,.142f);
            Keycap(-.464f,.443f-shift,.148f);
            Keycap(-.300f,.443f-shift,.148f);
            Keycap(.412f,.443f-shift,.150f);
            Keycap(.603f,.443f-shift,.184f);
            Keycap(-.292f,-.451f,.148f);
            Keycap(.292f,-.451f,.148f);
            foreach (int s in new[]{-1,1})
            {
                Box(s*.737f,-.539f,0,.063f,.044f,.228f,0x806249);
                Box(s*.737f,-.521f,0,.071f,.008f,.233f,0xae8357,Finish.Metal);
                float x=s*.737f;
                // Chamfered inside edge catches a thin highlight on the uprights.
                Quad(new(x,-.514f,-.102f),new(x-.02f*s,-.514f,-.105f),
                    new(x-.02f*s,.51f-shift,-.105f),new(x,.51f-shift,-.102f),
                    0x77574d,Finish.Wood,new Vector3(-.37f*s,0,-.93f),0,.24f,true);
            }
            return End(Shelf,single ? "Display ledge" : "Double ledge");
        }

        internal void Build(Transform parent)
        {
            var shader = Resources.Load<Shader>("Shaders/LoungeStudy");
            var light = Resources.Load<Texture2D>("Lounge/Light");
            var visibility = Resources.Load<Texture2D>("Lounge/Visibility");
            var detail = Resources.Load<Texture2D>("Lounge/SurfaceDetail");
            var dusk = Resources.Load<Texture2D>("Lounge/Twilight");
            var probe = Resources.Load<Texture2D>("Lounge/StudyProbe");
            foreach (var name in new[]{"Materials","Spines","Twilight"})
            {
                var mat = new Material(shader);
                mat.SetTexture("_Surface",Resources.Load<Texture2D>("Lounge/"+name));
                mat.SetTexture("_Bake",light);
                mat.SetTexture("_Visibility",visibility);
                mat.SetTexture("_Detail",detail);
                mat.SetTexture("_Dusk",dusk);
                mat.SetTexture("_StudyProbe",probe);
                mat.SetVector("_StudyLamp",LampLight);
                mat.SetVector("_StudyWindow",WindowLight);
                mat.SetVector("_ArmHead",DeckPosition+DeckAngle*ArmHead);
                mat.SetVector("_ArmElbow",DeckPosition+DeckAngle*ArmElbow);
                materials.Add(mat);
            }
            AlignLighting(parent);
            Covers = Resources.Load<Texture2D>("Lounge/Covers");
            Room();
            Desk();
            End(parent,"Walnut study");

            Shelf = new GameObject("Bookcase").transform;
            Shelf.SetParent(parent,false);
#if UNITY_EDITOR
            int fixedCount = solids?.Count ?? 0;
            FinishBakeGroup();
#endif
            fullShelf = Case(false);
#if UNITY_EDITOR
            FinishBakeGroup();
            solids?.RemoveRange(fixedCount,solids.Count-fixedCount);
#endif
            singleShelf = Case(true);
#if UNITY_EDITOR
            FinishBakeGroup();
#endif
            singleShelf.gameObject.SetActive(false);
            density = 0;
            Box(0,0,.015f,.47f,.39f,.078f,Walnut);
            Box(0,0,-.031f,.446f,.366f,.02f,0x242223,Finish.Enamel);
            foreach (int s in new[]{-1,1})
            {
                Box(0,.182f*s,-.041f,.44f,.002f,.002f,0x997558,Finish.Metal);
                Box(.22f*s,0,-.041f,.002f,.364f,.002f,0x997558,Finish.Metal);
                foreach (int t in new[]{-1,1})
                {
                    var screw=new Vector3(.206f*s,.167f*t,-.041f);
                    Lathe(screw,0xb5a18c,Finish.Metal,false,(0,.0054f),(.002f,.0048f),(.002f,0));
                    Box(screw.x,screw.y,-.0434f,.006f,.001f,.0005f,Iron,Finish.Enamel);
                }
            }
            Tonearm();
            Lathe(new(.15f,-.129f,0),Brass,Finish.Metal,false,(.041f,.02f),(.066f,.02f),(.069f,.017f),(.069f,0));
            Lathe(new(-.052f,0,0),0xc4af95,Finish.Metal,false,(.041f,.162f),(.056f,.162f),(.057f,.158f),(.057f,0));
            Deck=End(parent,"Turntable");
            Deck.localPosition=DeckPosition;
            Deck.localRotation=DeckAngle;
            Quad(new(-.154f,-.154f,0),new(.154f,-.154f,0),new(.154f,.154f,0),new(-.154f,.154f,0),
                0xffffff,Finish.Vinyl,Vector3.back);
            Lathe(Vector3.zero,Brass,Finish.Metal,false,(0,.006f),(.014f,.006f),(.015f,0));
            Platter=End(Deck,"Vinyl");
            Platter.localPosition=new Vector3(-.052f,0,-.059f);
            Box(0,0,.042f,1.32f,.918f,.028f,0x75342d,Finish.Enamel);
            for (int s=-1;s<=1;s+=2)
            {
                Box(.324f*s,0,.02f,.636f,.893f,.036f,0xfffaef,Finish.Linen);
                for (int i=1;i<5;i++) Box(.324f*s,0,.020f+.004f*i,.637f,.893f,.001f,0xb8a78a,Finish.Linen);
            }
            Box(0,0,.002f,.01f,.89f,.004f,0x745b44,Finish.Enamel);
            Box(.646f,-.379f,-.002f,.021f,.103f,.004f,0xa13c32,Finish.Enamel);
            Book=End(parent,"Linen bound volume");
            Book.gameObject.SetActive(false);
        }

        public void Dispose()
        {
            foreach (var mesh in owned) UnityEngine.Object.Destroy(mesh);
            foreach (var mat in materials) UnityEngine.Object.Destroy(mat);
            owned.Clear();
            materials.Clear();
        }
    }
}
