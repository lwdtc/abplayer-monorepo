Shader "ABPlayer/AudienceHall"
{
    Properties
    {
        _MainTex ("Fabric", 2D) = "gray" {}
        _VenueLighting ("Room exposure", Vector) = (0,0,0,1)
        _House ("House lights", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "DisableBatching"="True" }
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
            sampler2D _MainTex;
            half4 _VenueLighting;
            half _House;
            float4 _Gestures[10];
            struct Input
            {
                float4 p : POSITION;
                float3 n : NORMAL;
                half4 tint : COLOR;
                float4 st : TEXCOORD0;
                float4 light : TEXCOORD1;
                float4 response : TEXCOORD2;
                float4 cue : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Output
            {
                float4 p : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 n : TEXCOORD1;
                half3 eye : TEXCOORD2;
                half3 colour : TEXCOORD3;
                half4 sheen : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Output vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Output,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p=v.p.xyz;
                int id=clamp((int)v.cue.y,0,9);
                float4 reply=_Gestures[id]*step(0,v.cue.y);
                float t=_Time.y*(1.21+.13*cos(v.cue.w))+v.cue.w;
                float breath=sin(t);
                p+=v.cue.z*(reply.xyz*.58+float3(.002*sin(t*.67),.003*breath,.003*breath));
                o.p=UnityObjectToClipPos(float4(p,1));
                o.uv=v.st.xy;
                o.n=v.n;
                o.eye=normalize(ObjSpaceViewDir(float4(p,1)));
                half3 reflected=0;
                half3 avg=0;
                UNITY_BRANCH if(ABPFilmActive())
                {
                    half3 bl=ABPFilmSample(float2(-.5*_ABPFilmRight.w,-.5),1.4);
                    half3 br=ABPFilmSample(float2( .5*_ABPFilmRight.w,-.5),1.4);
                    half3 tl=ABPFilmSample(float2(-.5*_ABPFilmRight.w, .5),1.4);
                    half3 tr=ABPFilmSample(float2( .5*_ABPFilmRight.w, .5),1.4);
                    half fill=saturate(min(_ABPFilmRight.w*.5625,1.77778*_ABPFilmUp.w));
                    avg=fill*.25h*(bl+br+tl+tr);
                    reflected=fill*(v.response.x*bl+v.response.y*br+v.response.z*tl+v.response.w*tr);
                }
                half ao=v.light.x;
                half3 key=half3(1,.822,.669)*(_VenueLighting.w*_House);
                half3 house=key*(.195h+v.light.y+v.light.z);
                o.colour=GammaToLinearSpace(v.tint.rgb)*(house+reflected*1.36h+avg*.19h)*(.08h+.92h*ao);
                // Brushed shoulders and hair catch the projector at a grazing
                // angle. The light stays neutral when a spectator speaks.
                o.sheen=half4((.013h*key+.047h*avg+.081h*reflected)*(ao*v.cue.x*(1+.19h*reply.w)),v.cue.x);
                return o;
            }
            half4 frag(Output i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 n=normalize(i.n);
                half edge=1-saturate(dot(n,normalize(i.eye)));
                half upLight=saturate(.26h+.78h*n.y+.38h*n.z);
                float2 metric=i.uv*float2(4,2);
                float2 uv=float2(.5,0)+(16.5+frac(metric)*991)/2048;
                half4 cloth=tex2Dgrad(_MainTex,uv,.484*ddx(metric),.484*ddy(metric));
                half grain=1+.47h*(cloth.r-.5h)+.34h*(cloth.b-.5h);
                half3 shade=i.colour+edge*edge*upLight*i.sheen.rgb;
                return half4(shade*lerp(1,grain,i.sheen.a),1);
            }
            ENDCG
        }
    }
}
