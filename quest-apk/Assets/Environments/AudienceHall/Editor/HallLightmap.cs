using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using static UnityEngine.Mathf;
using static UnityEngine.Vector3;

namespace ABPlayer.Editor
{
    sealed partial class VenueGeometry
    {
        // Return the closest visible reflector for one-bounce diffuse transport.
        // Distances are in metres, independently of the short-range AO queries.
        sealed partial class Occluders
        {
            public void Trace(Vector3 p,Vector3 ray,Vector3 inv,ref float nearest,ref int source)
            {
                var a=Scale(min-p,inv);
                var b=Scale(max-p,inv);
                var lo=Vector3.Min(a,b);
                var hi=Vector3.Max(a,b);
                if (Max(0f,Max(lo.x,Max(lo.y,lo.z)))>Min(nearest,Min(hi.x,Min(hi.y,hi.z)))) return;
                if (leftChild!=null)
                {
                    leftChild.Trace(p,ray,inv,ref nearest,ref source);
                    rightChild.Trace(p,ray,inv,ref nearest,ref source);
                    return;
                }
                for(int k=first;k<end;k++)
                {
                    var t=tris[k];
                    var h=Cross(ray,t.c);
                    float det=Dot(t.b,h);
                    if(Abs(det)<1e-9f) continue;
                    var delta=p-t.a;
                    float u=Dot(delta,h)/det;
                    if(u<0 || u>1) continue;
                    var q=Cross(delta,t.b);
                    float v=Dot(ray,q)/det;
                    if(v<0 || u+v>1) continue;
                    float d=Dot(t.c,q)/det;
                    if(d<.001f || d>=nearest) continue;
                    nearest=d;
                    source=t.source;
                }
            }
        }

        internal sealed partial class ScreeningMesh
        {
            const int AtlasSize=2048, Pad=3;
            internal Texture2D HallLightmap { get; private set; }
            sealed class Chart
            {
                public int first,stride,x,y,w,h;
                public float density;
                public float[] u,v;
            }
            List<Chart> charts;
            bool charting=true;

            // Per-face metric unwrap. Each curved grid keeps its own continuous
            // light UVs. Tiny trim, trim cords and animated viewers stay vertex lit.
            partial void CaptureLightmapChart(int first,int cols,int rows)
            {
                if(!charting || charts==null || coords[first].w<0) return;
                int stride=cols+1;
                int mid=first+rows/2*stride+cols/2;
                Vector3 eye=up*FixedVenueAdapter.EyeHeight;
                if(Dot(norm[mid],eye-pos[mid]) < -1.15f) return;
                float[] ArcLength(int start,int count,int step)
                {
                    var v=new float[count+1];
                    for(int i=1;i<=count;i++)
                    {
                        int k=start+i*step;
                        v[i]=v[i-1]+Distance(pos[k],pos[k-step]);
                    }
                    return v;
                }
                var u=ArcLength(first+rows/2*stride,cols,1);
                var v=ArcLength(first+cols/2,rows,stride);
                if(u[cols]<.055f || v[rows]<.055f || u[cols]*v[rows]<.018f) return;
                float dist=Distance(pos[mid],eye);
                float density=dist<2.6f ? 113 : dist<5.5f ? 61 : 33;
                if(u[cols]*v[rows]>60) density=23;
                charts.Add(new Chart { first=first,stride=stride,u=u,v=v,density=density });
            }

            void PackCharts()
            {
                for(float scale=1;scale>.3f;scale*=.93f)
                {
                    foreach(var c in charts)
                    {
                        c.w=Max(4,CeilToInt(c.u[^1]*scale*c.density))+1;
                        c.h=Max(4,CeilToInt(c.v[^1]*scale*c.density))+1;
                    }
                    charts.Sort((a,b)=>a.h!=b.h ? b.h.CompareTo(a.h) : a.first.CompareTo(b.first));
                    int x=Pad,y=Pad,tall=0;
                    foreach(var c in charts)
                    {
                        if(x+c.w+Pad>AtlasSize) { x=Pad; y+=tall+2*Pad; tall=0; }
                        c.x=x; c.y=y;
                        tall=Max(tall,c.h);
                        x+=c.w+2*Pad;
                    }
                    if(y+tall+Pad<=AtlasSize)
                    {
                        int texels=0;
                        foreach(var c in charts)
                        {
                            texels+=c.w*c.h;
                            for(int j=0;j<c.v.Length;j++)
                            for(int i=0;i<c.u.Length;i++)
                            {
                                float u=c.x+.5f+(c.w-1)*c.u[i]/c.u[^1];
                                float v=c.y+.5f+(c.h-1)*c.v[j]/c.v[^1];
                                cues[c.first+j*c.stride+i]=new Vector4(u/AtlasSize,v/AtlasSize,0,0);
                            }
                        }
                        Debug.Log($"[Audience] {charts.Count} lightmap charts, {texels} shaded texels, density {scale:f2}");
                        return;
                    }
                }
                throw new InvalidOperationException("Lightmap packing failed");
            }

            // Interpolate the same two triangles as Stitch. Keeping the diagonal
            // consistent prevents shadow leaks along padded and fluted surfaces.
            static float[] Coordinates(int extent,float[] metric)
            {
                var result=new float[extent];
                for(int i=0,k=0;i<extent;i++)
                {
                    float value=metric[^1]*i/(extent-1);
                    while(k<metric.Length-2 && metric[k+1]<value) k++;
                    result[i]=k+InverseLerp(metric[k],metric[k+1],value);
                }
                return result;
            }

