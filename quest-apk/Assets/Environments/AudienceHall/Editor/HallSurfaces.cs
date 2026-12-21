using System;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using static UnityEngine.Mathf;

namespace ABPlayer.Editor
{
    internal static class HallSurfaces
    {
        // CC0 scans from https://polyhaven.com/a/<id>. Cloth by colormass,
        // walnut finish by Dimitrios Savva and Rico Cilliers. Keep the source
        // maps in Editor. Only the two packed textures are used on the headset.
        static readonly string[] Scans = { "wood_table_001", "rough_linen", "wool_boucle", "velour_velvet" };
        const int Size=1024, Tile=992, Border=(Size-Tile)/2;

        static Color32[] Read(AssetImportContext ctx,string stem,string suffix)
        {
            string file=AudienceImporter.Folder+"Editor/Scans/"+stem+"_"+suffix+".jpg";
            ctx.DependsOnSourceAsset(file);
            var texture=new Texture2D(2,2,TextureFormat.RGB24,false,true);
            try
            {
                if (!ImageConversion.LoadImage(texture,File.ReadAllBytes(file)) || texture.width!=Size || texture.height<256)
                    throw new InvalidDataException(file);
                return texture.GetPixels32();
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }

        internal static Texture2D Pack(string name,int size,Color32[] pixels,bool mipmaps)
        {
            var t=new Texture2D(size,size,TextureFormat.RGBA32,mipmaps,true)
            {
                name=name,wrapMode=TextureWrapMode.Clamp,
                filterMode=mipmaps?FilterMode.Trilinear:FilterMode.Bilinear, anisoLevel=mipmaps ? 3 : 1
            };
            t.SetPixels32(pixels);
            t.Apply(mipmaps,false);
            // Editor previews need a CPU-readable copy until the platform
            // compiler has encoded the final mip chain.
            if (EditorUserBuildSettings.activeBuildTarget==BuildTarget.Android)
                EditorUtility.CompressTexture(t,TextureFormat.ASTC_5x5,TextureCompressionQuality.Normal);
            t.Apply(false,true);
            return t;
        }

        public static void Create(AssetImportContext ctx,out Texture2D baseMap,out Texture2D detail)
        {
            int n=Size*2;
            var colour=new Color32[n*n];
            var normal=new Color32[n*n];
            for(int k=0;k<Scans.Length;k++)
            {
                var albedo=Read(ctx,Scans[k],"Diffuse");
                var normals=Read(ctx,Scans[k],"nor_gl");
                var arm=Read(ctx,Scans[k],"arm");
                if (normals.Length!=albedo.Length || arm.Length!=albedo.Length)
                    throw new InvalidDataException("Unequal scan dimensions for "+Scans[k]);
                int height=albedo.Length/Size;
                Vector3 mean=Vector3.zero;
                for(int i=0;i<albedo.Length;i+=13)
                {
                    var c=albedo[i];
                    mean+=new Vector3(c.r,c.g,c.b);
                }
                mean*=13f/albedo.Length;
                // Neutral dye retains the scanned grain without tinting the
                // auditorium blue or red. Vertex colours supply each finish.
                byte Ratio(byte a,float m) => (byte)Clamp(RoundToInt(128f*a/Max(1,m)),0,255);
                Parallel.For(0,Size,y=>
                {
                    int Wrap(int t,int extent) => (RoundToInt((t-Border)*(float)extent/Tile)+extent)%extent;
                    int row=Wrap(y,height)*Size;
                    int dest=(y+k/2*Size)*n+k%2*Size;
                    for(int x=0;x<Size;x++)
                    {
                        int i=row+Wrap(x,Size);
                        var c=albedo[i];
                        var v=normals[i];
                        colour[dest+x]=new Color32(Ratio(c.r,mean.x),Ratio(c.g,mean.y),Ratio(c.b,mean.z),arm[i].r);
                        normal[dest+x]=new Color32(v.r,v.g,arm[i].g,arm[i].b);
                    }
                });
            }
            baseMap=Pack("Scanned albedo and occlusion",n,colour,true);
            detail=Pack("Tangent normals, roughness and metal",n,normal,true);
        }
    }
}
