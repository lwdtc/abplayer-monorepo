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
            const float SideWall=7.62f, Soffit=7.62f, Rear=-2.46f;
            static readonly Surface Linen=new(0xc6c1b7,1.12f), Felt=new(0x777579,.84f),
                Charcoal=new(0x4c4a49,1.12f), Pile=new(0x84817e,1.37f), Walnut=new(0x63564b,-1,.24f);

            void House()
            {
                // A raked screening room. All dimensions, including the fabric repeats,
                // driver surrounds and lights, are in the same metres as the listening box.
                Plane(new(0,Soffit,4.09f),right*15.3f,forward*13.14f,Wool,.30f);
                Plane(new(0,2.48f,10.64f),right*15.3f,down*10.47f,Ash,.33f);
                Plane(new(0,3.71f,Rear),right*15.3f,up*7.84f,Charcoal,.32f);

                // Long absorptive rafts with shadow gaps and a concealed linear wash.
                for(int i=-3;i<=3;i++)
                    Block(i*1.561f,7.498f,3.69f,1.526f,.202f,11.59f,
                        new Surface(i==0 ? 0xcbc9c4 : 0xbdbbb6,.72f),.038f,.42f);
                for (int s=-1;s<=1;s+=2)
                {
                    Plane(new(s*SideWall,2.51f,4.1f),forward*(s*13.16f),up*10.5f,Trim,.36f);
                    Block(s*6.812f,7.35f,4.1f,1.621f,.55f,13.1f,Linen,.035f,.37f);
                    Block(s*5.962f,7.128f,4.1f,.102f,.205f,13.1f,Walnut,.014f);
                    Block(s*5.875f,7.237f,4.1f,.129f,.034f,13.1f,Cove,.008f);
                    Block(s*6.28f,7.064f,4.08f,.145f,.036f,13.04f,Iron);
                    for (int k=0;k<6;k++)
                    {
                        var p=new Vector3(6.28f*s,7.035f,-1.42f+k*2.11f);
                        Spin(p,down,Iron,20,(.115f,0),(.096f,.012f),(.061f,.012f),(.051f,0));
                        Spin(p,down,Lamp,16,(.052f,.002f),(0,.002f));
                    }
                    for(int j=0;j<9;j++)
                    {
                        float z=-1.721f+1.421f*j;
                        float floor=FloorAt(z);
                        float lower=floor-.33f, joint=1.39f+floor*.4f;
                        Block(s*7.524f,(lower+7.04f)*.5f,z,.13f,7.04f-lower,1.41f,Walnut);
                        if (j%2==0)
                        {
                            // Vertical, rounded felt blades.
                            Grid(60,30,(u,v)=>new Vector3(s*(7.438f-.108f*Pow(.5f+.5f*Cos(20*PI*u),.6f)),
                                Lerp(lower,7.027f,v),z+1.398f*(u-.5f)),left*s,2.78f,7.03f-lower,Felt);
                        }
                        else
                        {
                            for(int t=0;t<3;t++)
                            {
                                float a=t==0 ? lower : t==1 ? joint : 4.71f;
                                float b=t==0 ? joint : t==1 ? 4.71f : 7.026f;
                                Block(s*7.369f,(a+b)*.5f,z,.24f,b-a-.018f,1.401f,Wool,.056f,.218f,.018f);
                            }
                            var lamp=new Vector3(s*7.19f,3.251f,z);
                            Move(lamp);
                            Block(0,0,0,.079f,1.687f,.221f,Iron,.018f);
                            Block(-s*.045f,0,0,.071f,1.65f,.148f,Brass,.013f);
                            Block(-s*.083f,0,0,.056f,1.532f,.124f,Lamp,.023f);
                            Move();
                        }
                    }
                    // Full-height folds keep the black masking reveal in shadow.
                    Vector3 Pleat(float u,float v)
                    {
                        float phase=u*PI*12+.27f*Sin(9*u+v*2)+.18f*(1-v)*Sin(18*u);
                        float depth=.136f*Cos(phase)+.031f*Cos(2*phase+.2f);
                        return new Vector3(s*(5.594f+1.97f*u-.044f*(1-v)*Cos(6*u)),
                            -.994f+8.05f*v+.014f*Cos(phase)*(1-v),10.245f+depth*(1.24f-.29f*v)-.071f*Pow(1-v,5));
                    }
                    Grid(109,37,Pleat,back,4.42f,8.04f,Velvet);
                    Cord(Ash,.005f,106,t=>Pleat(t,.011f)+back*.006f,up,4);
                }

                // The room continues behind the last row, with paired sound locks,
                // timber doors, panic bars and a recessed projection port.
                for(int i=-7;i<=7;i++)
                {
                    if(Abs(i)==5) continue;
                    Block(i*.966f,1.575f,-2.363f,.951f,3.15f,.172f,Abs(i)%2==0?Felt:Linen,.048f,.244f);
                }
                for(int s=-1;s<=1;s+=2)
                {
                    float x=s*4.83f;
                    Block(x,1.59f,-2.343f,.95f,3.18f,.17f,Iron);
                    Block(x,1.164f,-2.251f,.923f,2.328f,.106f,Walnut,.012f,.13f);
                    Block(x,1.047f,-2.166f,.79f,.089f,.089f,Iron,.016f);
                    Block(x-.301f*s,1.071f,-2.116f,.047f,.296f,.054f,Brass,.012f);
                    Block(x,2.51f,-2.232f,.43f,.055f,.086f,Marker);
                    Block(3.291f*s,3.856f,-2.331f,6.381f,1.376f,.21f,Felt,.04f,.32f);
                }
                Block(0,3.67f,-2.166f,1.54f,.79f,.334f,Iron,.044f,.26f);
                Block(0,3.67f,-1.99f,1.41f,.664f,.03f,new Surface(0x202227,0,.74f));
                Spin(new(0,3.68f,-1.955f),forward,Iron,32,(.174f,-.035f),(.172f,.026f),(.109f,.035f),(.095f,0));
                Spin(new(0,3.68f,-1.955f),forward,new Surface(0x353a44,0,.89f),32,(.095f,.006f),(0,.017f));
                ProjectionWall();
            }

            void ProjectionWall()
            {
                var centre=AudienceHall.Centre;
                float w=FixedVenueAdapter.Width*AudienceHall.Scale, h=FixedVenueAdapter.Height*AudienceHall.Scale;
                Block(0,centre.y,10.147f,w+.505f,h+.505f,.23f,Trim,.038f,.42f);
                // Passive off-white projection fabric is still visible with the projector off.
                Plane(centre+forward*.018f,right*(w+.023f),down*(h+.023f),new Surface(0xe9e8e5,.19f),.132f);
                for(int s=-1;s<=1;s+=2)
                {
                    Block(0,centre.y+s*(h*.5f+.093f),10.026f,w+.372f,.186f,.067f,Trim,.012f,.22f);
                    Block(s*(w*.5f+.093f),centre.y,10.026f,.186f,h,.067f,Trim,.012f,.22f);
                }
                Block(0,7.107f,10.033f,14.742f,.361f,1.03f,Ash,.04f,.392f);
                Block(0,6.912f,9.722f,11.251f,.036f,.082f,Cove,.009f);
                // Oak stage with a shadow line and the centre-channel baffle.
                Block(0,-1.76f,9.74f,15.3f,1.524f,1.935f,Walnut,.029f,.34f);
                Block(0,-.941f,9.741f,15.28f,.121f,1.987f,Pile,.03f,.194f);
                Block(0,-1.055f,8.757f,14.75f,.023f,.054f,Marker);
                Block(0,-.549f,9.982f,10.97f,.582f,.883f,Walnut,.037f,.35f);
                Block(0,-.224f,9.983f,11.09f,.092f,.955f,new Surface(0xb2ada5,0,.13f),.021f,.202f);
                Block(0,-.754f,9.531f,10.76f,.024f,.062f,Marker);
                for(int i=-56;i<=56;i++) Block(i*.096f,-.475f,9.511f,.067f,.387f,.071f,OakGrey);
                Move(new(0,.083f,9.463f));
                Block(0,0,.312f,2.054f,.508f,.608f,Iron,.039f,.156f);
                Driver(0,0,.13f);
                Driver(-.58f,0,.205f);
                Driver(.58f,0,.205f);
                Move();
                for(int s=-1;s<=1;s+=2)
                {
                    // The same rolled suspension, paper cone and polished metal rim as
                    // the smaller monitors of the original listening room.
                    Move(new Vector3(6.016f*s,-.873f,9.098f),s*22);
                    Block(0,.048f,.341f,.868f,.095f,.901f,Iron,.022f,.216f);
                    Block(0,1.454f,.449f,.764f,2.716f,.829f,Pearl,.067f,.162f);
                    Block(0,1.454f,.029f,.702f,2.646f,.099f,new Surface(0x343437,0,.18f),.042f,.137f);
                    placement*=Matrix4x4.Translate(back*.026f);
                    Driver(0,2.48f,.133f);
                    Driver(0,1.978f,.282f);
                    Driver(0,1.289f,.282f);
                    Driver(0,.602f,.282f);
                    Block(0,.21f,0,.122f,.022f,.015f,Brass);
                    Move();
                }
            }
        }
    }
}
