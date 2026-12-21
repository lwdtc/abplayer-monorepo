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
            // Each ring gives the height, lateral radius, depth radius and forward
            // centre of a cross section. Stitch and shade in the same coordinate system
            // as the rest of the room, including the baked seat-to-coat occlusion.
            void Figure(Surface surface,int sides,float wave,params (float y,float x,float r,float z)[] rings)
            {
                int first=pos.Count;
                Vector3 Point(int i,int j)
                {
                    var r=rings[Clamp(j,0,rings.Length-1)];
                    float a=i*2*PI/sides;
                    float dx=Sin(a),dz=Cos(a);
                    float k=1+wave*(.47f*Sin(5*a+5*r.y)+.32f*Sin(9*a+2*r.y)+.24f*Sin(a*3-r.y));
                    return new Vector3(r.x*dx*k,r.y,r.z+dz*r.r*k);
                }
                for(int j=0;j<rings.Length;j++)
                for(int i=0;i<=sides;i++)
                {
                    Vector3 p=Point(i,j);
                    var n=Cross(Point(i+1,j)-Point(i-1,j),Point(i,j+1)-Point(i,j-1)).normalized;
                    Put(p,n,new Vector2(.71f*i/sides,p.y),surface);
                }
                Stitch(first,sides,rings.Length-1);
            }

            void Viewers()
            {
                Places((x,y,z,row,seat)=>
                {
                    float phase=Between(0,PI*2);
                    int style=seat>=0 ? (seat*7+3)%10 : variety.Next(10);
                    bool near=row<4 && Abs(x)<3.72f;
                    bool longHair=style is 1 or 2 or 4 or 7 or 9;
                    float h=1.32f + (seat>=0 ? Between(-.032f,.009f) : Between(-.056f,.041f));
                    float lean=Between(-.069f,.066f);
                    float turn=-x*2.72f+Between(-6.1f,6.1f);
                    var coat=new Surface(variety.Next(8) switch
                    {
                        0=>0x544c42,1=>0x373d43,2=>0x43413e,3=>0x4a4946,
                        4=>0x3b3633,5=>0x373538,6=>0x454040,_=>0x2d2c2b
                    },1.04f);
                    var skin=new Surface(style%3==0?0x704b38:0x604231,.09f);
                    var hair=new Surface(style switch
                    {
                        2 or 5=>0x312722,1 or 8=>0x231e1b,6=>0x3e3731,_=>0x191717
                    },.33f);
                    var at=new Vector3(x,y,z);
                    void Bind(float weight,float sheen)
                    {
                        while(cues.Count<pos.Count) cues.Add(new Vector4(sheen,seat,weight,phase));
                    }
                    int sides=near?20:13;

                    // The thighs rest on the cushion. The bottom of the back and the feet
                    // can be seen through the aisle gaps, in particular when leaning over.
                    Move(at,turn*.24f);
                    var legs=new Surface(0x252629,.77f);
                    if(Abs(x)>2.72f || row==1)
                    {
                        var rest=placement;
                        for(int s=-1;s<=1;s+=2)
                        {
                            placement=rest*Matrix4x4.Translate(new Vector3(.108f*s,0,0));
                            Figure(legs,8,0,(.055f,.062f,.069f,.59f),(.192f,.07f,.067f,.565f),
                                (.363f,.086f,.083f,.546f),(.515f,.097f,.104f,.507f),
                                (.623f,.103f,.288f,.295f),(.695f,.089f,.262f,.291f),(.704f,.018f,.166f,.214f));
                            Figure(Trim,8,0,(.01f,.083f,.151f,.674f),(.081f,.089f,.15f,.673f),
                                (.13f,.068f,.076f,.595f),(.138f,.026f,.025f,.594f));
                        }
                        placement=rest;
                    }
                    Bind(0,.18f);
                    // Shoulders taper into an offset neck. The height, slope and forward
                    // lean vary independently to keep adjacent silhouettes distinct.
                    float w=Between(.208f,.244f)-(longHair?.011f:0);
                    float shrug=Between(-.017f,.024f);
                    Figure(coat,near?18:12,.049f,(.53f,.155f,.088f,.058f),(.652f,.185f,.145f,.056f),
                        (h-.442f,w,.136f,.026f),(h-.36f,w+.009f,.142f,0),
                        (h-.316f+shrug,w-.006f,.123f,0),(h-.279f+shrug,w*.71f,.107f,lean*.36f),
                        (h-.245f,.097f,.081f,lean*.63f),(h-.236f,.058f,.066f,lean*.68f));
                    if(near || Abs(x)>2.86f)
                    {
                        var rest=placement;
                        for(int s=-1;s<=1;s+=2)
                        {
                            placement=rest*Matrix4x4.Translate(new Vector3((w-.012f)*s,0,0));
                            Figure(coat,8,.031f,(.654f,.052f,.087f,.08f),(.724f,.071f,.107f,.062f),
                                (h-.42f,.069f,.096f,.021f),(h-.346f,.057f,.072f,.006f),
                                (h-.32f+shrug,.021f,.052f,.005f));
                        }
                        placement=rest;
                    }
                    Bind(.19f,.59f);
                    if(style%3==0)
                    {
                        Figure(coat,near?18:10,.10f,(h-.389f,.125f,.102f,-.045f),
                            (h-.324f,.18f,.117f,-.054f),(h-.28f,.181f,.137f,-.019f),
                            (h-.231f,.13f,.11f,-.017f),(h-.235f,.077f,.067f,-.017f));
                    }
                    else
                        Figure(coat,12,.068f,(h-.282f,.137f,.102f,0),(h-.247f,.106f,.085f,0),
                            (h-.222f,.094f,.081f,0),(h-.224f,.072f,.057f,0));
                    Bind(.35f,.72f);

                    Move(at+new Vector3(Between(-.027f,.027f),h,lean),turn,Between(-7,9),Between(-9,8));
                    Figure(skin,12,.009f,(-.284f,.067f,.064f,-.004f),(-.197f,.057f,.065f,0),
                        (-.17f,.071f,.078f,.012f),(-.127f,.084f,.094f,.016f),
                        (-.081f,.087f,.094f,.009f),(-.046f,.069f,.08f,.004f),(-.021f,.016f,.032f,0));
                    if(!longHair)
                    {
                        var rest=placement;
                        for(int s=-1;s<=1;s+=2)
                        {
                            placement=rest*Matrix4x4.Translate(s*right*.085f);
                            Figure(skin,7,0,(-.187f,.005f,.008f,0),(-.162f,.014f,.016f,-.006f),
                                (-.134f,.016f,.022f,-.012f),(-.124f,.003f,.007f,-.011f));
                        }
                        placement=rest;
                    }
                    Bind(.82f,.13f);

                    float width=Between(.092f,.104f);
                    float lift=style is 3 or 8 ? .017f : 0;
                    if(longHair)
                    {
                        float hem=style is 2 or 7 ? -.384f : -.24f;
                        Figure(hair,sides,.083f,(hem,.086f,.049f,-.097f),(hem+.023f,.119f,.067f,-.075f),
                            (-.194f,.113f,.096f,-.042f),(-.127f,.106f,.118f,-.014f),(-.074f,.099f,.118f,-.009f),
                            (-.04f,.084f,.096f,-.007f),(-.014f,.057f,.069f,-.007f),(.001f,.014f,.015f,-.01f),(.002f,0,0,-.01f));
                    }
                    else
                    {
                        Figure(hair,sides,style==3?.116f:.054f,(-.223f,.048f,.026f,-.048f),
                            (-.181f,.078f,.055f,-.05f),(-.133f,width*.94f,.11f,-.015f),
                            (-.092f,width,.12f,-.006f),(-.057f,width*.954f,.116f,-.005f),
                            (-.023f+lift,width*.826f,.091f,.004f),(-.003f+lift,.044f,.051f,.004f),
                            (.004f+lift,.008f,.012f,0),(.005f+lift,0,0,0));
                    }
                    if(style is 1 or 5 or 9)
                    {
                        placement*=Matrix4x4.Translate(new Vector3(.015f,-.138f,-.132f));
                        if(style==9)
                            Figure(hair,11,.069f,(-.218f,.014f,.029f,-.059f),(-.127f,.052f,.046f,-.028f),
                                (-.043f,.044f,.038f,-.012f),(.008f,.025f,.037f,0),(.021f,.022f,.036f,0));
                        else
                            Figure(hair,12,.057f,(-.065f,.023f,.019f,0),(-.036f,.061f,.05f,-.016f),
                                (0,.065f,.054f,-.019f),(.04f,.055f,.049f,-.011f),(.058f,.014f,.016f,-.009f));
                    }
                    Bind(1,1);
                    Move();
                });
            }
        }
    }
}