            static void Lookup(Chart chart,float u,float v,out int a,out int b,out int c,out Vector3 weight)
            {
                int col=Min(chart.u.Length-2,(int)u), row=Min(chart.v.Length-2,(int)v);
                u-=col; v-=row;
                a=chart.first+col+row*chart.stride;
                b=a+1; c=a+chart.stride;
                if(u+v<=1) weight=new Vector3(1-u-v,u,v);
                else
                {
                    a=c+1;
                    weight=new Vector3(u+v-1,1-v,1-u);
                }
            }

            static Vector3 IrradianceRGB(Vector4 l,float upLight)
            {
                Vector3 ambient=new(.111f,.115f,.131f), warm=new(1,.823f,.657f);
                return ambient*((.93f+.27f*upLight)*l.x)+warm*((l.y+l.z)*(.13f+.87f*l.x));
            }

            void BakeLightmap(Occluders tree,Vector4[] lamps,Func<Vector3,Vector3,float,Vector4> direct)
            {
                PackCharts();
                var outgoing=new Vector3[pos.Count];
                for(int i=0;i<outgoing.Length;i++)
                {
                    var dye=((Color)paint[i]).linear;
                    if(coords[i].w<0) continue; // direct emitters are sampled separately
                    outgoing[i]=Scale(new Vector3(dye.r,dye.g,dye.b),IrradianceRGB(lamps[i],norm[i].y));
                }
                var radiance=new Vector3[index.Count/3];
                for(int k=0;k<index.Count;k+=3)
                    radiance[k/3]=(outgoing[index[k]]+outgoing[index[k+1]]+outgoing[index[k+2]])/3f;

                const int samples=8;
                var dirs=new Vector3[64*samples];
                var inv=new Vector3[dirs.Length];
                for(int i=0;i<dirs.Length;i++)
                {
                    float y=(i%samples+.5f)/samples*2-1;
                    float angle=2*PI*Hash(i/samples,331)+i*2.39996323f;
                    float r=Sqrt(1-y*y);
                    dirs[i]=new Vector3(r*Cos(angle),y,r*Sin(angle));
                    inv[i]=new Vector3(1/dirs[i].x,1/y,1/dirs[i].z);
                }
                var field=new Vector4[AtlasSize*AtlasSize];
                var pixels=new Color32[field.Length];
                var jobs=new List<(Chart chart,int y,float[] u,float v)>();
                foreach(var chart in charts)
                {
                    var cols=Coordinates(chart.w,chart.u);
                    var rows=Coordinates(chart.h,chart.v);
                    for(int y=0;y<chart.h;y++) jobs.Add((chart,y,cols,rows[y]));
                }
                var options=new ParallelOptions { MaxDegreeOfParallelism=10 };
                Parallel.ForEach(jobs,options,job=>
                {
                    var (chart,y,us,v)=job;
                    int start=(chart.y+y)*AtlasSize+chart.x;
                    for(int x=0;x<chart.w;x++)
                    {
                        Lookup(chart,us[x],v,out int a,out int b,out int c,out var w);
                        var n=(norm[a]*w.x+norm[b]*w.y+norm[c]*w.z).normalized;
                        var p=pos[a]*w.x+pos[b]*w.y+pos[c]*w.z+n*.003f;
                        int set=Min(63,(int)(Hash(x,y)*64))*samples;
                        float total=0,ao=0;
                        var bounce=Vector3.zero;
                        for(int i=set;i<set+samples;i++)
                        {
                            float cosine=Dot(n,dirs[i]);
                            float sign=cosine<0 ? -1 : 1;
                            float weight=Abs(cosine);
                            float distance=4.25f;
                            int surface=-1;
                            tree.Trace(p,dirs[i]*sign,inv[i]*sign,ref distance,ref surface);
                            total+=weight;
                            ao+=weight*SmoothStep(0,1,distance/.57f);
                            if(surface>=0) bounce+=radiance[surface/3]*(weight/(1+.26f*distance*distance));
                        }
                        float contact=Clamp01(ao/Max(total,.001f));
                        var light=direct(p,n,contact);
                        var rgb=IrradianceRGB(light,n.y)+bounce*(.72f/Max(.001f,total));
                        field[start+x]=new Vector4(rgb.x,rgb.y,rgb.z,light.x);
                    }
                });

                // Filter only inside each chart, then dilate its edges. The
                // reversible curve preserves dark shading and hot spots in 8 bits.
                byte Store(float v) => (byte)Clamp(RoundToInt(255*Sqrt(v/(1+v))),0,255);
                Parallel.ForEach(charts,options,chart=>
                {
                    for(int y=-Pad;y<chart.h+Pad;y++)
                    for(int x=-Pad;x<chart.w+Pad;x++)
                    {
                        int start=chart.y*AtlasSize+chart.x;
                        int u=Clamp(x,0,chart.w-1),v=Clamp(y,0,chart.h-1);
                        Vector4 sum=Vector4.zero;
                        for(int j=-1;j<=1;j++)
                        for(int k=-1;k<=1;k++)
                        {
                            int i=Clamp(u+k,0,chart.w-1)+Clamp(v+j,0,chart.h-1)*AtlasSize;
                            sum+=field[start+i]*((j==0?2:1)*(k==0?2:1));
                        }
                        sum*=1f/16;
                        pixels[start+x+y*AtlasSize]=new Color32(Store(sum.x),Store(sum.y),Store(sum.z),
                            (byte)Clamp(RoundToInt(255*sum.w),0,255));
                    }
                });
                HallLightmap=HallSurfaces.Pack("Baked house, diffuse bounce and contact AO",AtlasSize,pixels,false);
            }
        }
    }
}
