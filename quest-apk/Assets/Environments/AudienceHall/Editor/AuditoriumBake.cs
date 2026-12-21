using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using static UnityEngine.Mathf;
using static UnityEngine.Vector3;

namespace ABPlayer.Editor
{
    sealed partial class VenueGeometry
    {
        internal sealed partial class ScreeningMesh
        {
            // Same packed surface inputs as ScreeningBake. Rays are cast against
            // the assembled tiered room, including chair backs, bodies and curtain folds.
            void BakeHall(out Vector4[] lights, out Vector4[] response)
            {
                var faces=new Triangle[index.Count/3];
                for(int k=0;k<faces.Length;k++)
                {
                    Vector3 a=pos[index[k*3]], b=pos[index[k*3+1]], c=pos[index[k*3+2]];
                    faces[k]=new Triangle { a=a,b=b-a,c=c-a,centroid=(a+b+c)/3,source=k*3 };
                }
                var tree=new Occluders(faces,0,faces.Length);
                var sky=new Vector3[36];
                for(int k=0;k<sky.Length;k++)
                {
                    float y=(k+.5f)*2/sky.Length-1, r=Sqrt(1-y*y), a=2.39996323f*k;
                    sky[k]=new Vector3(r*Cos(a),y,r*Sin(a));
                }
                var wall=new List<Vector3>();
                var downlights=new List<Vector3>();
                for(int side=-1;side<=1;side+=2)
                {
                    for(int j=1;j<9;j+=2)
                    for(int t=-1;t<=1;t++)
                        wall.Add(new Vector3(7.019f*side,3.25f+.618f*t,-1.721f+1.421f*j));
                    for(int j=0;j<6;j++) downlights.Add(new Vector3(6.28f*side,6.954f,-1.42f+j*2.11f));
                }
                float w=FixedVenueAdapter.Width*AudienceHall.Scale, h=FixedVenueAdapter.Height*AudienceHall.Scale;
                var samples=new Vector3[16];
                for(int k=0;k<16;k++)
                {
                    float u=(((k>>1)&2)+(k&1)+.5f)*.25f;
                    float v=(((k>>2)&2)+((k>>1)&1)+.5f)*.25f;
                    samples[k]=AudienceHall.Centre+new Vector3(w*(u-.5f),h*(v-.5f),-.035f);
                }
                var lm=new Vector4[pos.Count];
                var movie=new Vector4[pos.Count];
                Vector4 Irradiance(Vector3 p,Vector3 n,float ao)
                {
                    float light=0,spot=0;
                    foreach(var l in wall)
                    {
                        Vector3 d=l-p;
                        float r2=d.sqrMagnitude, f=Dot(d,n);
                        if(f<=0 || r2>34) continue;
                        light+=.572f*f/((.175f+r2)*Sqrt(.025f+r2))*(Hits(tree,p,d) ? .12f : 1);
                    }
                    foreach(var l in downlights)
                    {
                        var d=l-p;
                        float facing=Dot(d,n);
                        if(facing<=0 || d.y<=0) continue;
                        float a=d.y*d.y/(d.sqrMagnitude+.001f);
                        float amount=Pow(a,6)*facing/(Sqrt(d.sqrMagnitude)*(.46f+d.sqrMagnitude));
                        if(amount>.0006f && !Hits(tree,p,d)) spot+=amount*6.2f;
                    }
                    var channel=new Vector3(Sign(p.x)*5.817f,7.112f,Clamp(p.z,-2,9.38f))-p;
                    float range=channel.sqrMagnitude;
                    float c=Dot(n,channel)/Sqrt(Max(.001f,range));
                    if(c>0) light+=4.36f*c/(1.89f+range)*(Hits(tree,p,channel) ? .09f:1);
                    var lintel=new Vector3(Clamp(p.x,-5.586f,5.586f),6.791f,9.521f)-p;
                    float projection=Max(0,Dot(n,lintel.normalized));
                    if(projection>0 && lintel.sqrMagnitude<63)
                        light+=2.23f*projection/(1.13f+lintel.sqrMagnitude)*(Hits(tree,p,lintel) ? .12f:1);
                    float cove=Exp(-3.61f*Abs(Abs(p.x)-5.931f)-5*Abs(p.y-7.31f));
                    float fascia=Exp(-2.44f*Abs(p.z-9.82f)-3.215f*Abs(p.y-6.918f));
                    float edge=Exp(-4.81f*Abs(Abs(p.x)-7.09f)-6*Abs(p.y-FloorAt(p.z)-.114f));
                    float plinth=Exp(-4.93f*Abs(p.z-9.506f)-7*Abs(p.y+.746f))*Clamp01(5.51f-Abs(p.x));
                    float step=Exp(-6.1f*Abs(Abs(p.x)-4.118f)-6.8f*Abs(p.y-FloorAt(p.z)));
                    return new Vector4(.039f+.961f*ao*Sqrt(ao),light+spot,1.51f*cove+.658f*fascia,1.04f*edge+1.41f*plinth+.51f*step);
                }
                Parallel.For(0,pos.Count,new ParallelOptions { MaxDegreeOfParallelism=8 },i=>
                {
                    if(coords[i].w<0) return;
                    Vector3 n=norm[i], p=pos[i]+n*.0026f;
                    float weight=0, visible=0;
                    foreach(var d in sky)
                    {
                        float cosine=Dot(d,n);
                        if(cosine<=0) continue;
                        weight+=cosine;
                        if(!Hits(tree,p,d*.61f)) visible+=cosine;
                    }
                    lm[i]=Irradiance(p,n,visible/Max(.1f,weight));
                    Vector4 energy=Vector4.zero;
                    for(int k=0;k<samples.Length;k++)
                    {
                        Vector3 d=samples[k]-p;
                        float r2=d.sqrMagnitude, cosine=Dot(d,n);
                        if(cosine<=0 || d.z<0 || Hits(tree,p,d)) continue;
                        energy[k/4]+=w*h/(16*PI)*d.z*cosine/((.11f+r2)*(.11f+r2));
                    }
                    movie[i]=energy;
                });
                lights=lm;
                response=movie;
                BakeLightmap(tree,lm,Irradiance);
            }
        }
    }
}
