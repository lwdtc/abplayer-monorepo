Shader "ABPlayer/LastBell"
{
    Properties
    {
        _MainTex ("Surface",2D)="white"{}
        _Detail ("Relief or night coast",2D)="gray"{}
        _Extra ("Hills or projected shadows",2D)="white"{}
        _VenueLighting ("Film and house exposure",Vector)=(0,0,0,1)
        _BellSky ("Dusk, approach, split, wind",Vector)=(0,0,0,.69)
        _BellClock ("Hours, minutes, seconds, wind time",Vector)=(-1,0,0,0)
        _BellFlight ("Nucleus direction and radius",Vector)=(.568,.469,.677,.021)
        _BellAxis ("Tail direction",Vector)=(.51,.441,-.74,0)
        _Style ("Batch",Float)=0
        _Write ("Depth write",Float)=1
        _Dest ("Destination blend",Float)=0
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "DisableBatching"="True" }
        Pass
        {
            Cull Off
            ZWrite [_Write]
            Blend One [_Dest]
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "../EnvironmentFilmLight.cginc"

            sampler2D _MainTex, _Detail, _Extra;
            half4 _VenueLighting;
            float4 _BellClock, _BellSky, _BellFlight, _BellAxis;
            half _Style;
            #define DUSK _BellSky.x
            #define APPROACH _BellSky.y
            #define BURST _BellSky.z
            #define WIND _BellSky.w
            #define T _BellClock.w

            struct Input
            {
                float4 p : POSITION;
                float3 n : NORMAL;
                float4 tan : TANGENT;
                half4 col : COLOR;
                float2 uv : TEXCOORD0;
                float4 cue : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Output
            {
                float4 p : SV_POSITION;
                float4 uv : TEXCOORD0;
                half4 col : TEXCOORD1;
                half3 n : TEXCOORD2;
                half3 tan : TEXCOORD3;
                float3 local : TEXCOORD4;
                float3 view : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float3 paper(float3 p, float2 uv, float kind, float offset, inout half3 n)
            {
                float t=T;
                if (kind==6)
                {
                    float s=uv.x;
                    float a=1.54-WIND*1.43 + WIND*(.085*sin(t*3-s*4+offset)+.065*cos(t*4+s*3)) + offset*.14;
                    float wave=sin(10*s-7*t+offset);
                    float3 along=float3(-cos(a),-sin(a),0);
                    float3 across=float3(-sin(a),cos(a),.25*wave);
                    p += s*along + (uv.y-.5)*.105*(across-float3(0,1,0));
                    p.z += s*(-.15+WIND*(.056*wave+.07*cos(5*t-6*s+offset)));
                    n=normalize(float3(.76*wave,.53,-1));
                }
                else if (kind==7 && offset>0)
                {
                    float s=uv.x;
                    float a=WIND*(.56*offset+.42*sin(4*t+offset)+.29*sin(6*t-2*s+offset))+.03*offset;
                    float3 u=float3(.96593,0,-.25882);
                    p += .198*s*(u*(cos(a)-1)+float3(0,sin(a),0));
                    n=float3(0,cos(a),0)-u*sin(a);
                }
                else if (kind==8)
                {
                    float cycle=t*.87+offset;
                    float fold=sin(6*t+offset*2+uv.x*3);
                    p.x+=.26*sin(cycle*.91)*WIND;
                    p.z+=.19*cos(cycle*1.13)*WIND;
                    p.y=lerp(.006+offset*.004,p.y+.27*sin(cycle*1.84)
                        +(uv.y-.5)*.22*fold+(uv.x-.5)*.134*cos(cycle*3)+.045*fold,saturate(WIND*1.2));
                    n=normalize(float3(fold*WIND,1,-.53*WIND*cos(t*4+offset)));
                }
                return p;
            }

            float3 skyVertex(Input v, inout Output o)
            {
                float3 ray=_BellFlight.xyz;
                float3 a=_BellAxis.xyz;
                float3 b=cross(ray,a);
                float r=_BellFlight.w;
                float3 p=v.p.xyz;
                float3 origin=float3(0,1.25,0);
                int kind=(int)v.cue.x;
                if (_Style==4)
                {
                    float scale=1-smoothstep(.02,.32,BURST);
                    return origin + 52*(ray+r*scale*(a*p.x+b*p.y+ray*p.z));
                }
                if (kind==0)
                {
                    float s=v.uv.x;
                    float lane=v.cue.y;
                    float offset=lane*s*(1+.14*sin(5*s+lane*16));
                    float width=(1.62*r+.55*s)*p.y*2;
                    p=ray+a*(s*2.2)+b*(offset+width);
                    o.col.a=(1-smoothstep(.02,.41,BURST))*(1-s*s)*(.16+abs(v.p.y));
                    o.uv.w=lane;
                }
                else if (kind==1)
                {
                    p=ray+r*(a*p.x+b*p.y);
                    o.col.a=1-smoothstep(.02,.52,BURST);
                }
                else if (kind==4)
                {
                    o.col.a=(.05+DUSK*.83)*smoothstep(.29,.85,p.y)*(.68+.31*sin(v.cue.y+T*.56));
                }
                else
                {
                    // Shards split along individual spherical trajectories. The
                    // envelope moves with the media clock, not Unity's _Time.
                    float offset=v.cue.z;
                    float t=v.uv.x;
                    o.uv.w=BURST*v.cue.y;
                    o.col.a=smoothstep(.0,.21,BURST)*(1-.72*smoothstep(.46,1,t));
                    if (kind==3)
                    {
                        float drift=.18+.82*frac(offset+.027*T);
                        o.uv.w = min(drift, BURST*v.cue.y);
                    }
                    else
                    {
                        o.col.a*=.6+.27*sin(offset*2);
                        p.y+=.009*sin(4*t+.45*T+offset)*t;
                    }
                }
                // Collapse hidden geometry before rasterisation.
                return origin+62*(o.col.a<=.0001 ? ray : normalize(p));
            }

            Output vert(Input v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Output o;
                UNITY_INITIALIZE_OUTPUT(Output,o);
                UNITY_TRANSFER_INSTANCE_ID(v,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p=v.p.xyz;
                o.uv=float4(v.uv,v.cue.xy);
                o.col=half4(GammaToLinearSpace(v.col.rgb),1);
                o.n=v.n;
                o.tan=v.tan.xyz;
                if (_Style==0)
                    p=paper(p,v.uv,v.cue.x,v.cue.y,o.n);
                else if (_Style==1)
                    o.uv.x+=.005*sin(T*.051)*smoothstep(.29,.59,v.uv.y)*saturate(1-2*abs(v.uv.x-.5));
                else if (_Style==2)
                    o.uv.xy*=float2(v.cue.y,2.19);
                else if (_Style==3)
                {
                    int cell=(int)v.cue.x;
                    if(cell==8)
                    {
                        o.uv.xy=float2(.5*v.uv.x,.5+.5*v.uv.y);
                        o.col.a=(_BellClock.x<0 || BURST>=1) ? 0 : 1;
                    }
                    else
                    {
                        float value=cell<2?_BellClock.x:(cell<5?_BellClock.y:_BellClock.z);
                        float digit=(cell==0 || cell==3 || cell==6) ? floor(value*.1) : fmod(value,10);
                        if(_BellClock.x<0) digit=10;
                        if(cell==2 || cell==5) digit=11;
                        o.uv.xy=float2((digit+v.uv.x)*.078125,v.uv.y*.5);
                        o.col.a=_BellClock.x<0 ? .29 : 1-.47*BURST;
                    }
                }
                else p=skyVertex(v,o);
                o.local=p;
                o.p=UnityObjectToClipPos(float4(p,1));
                o.view=ObjSpaceViewDir(float4(p,1));
                return o;
            }

            half3 coast(Output i)
            {
                float2 uv=i.uv.xy;
                half3 sunset=tex2D(_MainTex,uv).rgb;
                half3 night=tex2D(_Detail,uv).rgb;
                half3 c=lerp(sunset,night,DUSK);
                half3 inland=tex2D(_Extra,float2(i.uv.w,uv.y+.024)).rgb;
                c=lerp(c,inland,smoothstep(0,1,i.uv.z));
                half zenith=smoothstep(.79,1,uv.y);
                c=lerp(c,lerp(half3(.009,.038,.151),half3(.002,.005,.033),DUSK),zenith);
                c*=smoothstep(-.25,.05,uv.y);
                c+=BURST*smoothstep(.35,.83,uv.y)*half3(.019,.014,.036);
                return c;
            }

            half3 tail(Output i)
            {
                int kind=(int)round(i.uv.z);
                float2 uv=i.uv.xy;
                float x=uv.x;
                float y=uv.y*2-1;
                if(kind==4)
                {
                    float2 delta=uv*2-1;
                    return i.col.rgb*(saturate(1-length(delta))*i.col.a);
                }
                if(kind==1)
                {
                    float2 d=uv*2-1;
                    float radius=length(d);
                    half soft=exp2(-radius*6.4)*saturate(2-2*radius);
                    return i.col.rgb*(soft*(1.4+BURST)*i.col.a);
                }
                if(kind==3)
                {
                    float distance=i.uv.w-x;
                    float edge=saturate(1-abs(y));
                    float head=exp2(-320*abs(distance));
                    float fade=saturate(1-distance*9)*smoothstep(-.004,.001,distance);
                    return (i.col.rgb*fade*fade+.64*head)*edge*i.col.a;
                }
                float2 sampleUV=float2(x*.94+.03,.75+y*.222);
                half3 dust=tex2D(_MainTex,sampleUV).rgb;
                half plume=dust.g*.74+dust.b*.33+.073*exp2(-5*y*y);
                if (kind==0)
                {
                    float w=smoothstep(0,.016,x)*saturate(1-x);
                    return i.col.rgb*(w*plume*i.col.a*1.5);
                }
                float reach=1-smoothstep(i.uv.w-.14,i.uv.w,x);
                float k=smoothstep(.005,.14,x);
                float sparkle=.91+.09*sin(x*59+.98*T);
                return i.col.rgb*(k*reach*plume*sparkle*i.col.a);
            }

            half3 deck(Output i)
            {
                float3 p=i.local;
                int kind=(int)round(i.uv.z);
                half3 n=i.n;
                half3 base=i.col.rgb;
                half facing=1;
                half coolFacing=1;
                if (kind==5) return base*(.46+.42*DUSK);
                if (kind<4 || kind==9)
                {
                    int tile=kind==9?0:kind;
                    float2 origin=float2(tile==1||tile==3?.5:0,tile>=2?0:.5);
                    float2 uv=origin+.014+i.uv.xy*.472;
                    base*=tex2D(_MainTex,uv).rgb;
                    half3 relief=tex2D(_Detail,uv).rgb;
                    half2 slope=(relief.xy*2-1)*(tile==2?.64:1);
                    n=normalize(i.n+i.tan*slope.x+cross(i.tan,i.n)*slope.y);
                    base*=relief.z;
                }
                if (kind==7 || kind==8)
                {
                    float2 uv=i.uv.xy;
                    float row=uv.y*19;
                    float blur=max(.066,fwidth(row));
                    float rule=(1-smoothstep(0,blur,abs(frac(row)-.5)))*saturate(.12/blur);
                    float ink=step(.31,frac(uv.x*28+sin(uv.y*85))) * step(.69,uv.y);
                    base*=1-(.25+ink*.47)*rule*step(.11,uv.x)*step(uv.x,.89);
                }
                float3 v=normalize(i.view);
                half3 light=half3(-.7,.28,.657);
                half3 cold=_BellFlight.xyz;
                float gate=saturate(1-DUSK*1.7);
                float3 ambient=lerp(half3(.27,.29,.5),half3(.055,.076,.151),DUSK);
                float3 warm=half3(1.51,.62,.236)*gate;
                if(kind==9)
                {
                    half3 shadow=tex2Dbias(_Extra,float4(.5+p.xz/16,0,1)).rgb;
                    facing=1-.94*shadow.r;
                    coolFacing=1-.84*shadow.g;
                    base*=1-.48*shadow.b;
                    float2 slab=abs(i.uv.xy-.5);
                    base*=1-.29*smoothstep(.477,.5,max(slab.x,slab.y));
                }
                half sun=saturate(dot(n,light));
                half moon=saturate(dot(n,cold));
                half sky=saturate(n.y*.48+.58);
                half3 ice=lerp(half3(.125,.278,.56),half3(.43,.19,.37),BURST)*APPROACH*coolFacing;
                half glare=pow(saturate(dot(reflect(-light,n),v)),17);
                half glint=pow(saturate(dot(reflect(-cold,n),v)),23);
                half3 indirect=ambient*(.61+.46*sky);
                half3 c=base*(indirect+sun*warm*facing+moon*ice);
                if(kind==6) c+=base*(.28+.18*sin(i.uv.x*8-T*3)*WIND);
                c+=glare*warm*.58*facing+glint*ice*.23;
                // Warm spill under the stairwell lamp.
                float3 doorDelta=p-float3(-4.08,.75,2.86);
                c+=base*half3(1,.45,.18)*.71/(.9+dot(doorDelta,doorDelta)*3);
                half3 normal=UnityObjectToWorldNormal(n);
                float3 world=mul(unity_ObjectToWorld,float4(p,1)).xyz;
                float3 eye=mul(unity_ObjectToWorld,float4(i.view+p,1)).xyz;
                half3 film=ABPVenueLight(world,normal,kind==9?.42:.0,_VenueLighting.rgb*.26,eye);
                return c*_VenueLighting.w*ABPHouseLight(.19h)+base*film*.54;
            }

            half4 frag(Output i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 c;
                half alpha=1;
                if (_Style==0) return half4(deck(i),1);
                if (_Style==1) c=coast(i);
                else if (_Style==2)
                {
                    float2 wire=float2(i.uv.x+i.uv.y,i.uv.x-i.uv.y)*10;
                    float2 width=max(fwidth(wire),.002);
                    float2 lines=saturate((.021-abs(frac(wire)-.5))/width+.5);
                    alpha=max(lines.x,lines.y)*saturate(2-max(width.x,width.y));
                    c=lerp(half3(.074,.119,.116),half3(.025,.071,.102),DUSK)*alpha;
                }
                else if (_Style==3)
                {
                    half digit=tex2D(_MainTex,i.uv.xy).r;
                    c=half3(.002,.002,.004)+half3(1.7,.221,.058)*digit*i.col.a;
                }
                else if (_Style==4)
                {
                    float2 uv=i.uv.xy;
                    half3 ice=tex2D(_MainTex,float2(uv.x,.01+.477*uv.y)).rgb;
                    half rim=pow(1-saturate(abs(i.n.z)),2);
                    c=ice*(.66+APPROACH*.63)+half3(.69,1.16,1.41)*(rim+.062);
                }
                else
                {
                    c=tail(i);
                    alpha=0;
                }
                return half4(c*_VenueLighting.w*ABPHouseLight(.18h),alpha);
            }
            ENDCG
        }
    }
}
