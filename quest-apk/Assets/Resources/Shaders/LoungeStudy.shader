Shader "ABPlayer/LoungeStudy"
{
    Properties
    {
        _Surface ("Albedo", 2D) = "white" {}
        _Bake ("Baked lighting", 2D) = "gray" {}
        _Detail ("Surface slopes and roughness", 2D) = "gray" {}
        _Visibility ("Lamp, window and ambient visibility", 2D) = "white" {}
        _Dusk ("Window reflection", 2D) = "black" {}
        _StudyProbe ("Study panorama", 2D) = "black" {}
        _Furniture ("Bookcase and turntable", Vector) = (1,1,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _Surface, _Bake, _Detail, _Visibility, _Dusk, _StudyProbe;
            half4 _Furniture;
            float4x4 _RoomFromWorld;
            float3 _StudyLamp, _StudyWindow;
            float3 _ArmHead, _ArmElbow;
            float _CaseTop;
            // These IDs are the Finish values in LoungeSet.cs.
            #define LOUNGE_WOOD 0
            #define LOUNGE_ENAMEL 1
            #define LOUNGE_VINYL 2
            #define LOUNGE_SHADE 3
            #define LOUNGE_LEATHER 4
            #define LOUNGE_METAL 5
            #define LOUNGE_SPINE 6
            #define LOUNGE_OUTSIDE 7
            #define LOUNGE_LINEN 8
            #define LOUNGE_PAPER 9

            struct App
            {
                float4 vertex:POSITION;
                half4 color:COLOR;
                float3 uv:TEXCOORD0;
                float2 light:TEXCOORD1;
                float4 panel:TEXCOORD2;
                half3 normal:NORMAL;
                half4 tangent:TANGENT;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varying
            {
                float4 pos:SV_POSITION;
                half4 color:COLOR;
                float3 uv:TEXCOORD0;
                float2 light:TEXCOORD1;
                half4 panel:TEXCOORD2;
                float3 room:TEXCOORD3;
                half3 normal:TEXCOORD4;
                half3 toEye:TEXCOORD5;
                half4 axis:TEXCOORD6;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varying vert(App v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varying o;
                UNITY_INITIALIZE_OUTPUT(Varying, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos=UnityObjectToClipPos(v.vertex);
                o.color=v.color;
                o.uv=v.uv;
                o.light=v.light;
                o.panel=v.panel;
                // Per eye and relative to the study, including when it is re-centred.
                float4x4 fromObject=mul(_RoomFromWorld,unity_ObjectToWorld);
                o.room=mul(fromObject,v.vertex).xyz;
                o.normal=mul((float3x3)fromObject,v.normal);
                o.toEye=mul(_RoomFromWorld,float4(_WorldSpaceCameraPos,1)).xyz-o.room;
                // Vinyl needs its radial direction in place of the material tangent.
                float3 axis=v.uv.z==LOUNGE_VINYL ? float3(v.uv.xy*2-1,0) : v.tangent.xyz;
                o.axis=half4(mul((float3x3)fromObject,axis),v.tangent.w);
                return o;
            }
            half studySquare(half x) { return x*x; }

            // Trace the reflection through the mullions to the same landscape seen through the window.
            // The distance to the glass and the material's roughness set the projected blur.
            half3 windowLight(float3 p,half3 ray,half roughness)
            {
                if (ray.z<=.04 || p.z>=3) return 0;
                float2 slope=ray.xy/max(.04,ray.z);
                float2 hit=p.xy+slope*(3-p.z);
                float blur=.012+roughness*roughness*(3-p.z);
                float2 border=float2(1.425,1.14)-abs(hit-float2(0,.64));
                half2 mask=saturate(.5+border/blur);
                float bars=min(abs(hit.x-round(hit.x/.724)*.724)-.02,abs(hit.y-.36)-.017);
                half open=mask.x*mask.y*(1-saturate(.5-bars/blur)*saturate(.08/blur));
                if (p.z<1.43 && _Furniture.x>0)
                {
                    float2 shelf=p.xy+slope*(1.43-p.z);
                    float gap=max(abs(shelf.x)-.76,max(shelf.y-_CaseTop,-.535-shelf.y));
                    open*=saturate(.5+gap/(.016+roughness*roughness*(1.43-p.z)));
                }
                float2 uv=(p.xy+slope*(24-p.z)+float2(12.9,5.6))/float2(28,20.1);
                half3 dusk=tex2Dlod(_Dusk,float4(uv,0,1.4+roughness*8)).rgb;
                return open*(half3(.12,.18,.29)+1.36*dusk*dusk);
            }

            // Box-project the fixed room captured from the seat. The removable shelf, turntable
            // and live lamp lobe are excluded from this probe.
            half3 reflectedRoom(float3 p,half3 ray,half rough)
            {
                float3 walls=lerp(float3(-2.87,-.55,-2.45),float3(2.87,1.84,2.95),step(0,ray));
                float3 t=abs(walls-p)/max(.001,abs(ray));
                float3 dir=normalize(p+ray*min(t.x,min(t.y,t.z))-float3(0,-.08,.14));
                float2 uv=.5+float2(atan2(dir.x,dir.z)*.15915494,asin(clamp(dir.y,-1,1))*.31830989);
                half3 room=tex2Dlod(_StudyProbe,float4(uv,0,1+rough*8)).rgb;
                return room*room;
            }

            // The record turns beneath the cartridge. Keep its soft contact shadow in room space.
            half cartridgeShadow(float3 p,half3 n)
            {
                float3 arm=_ArmElbow-_ArmHead;
                float3 rel=p-_ArmHead;
                float t=saturate(dot(rel,arm)/max(.0001,dot(arm,arm)));
                float3 gap=rel-t*arm;
                gap-=n*dot(n,gap);
                half width=lerp(.033,.016,smoothstep(.1,.52,t));
                return 1-.73*saturate(1-dot(gap,gap)/(width*width));
            }

            half3 recordColor(float2 uv,half3 radial,half3 normal,half3 view,half3 lamp,half3 sky)
            {
                float2 p=uv*2-1;
                float r=length(p);
                float footprint=max(fwidth(r),.0001);
                clip(1-r);
                half3 tangent=cross(normal,radial)/max(.001,r);
                half glint=dot(tangent,normalize(lamp+view));
                half fill=dot(tangent,normalize(sky+view));
                half warm=rcp(1+160*glint*glint);
                half cool=rcp(1+56*fill*fill);
                float groove=cos(490*r)*saturate(1-footprint*135);
                float bands=sin(79*r)*saturate(1-footprint*24);
                half3 ink=half3(.054,.048,.049)+.005*bands;
                ink+=(half3(.29,.18,.094)*warm+half3(.14,.17,.23)*cool)*(.92+.12*bands+.22*groove);
                ink+=.021*groove;
                ink*=.71+.29*smoothstep(.34,.4,r);
                if (r<.318)
                {
                    ink=half3(.49,.292,.192)*(.98-.1*p.y);
                    float ring=min(abs(r-.3),abs(r-.273));
                    float lettering=max(abs(p.y-.125)-.012,abs(p.x)-.112);
                    float marks=min(max(abs(p.y+.16)-.003,abs(p.x)-.09),max(abs(p.y+.129)-.003,abs(p.x)-.06));
                    float labelDistance=min(ring-.003,min(lettering,marks));
                    ink=lerp(ink,half3(.83,.68,.5),saturate(.5-labelDistance/footprint));
                }
                return ink;
            }

            half powFive(half x)
            {
                half x2=x*x;
                return x2*x2*x;
            }

            // GGX for the lamp, broadened by its angular size. Keep the denominator
            // in float, especially for close-up grazing angles on the brass.
            half3 lampReflection(half3 n,half3 light,half3 view,half3 f0,half roughness,float distanceSq)
            {
                half3 h=(view+light);
                h*=rsqrt(max(.0001,dot(h,h)));
                half nv=max(.04,dot(n,view)), nl=saturate(dot(n,light));
                float nh=saturate(dot(n,h));
                float a2=min(1.0,studySquare(roughness*roughness)+.0035/(.04+distanceSq));
                float d=1.0+(a2-1.0)*nh*nh;
                float k=.5*sqrt(a2);
                float visibility=nl/(lerp(nv,1.0,k)*lerp(nl,1.0,k));
                half3 fresnel=f0+(1-f0)*powFive(1-saturate(dot(view,h)));
                return fresnel*(.0795775*a2*visibility/(d*d));
            }

            half3 finishColor(half3 ink,int kind,half rough,half4 panel,float3 p,half3 visibility,
                              half3 flatNormal,half3 n,half3 view,half3 lamp,half3 sky)
            {
                float distanceSq=dot(p-_StudyLamp,p-_StudyLamp);
                half cone=smoothstep(.49,.91,dot(lamp,half3(-.175,.966,.18)));
                half warm=visibility.r*(2.1+12*cone)/(1+9.6*distanceSq);
                half cool=visibility.g*1.54/(1+.84*dot(p-_StudyWindow,p-_StudyWindow));
                // The diffuse integral is already baked. Apply only the difference in
                // incidence from the fine surface relief, with the original shadowing.
                half3 tilt=n-flatNormal;
                half3 amber=half3(1,.59,.205), blue=half3(.28,.54,1);
                half3 delta=amber*dot(tilt,lamp)*min(warm,1)+blue*dot(tilt,sky)*min(cool,1);
                ink*=clamp(1+.75*delta,.68,1.28);
                if (kind==LOUNGE_PAPER)
                {
                    float h=panel.y*panel.w;
                    float px=fwidth(h);
                    float leaf=sin(h*1570+sin(h*315)*1.45+panel.x*.37)*saturate(1-px*410);
                    float bundle=sin(h*605+sin(h*248)*1.6)*saturate(1-px*170);
                    half binding=saturate(min(panel.y,1-panel.y)*8);
                    return ink*half3(.94,.98,1.09)*(.65+.31*binding+.105*leaf+.09*bundle);
                }
                if (kind==LOUNGE_LINEN) return ink;

                bool metal=kind==LOUNGE_METAL;
                half3 ray=reflect(-view,n);
                half grazing=powFive(1-saturate(dot(n,view)));
                half3 f0=metal ? saturate(.025+2.15*ink*ink) : half3(.04,.04,.04);
                if (kind==LOUNGE_SPINE)
                {
                    half gilding=saturate((ink.r-ink.b)*5);
                    f0=lerp(f0,half3(.58,.32,.085),gilding);
                    rough=lerp(rough,.32,gilding);
                    ink*=.78+.27*saturate(-n.z);
                }
                half3 fresnel=f0+(max(1-rough,f0)-f0)*grazing;
                half3 spec=0;
                if (warm>.0001)
                    spec=amber*warm*lampReflection(n,lamp,view,f0,rough,distanceSq)*(metal ? 1 : 2.25);
                if (visibility.g>.001 && ray.z>.04)
                    spec+=fresnel*visibility.g*windowLight(p,ray,rough);
                if (metal)
                {
                    half3 room=reflectedRoom(p,ray,rough);
                    half bounce=dot(room,half3(.27,.62,.11));
                    spec+=visibility.b*fresnel*(.076+2.75*lerp(bounce.xxx,room,.32));
                    ink=0;
                }
                else if (kind!=LOUNGE_SPINE)
                {
                    if (kind==LOUNGE_ENAMEL)
                        spec+=visibility.b*fresnel*reflectedRoom(p,ray,rough);
                    half2 toEdge=min(panel.xy,1-panel.xy)*panel.zw;
                    float dist=min(toEdge.x,toEdge.y);
                    float px=max(fwidth(dist),.0002);
                    half fillet=saturate((.0024-dist)/px+.5)*saturate(.003/px);
                    half3 trim=amber*saturate(dot(n,lamp))*min(warm,1)+blue*saturate(dot(n,sky))*min(cool,1);
                    ink+=fillet*(.025*visibility.b+.13*trim);
                }
                // The original atlas stores square-root irradiance. Add reflected power before encoding.
                return sqrt(max(ink*ink+spec,0));
            }
            half4 frag(Varying i):SV_Target
            {
                half3 ink=tex2D(_Surface,i.uv.xy).rgb;
                int kind=(int)(i.uv.z+.5);
                half3 n=normalize(i.normal);
                half3 view=normalize(i.toEye);
                half3 lamp=normalize(_StudyLamp-i.room);
                half3 sky=normalize(_StudyWindow-i.room);
                if (kind==LOUNGE_SHADE)
                {
                    float t=(i.uv.y-.25)*4;
                    half pleat=.92+.08*cos(3.14159*i.panel.x);
                    half weave=tex2D(_Detail,i.uv.xy).b;
                    ink*=i.color.rgb*(1.26-.39*t*t)*pleat*(1+.65*(.78-weave));
                    half3 hot=max(ink-.84h,0);
                    ink=min(ink,.84h)+hot/(1+6.25h*hot);
                }
                else if (kind==LOUNGE_VINYL)
                {
                    ink=recordColor(i.uv.xy,i.axis.xyz,n,view,lamp,sky);
                    half3 reflected=reflectedRoom(i.room,reflect(-view,n),.34);
                    ink=sqrt(ink*ink+.048*reflected)*cartridgeShadow(i.room,n);
                }
                else
                {
                    if (kind==LOUNGE_ENAMEL) ink=1;
                    ink*=i.color.rgb*(1-.2*i.color.a);
                    half3 visibility=half3(1,saturate(8*dot(n,sky)),1);
                    if (i.light.x>0)
                    {
                        half4 baked=tex2D(_Bake,i.light);
                        half2 occlusion=max(half2(.5-baked.a,baked.a-.5),0);
                        half contact=saturate(1-2*dot(occlusion,_Furniture.xy));
                        ink*=2*baked.rgb*contact;
                        visibility=tex2D(_Visibility,i.light).rgb*contact*contact;
                    }
                    if (kind!=LOUNGE_OUTSIDE)
                    {
                        float2 grainUV=i.uv.xy;
                        if (kind==LOUNGE_SPINE) grainUV=float2(.561,.532)+i.panel.xy*i.panel.zw;
                        half3 surface=tex2D(_Detail,grainUV).rgb;
                        half3 tangent=i.axis.xyz;
                        half3 bitangent=cross(n,tangent)*i.axis.w;
                        half2 slope=surface.rg-.5;
                        if (kind==LOUNGE_ENAMEL) { slope*=.22; surface.b=.36; }
                        if (kind==LOUNGE_PAPER) slope*=.28;
                        half3 relief=normalize(n+slope.x*tangent+slope.y*bitangent);
                        ink=finishColor(ink,kind,surface.b,i.panel,i.room,visibility,n,relief,view,lamp,sky);
                    }
                    // Smooth roll-off on the varnish at the centre of the lamp pool.
                    half3 hot=max(ink-.79h,0);
                    ink=min(ink,.79h)+hot/(1+4.6h*hot);
                }
                #ifndef UNITY_COLORSPACE_GAMMA
                    ink=GammaToLinearSpace(ink);
                #endif
                return half4(ink,1);
            }
            ENDCG
        }
    }
}
