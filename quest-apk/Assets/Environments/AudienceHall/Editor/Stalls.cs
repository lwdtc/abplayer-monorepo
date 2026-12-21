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
            const float Rake=1.235f;
            static float RowDepth(int row) => AudienceHall.RowZ+(row-3)*Rake;
            static float FloorAt(float z)
            {
                if (z<RowDepth(1)-.56f) return 0;
                int row=Clamp(1+FloorToInt((z-RowDepth(1)+.56f)/Rake),1,6);
                return row switch { 1=>-.85f, 2=>-1.124f, 3=>-1.345f, 4=>-1.788f, 5=>-2.226f, _=>-2.438f };
            }

            void Places(System.Action<float,float,float,int,int> make)
            {
                for(int row=1;row<=5;row++)
                {
                    float z=RowDepth(row);
                    float y=FloorAt(z);
                    bool offset=row%2==0;
                    for(int i=0;i<(offset?9:10);i++)
                    {
                        float x=AudienceHall.SeatX(i)+(offset?.36f:0);
                        make(x,y,z,row,row==3?i:-1);
                    }
                    for(int side=-1;side<=1;side+=2)
                        for(int j=0;j<3;j++) make(side*(4.948f+j*.72f),y,z,row,-1);
                }
            }

            void Stalls()
            {
                // A carpeted cross aisle behind the sofa. Split each rise at the aisles.
                float start=RowDepth(1)-.56f;
                Block(0,-.52f,(Rear+start)*.5f,15.18f,1.04f,start-Rear,Pile,0,.31f);
                for(int row=1;row<=6;row++)
                {
                    float z=RowDepth(row);
                    float y=FloorAt(z), near=z-.56f, far=row==6 ? 10.66f : near+Rake;
                    float rise=FloorAt(near-.09f)-y;
                    Block(0,y-.489f,(near+far)*.5f,15.21f,.978f,far-near,Pile,0,.36f);
                    for(int s=-1;s<=1;s+=2)
                    {
                        Block(7.18f*s,y+.088f,(near+far)*.5f,.114f,.169f,far-near,Walnut,.004f,.4f);
                        Block(7.101f*s,y+.116f,(near+far)*.5f,.053f,.016f,far-near,Marker);
                        int steps=CeilToInt(rise/.19f);
                        for(int i=0;i<steps;i++)
                        {
                            var edge=new Vector3(s*4.107f,y+rise*(1-(float)i/steps),near+i*.249f);
                            if (i>0) Block(edge.x,(edge.y+y)*.5f,edge.z-.125f,1.018f,edge.y-y,.25f,Pile);
                            Block(edge.x,edge.y-.008f,edge.z,1.016f,.024f,.041f,Iron);
                            Block(edge.x,edge.y-.006f,edge.z+.014f,.839f,.015f,.028f,Marker);
                        }
                    }
                }
                Places((x,y,z,row,speaker)=>
                {
                    bool close=row<3 && Abs(x)<3.5f;
                    Move(new(x,y,z));
                    Block(0,.212f,.093f,.435f,.395f,.491f,Trim);
                    Block(0,.454f,.101f,.565f,.163f,.579f,Felt,.048f);
                    Block(.346f,.544f,.128f,.123f,.282f,.639f,Walnut);
                    Block(.346f,.699f,.128f,.13f,.075f,.655f,Charcoal,.028f);
                    // A recessed timber shell and a rolled upholstered headrest. Their
                    // backs receive occlusion from the adjacent armrests and shoulders.
                    Move(new(x,y+.718f,z-.19f),0,-10);
                    Block(0,0,0,.588f,.644f,.158f,Felt,.066f,close?.127f:.24f,.017f);
                    Block(0,-.065f,-.067f,.574f,.51f,.082f,Walnut,.036f,close?.15f:.34f,.006f);
                    if (close)
                    {
                        Block(0,.137f,-.113f,.162f,.036f,.006f,Trim,.003f);
                        Block(0,.137f,-.117f,.08f,.005f,.002f,Brass);
                    }
                    Move();
                });
            }

            void BoxSeat()
            {
                // A short chaise below the viewer, away from the line to the first row.
                Block(0,.221f,-.069f,3.572f,.39f,1.153f,Charcoal,.063f,.178f);
                for(int i=-1;i<=1;i++)
                {
                    Cushion(i*1.13f,.415f,-.01f,1.113f,.22f,.989f,Linen,false);
                    Move(new(i*1.13f,.763f,-.566f),0,-13);
                    Cushion(0,0,0,1.113f,.915f,.29f,Linen,true);
                    Move();
                }
                for(int s=-1;s<=1;s+=2)
                {
                    Block(s*1.794f,.435f,-.02f,.239f,.569f,1.22f,Linen,.097f,.134f,.011f);
                    Move(new(1.319f*s,.737f,-.144f),-s*21,-12,9*s);
                    Cushion(0,0,0,.612f,.542f,.235f,s==1 ? Felt : new Surface(0x9a8e80,.85f),true);
                    Move(new(2.092f*s,0,.169f));
                    Spin(zero,up,Iron,32,(.237f,.003f),(.23f,.03f),(.03f,.044f),(.033f,.615f),(.238f,.639f));
                    Spin(zero,up,Walnut,48,(.297f,.636f),(.305f,.648f),(.305f,.681f),(.298f,.689f),(0,.689f));
                    Spin(zero,up,Brass,48,(.306f,.672f),(.306f,.676f));
                    if(s==1)
                    {
                        Spin(zero,up,Charcoal,32,(.108f,.689f),(.11f,.7f),(0,.7f));
                        Spin(zero,up,Pearl,36,(.038f,.7f),(.049f,.712f),(.052f,.809f),(.049f,.812f),(.046f,.811f),(.043f,.749f));
                        Spin(zero,up,new Surface(0x342421,0,.62f),36,(.046f,.79f),(0,.79f));
                        Cord(Pearl,.007f,23,t=>new Vector3(-.048f-.047f*Sin(PI*t),.756f+.031f*Cos(PI*t),0),forward);
                    }
                    else
                    {
                        Block(0,.705f,0,.26f,.031f,.18f,Wool,.005f);
                        Block(0,.726f,.007f,.258f,.009f,.18f,Walnut,.002f);
                        Block(0,.75f,.021f,.061f,.032f,.187f,Trim,.011f);
                        Spin(new(0,.765f,.087f),up,Brass,16,(.022f,0),(.022f,.004f),(.016f,.004f));
                    }
                    Move();
                }
                int first=pos.Count;
                Move(new(.014f,0,1.147f),-3);
                Block(0,.121f,0,1.857f,.164f,.68f,Trim,.042f,.144f);
                Block(0,.26f,0,1.981f,.28f,.756f,Felt,.097f,.109f,.016f);
                Cushion(0,.403f,0,2.004f,.216f,.777f,Linen,false);
                Throw(1);
                for(int i=first;i<pos.Count;i++) pos[i]+=back*.188f;
                Move();
            }
        }
    }
}
