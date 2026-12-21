using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor.AssetImporters;
using UnityEngine;
using static UnityEngine.Mathf;

namespace ABPlayer.Editor
{
    [ScriptedImporter(1,"abroof")]
    public sealed class LastBellImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext context)
        {
            var plan = JsonUtility.FromJson<LastBellMesh.Plan>(File.ReadAllText(context.assetPath));
            Mesh mesh = new LastBellMesh().Build(plan);
            context.AddObjectToAsset("LastBell",mesh);
            context.SetMainObject(mesh);
        }
    }

    // One static mesh. Motion coordinates live in UV1, including the cloth
    // centreline and the angular trajectories of the comet and its fragments.
    sealed partial class LastBellMesh
    {
        [Serializable] public sealed class Plan { public int seed, side, front, back; public float tile; }
        public static readonly string[] Batches = {"School", "Bay", "Fence", "Timer", "Ice", "Trails"};
        readonly List<Vector3> points = new(), normals = new();
        readonly List<Vector4> tangents = new(), cues = new();
        readonly List<Vector2> uvs = new();
        readonly List<Color32> colors = new();
        readonly List<int>[] indices = new List<int>[Batches.Length];
        static readonly Vector3 X = Vector3.right, Y = Vector3.up, Z = Vector3.forward;
        const int Concrete=0, Plaster=1, Paint=2, Oak=3, Solid=4, Lamp=5, Cloth=6, Page=7, Loose=8, Deck=9;
        static readonly Color32 Steel = C(0x425361), Edge = C(0x97b3bc), Black = C(0x111726), White = C(0xffffff);
        static Color32 C(int c) => new((byte)(c>>16),(byte)(c>>8),(byte)c,255);
        System.Random rng;
        float Rand(float min, float max) => Lerp(min,max,(float)rng.NextDouble());

        public Mesh Build(Plan plan)
        {
            for (int i=0;i<indices.Length;i++) indices[i]=new List<int>();
            rng = new System.Random(plan.seed);
            Roof(plan);
            Stage();
            Stairwell();
            Furniture();
            Horizon();
            Comet();
            var mesh = new Mesh { name = "LastBell" };
            if (points.Count>=65536) throw new InvalidDataException("Rooftop exceeds the 16-bit index budget");
            mesh.SetVertices(points);
            mesh.SetNormals(normals);
            mesh.SetTangents(tangents);
            mesh.SetColors(colors);
            mesh.SetUVs(0,uvs);
            mesh.SetUVs(1,cues);
            mesh.subMeshCount=indices.Length;
            for (int i=0;i<indices.Length;i++) mesh.SetTriangles(indices[i],i,false);
            mesh.bounds = new Bounds(Vector3.up*1.25f,Vector3.one*204);
            return mesh;
        }

        void Vertex(Vector3 p,Vector3 n,Vector3 right,Vector2 uv,Color32 color,Vector4 cue)
        {
            points.Add(p); normals.Add(n); tangents.Add(new Vector4(right.x,right.y,right.z,-1));
            colors.Add(color); uvs.Add(uv); cues.Add(cue);
        }

        void Pair(int style, int a, int b, int c, int d)
        {
            var t=indices[style];
            t.Add(a); t.Add(c); t.Add(b);
            t.Add(a); t.Add(d); t.Add(c);
        }

        void Face(Vector3 p, Vector3 u, Vector3 v, Color32 col, int kind=Solid,
            int style=0, float param=0, float from=0, float to=1)
        {
            int k=points.Count;
            Vector3 normal = Vector3.Cross(v,u).normalized, tangent=u.normalized;
            Vector4 cue=new(kind,param,0,0);
            Vector3 lo=p-(u+v)*.5f;
            Vertex(lo,normal,tangent,new Vector2(from,0),col,cue);
            Vertex(lo+u,normal,tangent,new Vector2(to,0),col,cue);
            Vertex(lo+u+v,normal,tangent,new Vector2(to,1),col,cue);
            Vertex(lo+v,normal,tangent,new Vector2(from,1),col,cue);
            Pair(style,k,k+1,k+2,k+3);
        }

        void Box(Vector3 p,Vector3 u,Vector3 v,Vector3 w,Color32 col,int kind=Solid)
        {
            Face(p-w*.5f,u,v,col,kind);
            Face(p+w*.5f,-u,v,col,kind);
            Face(p+u*.5f,w,v,col,kind);
            Face(p-u*.5f,-w,v,col,kind);
            Face(p+v*.5f,u,w,col,kind);
            Face(p-v*.5f,u,-w,col,kind);
        }
        void Box(float x,float y,float z,float w,float h,float d,Color32 col,int kind=Solid) =>
            Box(new Vector3(x,y,z),X*w,Y*h,Z*d,col,kind);

        void Beam(Vector3 a,Vector3 b,float width,Color32 col)
        {
            Vector3 v=b-a;
            Vector3 u=Vector3.Cross(v,Abs(v.normalized.z)>.94f ? Y:Z).normalized;
            Box((a+b)*.5f,u*width,v,Vector3.Cross(u,v).normalized*width,col);
        }

        void Roof(Plan plan)
        {
            float dx=plan.side*plan.tile,dz=plan.front*plan.tile,dn=plan.back*plan.tile;
            Face(new Vector3(0,-.006f,(dz-dn)*.5f),X*dx*2,Z*(dz+dn),C(0x383947));
            for (int x=-plan.side;x<plan.side;x++)
                for (int z=-plan.back;z<plan.front;z++)
                {
                    var c = Color.Lerp(C(0xc9c5d9),C(0xf5ecff),Rand(0,1));
                    Vector3 u=Quaternion.Euler(0,90*rng.Next(4),0)*X;
                    Face(new Vector3(x+.5f,0,z+.5f)*plan.tile, u*(plan.tile-.009f),
                        Vector3.Cross(u,Y)*(plan.tile-.009f), c,Deck);
                }
            void Rail(Vector3 a,Vector3 b,bool fence)
            {
                var u=b-a;
                Vector3 right=u.normalized;
                Vector3 outwards=Vector3.Cross(right,Y);
                int count=CeilToInt(u.magnitude/1.9f);
                for (int i=0;i<count;i++)
                {
                    Vector3 p=a+u*((i+.5f)/count);
                    Box(p+.19f*Y,u/count,.39f*Y,outwards*.16f,White,Plaster);
                    Box(p+.408f*Y,u/count,.055f*Y,outwards*.19f,C(0xfff0d9),Concrete);
                    if (fence) Face(p+1.545f*Y,u/count,2.19f*Y,Steel,0,2,u.magnitude/count);
                }
                if (!fence) return;
                for (int i=0;i<=count;i++)
                {
                    Vector3 foot=a+u*((float)i/count);
                    Box(foot+.48f*Y,X*.135f,Y*.12f,Z*.135f,Edge);
                    Box(foot+1.55f*Y,X*.046f,Y*2.31f,Z*.046f,White,Paint);
                    Box(foot+2.69f*Y,X*.06f,Y*.019f,Z*.06f,Edge);
                }
                foreach (float y in new[]{.53f,2.64f})
                    Box((a+b)*.5f+Y*y,u,Y*.045f,outwards*.04f,White,Paint);
            }
            Rail(new Vector3(-dx,0,dz),new Vector3(3.91f,0,dz),false);
            Rail(new Vector3(3.91f,0,dz),new Vector3(dx,0,dz),true);
            Rail(new Vector3(dx,0,dz),new Vector3(dx,0,-dn),true);
            Rail(new Vector3(dx,0,-dn),new Vector3(-dx,0,-dn),true);
            Rail(new Vector3(-dx,0,-dn),new Vector3(-dx,0,dz),true);
            // Knotted cloth and two torn ends. Each section pivots along the wind.
            Box(5.98f,2.64f,dz,.16f,.14f,.15f,C(0xac2540));
            void Strip(Vector3 origin,float length,float width,float phase)
            {
                for (int i=0;i<36;i++)
                    Face(origin+X*(i*.00001f),X*.00001f,Y*width,C(0xf3384f),Cloth,
                        0,phase,i*length/36,(i+1)*length/36);
            }
            Strip(new Vector3(5.96f,2.61f,dz-.04f),2.08f,.158f,0);
            Strip(new Vector3(5.97f,2.58f,dz-.04f),1.5f,.085f,1.2f);
            // A utility cabinet, conduit and roof vent behind the seat.
            for(int j=0;j<2;j++)
            {
                float x=2.7f+j*1.26f;
                Box(x,.49f,-4.4f,1.11f,.94f,.75f,C(0xb4c5d1),Plaster);
                Box(x,.5f,-4.016f,.93f,.69f,.034f,Black);
                for(int i=0;i<11;i++) Box(x,.19f+i*.058f,-3.99f,.93f,.027f,.046f,Edge);
                Box(x,.97f,-4.4f,1.16f,.05f,.83f,Steel);
            }
            for(int j=0;j<2;j++) Box(-1,.1f,-4.4f+j*.14f,6.4f,.075f,.075f,Steel);
        }

        void Stage()
        {
            Vector3 ctr = LastBell.Centre;
            float w=FixedVenueAdapter.Width*LastBell.Scale, h=FixedVenueAdapter.Height*LastBell.Scale;
            Box(ctr+.086f*Z,X*(w+.1f),Y*(h+.1f),Z*.102f,Steel);
            Box(ctr+.032f*Z,X*(w+.065f),Y*(h+.065f),Z*.02f,C(0x080d19));
            Face(ctr+.018f*Z,X*w,Y*h,C(0x171f30));
            for (int i=-2;i<=2;i++)
            {
                float x=i*1.24f;
                Box(x,.072f,4.14f,.34f,.144f,.42f,White,Concrete);
                Box(x,.225f,4.15f,.062f,.45f,.082f,Steel);
                if (i==2) continue;
                Beam(new Vector3(x,.13f,4.21f),new Vector3(x+1.24f,.38f,4.21f),.022f,Steel);
                Beam(new Vector3(x,.38f,4.26f),new Vector3(x+1.24f,.13f,4.26f),.022f,Steel);
            }

            Vector3 p=new(3.98f,.97f,4.48f);
            Vector3 u=new(.81f,0,-.58643f), v=Y, f=Vector3.Cross(u,v);
            Box(p,u*1.02f,v*.61f,f*.19f,Steel);
            Box(p-.095f*f,u*.958f,v*.546f,f*.018f,Black);
            for(int side=-1;side<=1;side+=2)
            {
                Box(p+u*.35f*side-Y*.54f,u*.052f,Y*.79f,f*.049f,Steel);
                Box(p+u*.35f*side-Y*.947f,u*.22f,Y*.156f,f*.27f,White,Concrete);
                for(int row=-1;row<=1;row+=2)
                    Box(p-.099f*f+u*.49f*side+v*.283f*row,u*.018f,v*.018f,f*.01f,Edge);
            }
            Face(p-.107f*f+v*.114f,u*.61f,v*.155f,White,8,3);
            for (int i=0;i<8;i++)
            {
                bool colon=i==2||i==5;
                float x=(i-3.5f)*.118f+(i<3?.032f:i>4?-.032f:0);
                Face(p-.108f*f+u*x-v*.096f,u*(colon?.055f:.117f),v*.193f,White,i,3);
            }
            Beam(p-.41f*Y,p-.46f*Y+u*.33f,.019f,Steel);
            Beam(p-.41f*Y,p-.96f*Y,.021f,Black);
        }

        void Stairwell()
        {
            int start=points.Count;
            // Stairwell with inset stair flight, louvred fire door and the PA horns.
            Box(-5.11f,1.71f,3.12f,.66f,3.42f,2.64f,White,Plaster);
            Box(-4.23f,1.71f,4.34f,2.35f,3.42f,.2f,C(0xa5a3aa),Plaster);
            Box(-4.23f,2.9f,1.9f,2.35f,1.02f,.21f,White,Plaster);
            Box(-3.29f,1.71f,3.12f,.47f,3.42f,2.64f,White,Plaster);
            Box(-4.2f,3.45f,3.11f,2.62f,.16f,2.86f,White,Concrete);
            Box(-4.21f,3.56f,3.11f,2.68f,.063f,2.9f,Steel);
            Box(-4.1f,1.16f,4.22f,1.61f,2.33f,.04f,C(0x735344));
            Box(-4.09f,2.37f,3.3f,.85f,.064f,.27f,C(0xffc379),Lamp);
            for (int i=0;i<6;i++)
                Box(-4.07f,.045f+i*.144f,2.13f+.32f*i,1.42f,.15f,.32f,C(0xb3a3a4),Concrete);
            Beam(new Vector3(-3.65f,.77f,2.14f),new Vector3(-3.65f,1.53f,3.95f),.042f,Edge);
            for (int i=0;i<4;i++) Box(-3.65f,.46f+i*.24f,2.14f+i*.55f,.032f,.73f,.032f,Steel);
            Vector3 dir=new(.91f,0,-.4146f), front=Vector3.Cross(dir,Y);
            Vector3 door=new Vector3(-4.77f,1.15f,1.87f)+dir*.61f;
            Box(door,dir*1.22f,Y*2.3f,front*.066f,White,Paint);
            Box(door+Y*.6f-front*.038f,dir*.9f,Y*.6f,front*.024f,Steel);
            for(int i=-1;i<=1;i++)
                Box(door+Y*.6f-front*.054f+dir*i*.28f,dir*.25f,Y*.54f,front*.015f,C(0xffad58),Lamp);
            for(int i=0;i<5;i++)
                Box(door+Y*(-.81f+i*.065f)-front*.045f,dir*.8f,Y*.037f,front*.046f,Steel);
            Box(door+dir*.42f-front*.065f-Y*.085f,dir*.17f,.034f*Y,front*.084f,Edge);
            for (int i=0;i<2;i++)
            {
                float z=2.08f+i*.078f;
                Box(-3.01f,1.65f,z,.042f,3.29f,.036f,Steel);
                for(int j=0;j<4;j++) Box(-3, .3f+j*.86f, z,.055f,.047f,.064f,Edge);
            }
            Box(-3.014f,1.37f,2.86f,.09f,.91f,1.08f,Steel);
            Box(-2.956f,1.37f,2.86f,.035f,.84f,1.01f,C(0x8a6347),Oak);
            for (int i=0;i<4;i++)
                Face(new Vector3(-2.934f,1.19f+.37f*(i%2),2.58f+.47f*(i/2)),Z*.31f,Y*.34f,C(0xffede0),Page);
            for(int h=0; h<2; h++)
            {
                var d = new Vector3(1,-.23f,h==0?-.81f:.53f).normalized;
                var a = Vector3.Cross(Y,d).normalized;
                var b = Vector3.Cross(d,a);
                Vector3 centre = new(-3.06f,2.85f-h*.18f,2.7f+h*.25f);
                Vector3 Rim(float angle) => a*Cos(angle)+b*Sin(angle);
                Beam(centre-d*.18f,centre+d*.17f,.15f,Steel);
                for (int j=0;j<24;j++)
                {
                    Vector3 l=Rim(j*PI/12), r=Rim((j+1)*PI/12);
                    Vector3 norm=(l+r).normalized;
                    int k=points.Count;
                    void Ring(Vector3 u, float radius,float depth,Color32 c) =>
                        Vertex(centre+u*radius+d*depth,norm,d,Vector2.zero,c,new Vector4(Solid,0,0,0));
                    Ring(l,.057f,.12f,Black); Ring(r,.057f,.12f,Black);
                    Ring(r,.207f,.48f,C(0xe4ddcd)); Ring(l,.207f,.48f,C(0xe4ddcd));
                    Pair(0,k,k+1,k+2,k+3);
                    Beam(centre+l*.207f+d*.48f,centre+r*.207f+d*.48f,.014f,Edge);
                }
                Beam(centre+d*.12f,centre+d*.33f,.094f,Steel);
            }
            // Keep the western gap between the building and screen open to the bay.
            var facing = Quaternion.Euler(0,-56,0);
            for (int i=start;i<points.Count;i++)
            {
                Vector3 local = points[i]-new Vector3(-4.08f,0,1.86f);
                points[i] = new Vector3(-4.08f,0,2.88f)+facing*Vector3.Scale(local,new Vector3(.82f,1,.82f));
                normals[i]=facing*normals[i];
                Vector3 tangent=facing*(Vector3)tangents[i];
                tangents[i]=new Vector4(tangent.x,tangent.y,tangent.z,-1);
            }
            for(int i=0;i<4;i++)
            {
                Vector3 centre=new(-2.61f-.079f*i,.62f+.256f*i,3.24f+.093f*Sin(i*2));
                var turn=Quaternion.Euler(0,47*i-36,0);
                var across=turn*X*.211f;
                for(int j=0;j<9;j++)
                    Face(centre+across*((j+.5f)/9-.5f),across/9,turn*Z*.29f,
                        C(0xfff3d7),Loose,0,i*1.37f,j/9f,(j+1)/9f);
            }
        }

        void Furniture()
        {
            Vector3 p=new(.99f,.742f,1.02f);
            Quaternion rot=Quaternion.Euler(0,15,0);
            Vector3 u=rot*X,f=rot*Z;
            Box(p,u*.84f,.05f*Y,f*.55f,C(0xffedd0),Oak);
            Box(p-.1f*Y,u*.74f,Y*.15f,f*.47f,White,Paint);
            Box(p-.1f*Y-.239f*f,u*.65f,Y*.113f,f*.01f,Black);
            for(int side=-1;side<=1;side+=2)
            {
                foreach(int row in new[]{-1,1})
                {
                    var pos=p+side*.33f*u+row*.175f*f;
                    Box(pos-.38f*Y,u*.035f,.68f*Y,f*.035f,Edge);
                    Box(pos-.699f*Y,u*.043f,.057f*Y,f*.043f,Black);
                }
                Box(p+side*.33f*u-.54f*Y,.026f*u,.021f*Y,.35f*f,Steel);
            }
            var spine=p+.044f*Y-.098f*u;
            Box(spine-.014f*Y,.427f*u,.007f*Y,.299f*f,C(0x542330));
            Box(spine-.005f*Y,.415f*u,.014f*Y,.288f*f,C(0xe9dacf));
            for(int side=-1;side<=1;side+=2)
                Face(spine+side*.104f*u+.005f*Y,.2f*u,.282f*f,C(0xffeed8),Page);
            // Three curling leaves anchored to the binding.
            for(int page=0;page<3;page++)
                for (int i=0;i<18;i++)
                    Face(spine+.007f*Y+u*(i+.5f)*.011f,.011f*u,.275f*f,C(0xffeed8),Page,
                        0,1+page,i/18f,(i+1)/18f);
            Box(p+.037f*Y+.267f*u,.017f*u,.018f*Y,.185f*f,C(0x993748));
            Box(p+.037f*Y+.267f*u+.086f*f,.019f*u,.019f*Y,.025f*f,Edge);
        }

        void Horizon()
        {
            // Overlap the bay and the hills on the two sides. No atlas seam
            // at the back of the viewer or mirrored sun on the second horizon.
            const int cols=180, rows=54;
            int first=points.Count;
            for (int j=0;j<=rows;j++)
                for(int i=0;i<=cols;i++)
                {
                    float yaw=i*360f/cols-180, angle=yaw*Deg2Rad;
                    float el=Lerp(-50,90,(float)j/rows);
                    float rear=Clamp01((Abs(yaw)-76)/16);
                    float u=.5f+yaw/184f;
                    float hills=.5f+(yaw>=0 ? yaw-180 : yaw+180)/208f;
                    float v=.238f+el/72f;
                    Vector3 ray=new(Sin(angle)*Cos(el*Deg2Rad),Sin(el*Deg2Rad),Cos(angle)*Cos(el*Deg2Rad));
                    Vertex(Y*1.25f+ray*96,-ray,X,new Vector2(u,v),White,new Vector4(rear,hills,0,0));
                    int k=first+j*(cols+1)+i;
                    if (i*j!=0) Pair(1,k-cols-2,k-cols-1,k,k-1);
                }
        }
    }
}
