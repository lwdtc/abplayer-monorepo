using UnityEngine;
using static UnityEngine.Mathf;

namespace ABPlayer.Editor
{
    sealed partial class LastBellMesh
    {
        // The nucleus is a lit irregular ellipsoid. Its local frame follows
        // the ephemeris. Tails fan out behind it on the celestial sphere.
        void Comet()
        {
            int start=points.Count;
            const int slices=32, rings=20;
            for (int i=0;i<=rings;i++)
                for (int j=0;j<=slices;j++)
                {
                    float u=(float)j/slices, v=(float)i/rings;
                    float a=u*PI*2,b=(v-.5f)*PI;
                    var n=new Vector3(Cos(a)*Cos(b),Sin(b),Sin(a)*Cos(b));
                    float noise=1+.065f*Sin(n.x*8+n.y*5)*Cos(n.z*6)+.022f*Sin(n.z*17+n.x*13);
                    var p=new Vector3(n.x*1.17f,n.y*.82f,n.z*.88f)*noise;
                    Vertex(p,n,X,new Vector2(u,v),White,Vector4.zero);
                    int k=start+i*(slices+1)+j;
                    if(i*j!=0) Pair(4,k-slices-2,k-slices-1,k,k-1);
                }
            Face(Vector3.zero,X*6,Y*6,C(0x87dfff),1,5); // diffuse coma
            for(int i=0;i<9;i++)
            {
                float skew=(i-4)*.051f;
                float width=i==4?.48f:Rand(.08f,.27f);
                for(int j=0;j<36;j++)
                    Face(new Vector3(j,0,0),X,Y*(width*2),i<3?C(0xff956d):C(0x69ccff),0,5,
                        skew,j/36f,(j+1)/36f);
            }
            // Broad trails filled with filaments, luminous shards and long
            // thin secondary streaks. Every arc has its own speed and colour.
            for(int i=0;i<24;i++) Arc(i,false);
            for(int i=0;i<168;i++) Arc(i,true);
            for(int i=0;i<1700;i++)
            {
                Vector3 n=SkyRay(Rand(-180,180),Asin(Rand(.27f,1))*Rad2Deg);
                Vector3 right=Vector3.Cross(Y,n).normalized;
                float radius=.0014f+.0038f*Pow(Rand(0,1),5);
                var color=Color.Lerp(C(0x88ccff),C(0xffddbf),Rand(0,1));
                Face(n,right*radius,Vector3.Cross(n,right)*radius,color,4,5,Rand(0,2*PI));
            }
        }

        static Vector3 SkyRay(float yaw,float elevation) =>
            Quaternion.Euler(-elevation,yaw,0)*Vector3.forward;

        void Arc(int index,bool shard)
        {
            int side=(index&1)==0?1:-1;
            float end=side*Rand(43,179);
            float height=shard?Rand(3,57):Rand(10,47);
            float lift=index%4<2 ? Rand(-10,8) : Rand(10,48);
            float offset=Rand(0,6.28f);
            float width=shard?Rand(.0012f,.0047f):Rand(.057f,.16f);
            float speed=Rand(.94f,1.69f);
            var color=Color.Lerp(C(0x60cfff),C(0xeacaff),Rand(0,1));
            if(index%3==0) color=Color.Lerp(C(0xff7465),C(0xffdea7),Rand(0,1));
            int segments=shard?20:46;
            Vector3 At(float t)
            {
                float twist=Sin(PI*t);
                float yaw=LastBell.BreakupBearing+end*t+side*twist*Sin(offset)*9;
                float elevation=Lerp(LastBell.BreakupAltitude,height,t*t)+twist*(lift+3*Sin(t*7+offset));
                return SkyRay(yaw,elevation);
            }
            for(int k=0;k<=segments;k++)
            {
                float t=(float)k/segments;
                Vector3 dir=At(t);
                Vector3 across=Vector3.Cross(dir,At(t+.002f)-At(t-.002f)).normalized;
                Vector4 cue=new(shard?3:2,speed,offset,width);
                float r=width*Lerp(.42f,1,t);
                Vertex(dir-across*r,dir,across,new Vector2(t,0),color,cue);
                Vertex(dir+across*r,dir,across,new Vector2(t,1),color,cue);
                int n=points.Count;
                if(k>0) Pair(5,n-4,n-2,n-1,n-3);
            }
        }
    }
}
