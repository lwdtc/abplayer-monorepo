Shader "ABPlayer/Screening Hall"
{
    Properties
    {
        _MainTex ("Albedo, micro occlusion", 2D) = "white" {}
        _SurfaceMap ("Normal XY, roughness, metal", 2D) = "white" {}
        _Yarn ("Fibre nap", 2D) = "grey" {}
        _RoomLight ("Baked irradiance, visibility", 2D) = "black" {}
        _VenueLighting ("Exposure", Vector) = (0,0,0,1)
        _House ("House lights", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Cull Back ZWrite On
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "../EnvironmentFilmLight.cginc"
            sampler2D _MainTex, _SurfaceMap, _RoomLight, _Yarn;
            half4 _VenueLighting;
            half _House;
            struct Input
            {
                float4 p : POSITION;
                float3 n : NORMAL;
                float4 t : TANGENT;
                half4 c : COLOR;
                float4 st : TEXCOORD0;
                float4 light : TEXCOORD1;
                float4 response : TEXCOORD2;
                float4 chart : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Output
            {
                float4 p : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 n : TEXCOORD1;
                half4 t : TEXCOORD2;
                float4 st : TEXCOORD3;
                half4 light : TEXCOORD4;
                half3 base : TEXCOORD5;
                half3 bounce : TEXCOORD6;
                float2 chart : TEXCOORD7;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Output vert(Input a)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(a);
                UNITY_INITIALIZE_OUTPUT(Output,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.p=UnityObjectToClipPos(a.p);
                o.world=mul(unity_ObjectToWorld,a.p).xyz;
                o.n=UnityObjectToWorldNormal(a.n);
                o.t=half4(UnityObjectToWorldDir(a.t.xyz),a.t.w*unity_WorldTransformParams.w);
                o.light=a.light;
                o.st=a.st;
                o.chart=a.chart.xy;
                o.base=GammaToLinearSpace(a.c.rgb);
                o.bounce=0;
                UNITY_BRANCH if(ABPFilmActive())
                {
                    // The original Screening Room's four linked area lights,
                    // integrated against the larger hall's visibility transfer.
                    half3 bl=ABPFilmSample(float2(-.5*_ABPFilmRight.w,-.5),1.4);
                    half3 br=ABPFilmSample(float2( .5*_ABPFilmRight.w,-.5),1.4);
                    half3 tl=ABPFilmSample(float2(-.5*_ABPFilmRight.w, .5),1.4);
                    half3 tr=ABPFilmSample(float2( .5*_ABPFilmRight.w, .5),1.4);
                    half3 direct=a.response.x*bl+a.response.y*br+a.response.z*tl+a.response.w*tr;
                    half fill=saturate(min(_ABPFilmRight.w*.5625,1.77778*_ABPFilmUp.w));
                    float3 q=ABPFilmCoords(o.world);
                    half3 indirect=lerp(.25h*(bl+br+tl+tr),.5h*lerp(bl+tl,br+tr,saturate(.5+.24*q.x)),.53h);
                    o.bounce=fill*(direct*1.36h+indirect*(.039h+.181h/(1+.43h*dot(q,q))));
                }
                return o;
            }
            half4 frag(Output i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half exposure=_VenueLighting.w, nap=i.st.z, gloss=i.st.w;
                if(gloss<0)
                    return half4(i.base*(-gloss)*exposure*lerp(gloss>-.9 ? .22h:.029h,1,_House),1);

                half3 n=normalize(i.n);
                half3 eye=normalize(_WorldSpaceCameraPos-i.world);
                half ao=i.light.x;
                half3 room=half3(.111,.115,.131)*(.93+.27*n.y)*ao+
                    half3(1,.823,.657)*(i.light.y+i.light.z)*(.13+.87*ao);
                UNITY_BRANCH if(i.chart.x>0)
                {
                    half4 baked=tex2D(_RoomLight,i.chart);
                    half3 v=baked.rgb*baked.rgb;
                    room=v/max(.05h,1-v);
                    ao=baked.a;
                }
                half3 dye=i.base;
                half3 key=UnityObjectToWorldDir(half3(.16,.84,.52));
                half3 raw=n;
                half fuzz=clamp(nap,0,1.34h);
                half rough=1-gloss;
                UNITY_BRANCH if(abs(nap)>.01h)
                {
                    bool wood=nap<0;
                    bool velvet=(nap>.91h && nap<1.08h) || (nap>=1.29h && nap<1.7h);
                    bool boucle=nap>=1.7h;
                    float2 tile=wood ? float2(0,0) : velvet ? float2(1,1) : boucle ? float2(0,1) : float2(1,0);
                    float2 metric=i.st.xy*(wood?.676 : velvet?1.54 : boucle?2.9 : 1.66);
                    metric.y*=wood ? 1.0 : velvet ? 1.040 : boucle ? .807 : .998;
                    float2 uv=tile*.5+(16.5+frac(metric)*991.0)/2048.0;
                    float2 dx=ddx(metric)*.484,dy=ddy(metric)*.484;
                    half4 col=tex2Dgrad(_MainTex,uv,dx,dy);
                    half4 surface=tex2Dgrad(_SurfaceMap,uv,dx,dy);
                    // Neutralise the dye of the scanned swatch. Retain the
                    // anisotropic grain, thread occlusion and local normals.
                    half grain=dot(col.rgb,half3(.51,.33,.16))*2;
                    half amount=wood ? .62h : min(1,nap);
                    half4 wool=tex2D(_Yarn,i.st.xy*(nap>1.25h ? 1.39h : 2.33h));
                    half napVariation=.87h*(wool.r-.5h)+.30h*(wool.g-.5h)+.17h*(wool.b-.5h);
                    half weave=clamp(grain*grain,.47h,1.68h)*lerp(.61h,1,col.a);
                    dye*=lerp(1,weave,boucle ? .28h : amount)*(1+napVariation*fuzz);
                    half2 slope=(surface.rg*2-1)*amount*(wood ? 1.73h : .94h);
                    half3 tangent=i.t.xyz;
                    half3 bitangent=cross(n,tangent)*i.t.w;
                    n=normalize(n+tangent*slope.x+bitangent*slope.y);
                    rough=clamp(lerp(rough,surface.b,amount*.75h),.09h,1);
                    gloss*=1.36h-.71h*rough;
                    half diffuse=dot(n-raw,key);
                    room*=max(.38h,1+.89h*diffuse);
                    i.bounce*=max(.47h,1+dot(n-raw,normalize(_ABPFilmOrigin.xyz-i.world)));
                }
                half rim=1-saturate(dot(eye,n));
                half fibre=fuzz*rim*rim*(.3h+.24h*rough);
                room=(room+.031h*ao*rim)*_House;
                room+=half3(1,.641,.352)*(i.light.w*lerp(.12,1,_House))*(.32+.68*ao);
                half3 colour=dye*(room*exposure+i.bounce*(.19+.81*ao))*(1+fibre);
                colour+=fibre*ao*(.22h*i.bounce+.053h*exposure*_House);
                UNITY_BRANCH if(gloss>.105h)
                {
                    half3 r=reflect(-eye,n);
                    half strip=smoothstep(.67,.97,r.y)+.31*smoothstep(.33,.59,abs(r.x))+.1;
                    colour+=gloss*gloss*ao*_House*exposure*(.046+.38*rim*rim)*strip;
                    UNITY_BRANCH if(ABPFilmActive())
                        colour+=gloss*gloss*ao*(.12+.35*rim)*ABPFilmSheen(i.world,n,.16+.33*rough);
                }
                return half4(colour/(1+.52h*colour),1);
            }
            ENDCG
        }
    }
}
