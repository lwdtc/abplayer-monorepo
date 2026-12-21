using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ABPlayer.Editor
{
    // Bake from the final atlas so the paint chips and the relief stay registered.
    // RG = tangent normal, B = small-scale cavity. Never keep CPU copies on Quest.
    static class LastBellMaps
    {
        public static void Bake(string folder)
        {
            string source = folder+"Roof.jpg", relief = folder+"Relief.png";
            if (!File.Exists(relief) || File.GetLastWriteTimeUtc(source)>File.GetLastWriteTimeUtc(relief))
                Relief(source,relief);
            Digits(folder+"Digits.png");
        }

        static void Save(Texture2D output,string path)
        {
            File.WriteAllBytes(path,output.EncodeToPNG());
            Object.DestroyImmediate(output);
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
        }

        // Project the actual set onto the roof once, not per eye at runtime.
        // RGB records shadows from the sun, the incoming comet and overhead.
        public static void Shadows(Mesh mesh,string path)
        {
            const int size=1024;
            var vertices=mesh.vertices;
            var triangles=mesh.GetTriangles(0);
            var uv=new System.Collections.Generic.List<Vector4>();
            mesh.GetUVs(1,uv);
            var pixels=new Color32[size*size];
            Vector2 Project(int index,Vector2 dir)
            {
                var p=vertices[index];
                return (new Vector2(p.x,p.z)-p.y*dir+Vector2.one*8)*(size/16);
            }
            float Cross(Vector2 a,Vector2 b) => a.x*b.y-a.y*b.x;
            void Raster(Vector2 dir, int channel)
            {
                for (int i=0;i<triangles.Length;i+=3)
                {
                    int first=triangles[i];
                    if (uv[first].x>=6) continue; // deck and moving objects
                    var a=Project(first,dir);
                    var b=Project(triangles[i+1],dir);
                    var c=Project(triangles[i+2],dir);
                    var lo=Vector2.Min(a,Vector2.Min(b,c));
                    var hi=Vector2.Max(a,Vector2.Max(b,c));
                    float area=Cross(b-a,c-a);
                    if (Mathf.Abs(area)<.001f) continue;
                    int x0=Mathf.Max(0,Mathf.FloorToInt(lo.x)), x1=Mathf.Min(size-1,Mathf.CeilToInt(hi.x));
                    int y0=Mathf.Max(0,Mathf.FloorToInt(lo.y)), y1=Mathf.Min(size-1,Mathf.CeilToInt(hi.y));
                    for(int y=y0;y<=y1;y++)
                        for(int x=x0;x<=x1;x++)
                        {
                            var delta=new Vector2(x+.5f,y+.5f)-a;
                            float s=Cross(delta,c-a)/area,t=Cross(b-a,delta)/area;
                            if(s>=0 && t>=0 && s+t<=1) pixels[y*size+x][channel]=255;
                        }
                }
            }
            Raster(new Vector2(-2.2f,2.51f),0);
            Raster(new Vector2(.24f,1.27f),1);
            Raster(Vector2.zero,2);
            var output=new Texture2D(size,size,TextureFormat.RGB24,false,true);
            output.SetPixels32(pixels);
            Save(output,path);
        }

        static void Relief(string source,string path)
        {
            var raw = new Texture2D(2,2,TextureFormat.RGB24,false,true);
            if (!raw.LoadImage(File.ReadAllBytes(source))) throw new InvalidDataException(source);
            int size = Mathf.Min(raw.width,2048);
            var luma = new float[size*size];
            for (int y=0; y<size; y++)
                for (int x=0; x<size; x++)
                    luma[y*size+x] = raw.GetPixelBilinear((x+.5f)/size,(y+.5f)/size).grayscale;
            Object.DestroyImmediate(raw);
            var pixels = new Color32[luma.Length];
            for (int y=0; y<size; y++)
                for (int x=0; x<size; x++)
                {
                    int i = y*size+x;
                    float H(int dx, int dy) => luma[Mathf.Clamp(y+dy,0,size-1)*size+Mathf.Clamp(x+dx,0,size-1)];
                    float gx = H(-1,0)-H(1,0) + .4f*(H(-3,0)-H(3,0));
                    float gy = H(0,-1)-H(0,1) + .4f*(H(0,-3)-H(0,3));
                    float cavity = luma[i] - .25f*(H(-4,0)+H(4,0)+H(0,-4)+H(0,4));
                    var n = new Vector3(gx,gy,.57f).normalized;
                    pixels[i] = new Color(.5f+.5f*n.x,.5f+.5f*n.y,Mathf.Clamp(1+1.7f*cavity,.42f,1));
                }
            var output = new Texture2D(size,size,TextureFormat.RGB24,false,true);
            output.SetPixels32(pixels);
            Save(output,path);
        }

        // One mesh draw, six digit quads. Bake just the four label glyphs. No
        // separate text canvas, runtime string formatting or font dependency.
        static void Digits(string path)
        {
            const string label = "距离撞击";
            var font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Resources/CatalogChinese.otf");
            font.RequestCharactersInTexture(label,88,FontStyle.Normal);
            var texture = font.material.mainTexture;
            var old = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(texture.width,texture.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var read = new Texture2D(rt.width,rt.height,TextureFormat.RGBA32,false,true);
            try
            {
                Graphics.Blit(texture,rt);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                read.Apply();
            }
            finally
            {
                RenderTexture.active = old;
                RenderTexture.ReleaseTemporary(rt);
            }
            var output = new Texture2D(1024,256,TextureFormat.RGB24,false,true);
            output.SetPixels32(new Color32[1024*256]);
            for (int i=0; i<label.Length; i++)
            {
                if (!font.GetCharacterInfo(label[i],out var glyph,88,FontStyle.Normal))
                    throw new InvalidDataException("Missing label glyph: "+label[i]);
                for (int y=0; y<glyph.glyphHeight; y++)
                    for (int x=0; x<glyph.glyphWidth; x++)
                    {
                        Vector2 uv = glyph.uvBottomLeft + (glyph.uvBottomRight-glyph.uvBottomLeft)*((x+.5f)/glyph.glyphWidth)
                            + (glyph.uvTopLeft-glyph.uvBottomLeft)*((y+.5f)/glyph.glyphHeight);
                        output.SetPixel(64+128*i-glyph.glyphWidth/2+x,192-glyph.glyphHeight/2+y,
                            Color.white*read.GetPixelBilinear(uv.x,uv.y).a);
                    }
            }
            Object.DestroyImmediate(read);
            // top, upper right, lower right, bottom, lower left, upper left, middle
            int[] masks = {63,6,91,79,102,109,125,7,127,111,64};
            for (int i=0; i<masks.Length; i++)
            {
                void Bar(int bit,int x,int y,bool vertical)
                {
                    if ((masks[i] & (1<<bit))==0) return;
                    for (int s=-20; s<=20; s++)
                        for (int t=-5; t<=5; t++)
                            if (Math.Abs(s)+Math.Abs(t)<=21)
                                output.SetPixel(i*80+x+(vertical?t:s),y+(vertical?s:t),Color.white);
                }
                Bar(0,40,112,false); Bar(1,64,88,true); Bar(2,64,40,true); Bar(3,40,16,false);
                Bar(4,16,40,true); Bar(5,16,88,true); Bar(6,40,64,false);
            }
            for (int y=0; y<128; y++)
                for (int x=0; x<80; x++)
                    if (Math.Abs(x-40)<11 && Math.Abs(Math.Abs(y-64)-22)<6)
                        output.SetPixel(880+x,y,Color.white);
            Save(output,path);
        }
    }
}
