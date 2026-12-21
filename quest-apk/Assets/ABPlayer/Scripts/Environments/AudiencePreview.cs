#if UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace ABPlayer
{
    public static class AudiencePreview
    {
        // The same two stand-ins as ScreeningPreview. No demo film, extra
        // materials or source-scene assets are serialized into the package.
        public static void WithFilm(Camera camera, FixedVenueAdapter seat, string id, Action capture)
        {
            var descriptor=VirtualEnvironmentCatalog.LoadOrCreateFallback().FindById(id);
            var scene=camera.gameObject.scene;
            var movie=RenderTexture.GetTemporary(1920,1080,24,RenderTextureFormat.ARGB32);
            var mat=new Material(Shader.Find("Unlit/Texture")) { mainTexture=movie };
            var original=seat.panel.sharedMaterials;
            var eye=camera.transform.position;
            var old=RenderTexture.active;
            GameObject standIn=null;
            try
            {
                seat.room.enabled=false;
                standIn=Object.Instantiate(EnvironmentContent.EditorPrefab(descriptor));
                SceneManager.MoveGameObjectToScene(standIn,scene);
                camera.transform.SetPositionAndRotation(Vector3.up*1.55f,Quaternion.identity);
                camera.aspect=16f/9;
                camera.fieldOfView=id=="obsidian-lake" ? 70 : 57;
                camera.farClipPlane=1500;
                camera.targetTexture=movie;
                camera.Render();
                camera.targetTexture=null;
                standIn.SetActive(false);
                camera.transform.position=eye;
                seat.room.enabled=true;
                seat.panel.sharedMaterial=mat;
                seat.panel.enabled=true;
                EnvironmentFilmLight.AudienceFrame(movie,seat.panel.transform,capture);
            }
            finally
            {
                camera.targetTexture=null;
                RenderTexture.active=old;
                camera.transform.position=eye;
                seat.room.enabled=true;
                seat.panel.enabled=false;
                seat.panel.sharedMaterials=original;
                if (standIn) Object.DestroyImmediate(standIn);
                Object.DestroyImmediate(mat);
                RenderTexture.ReleaseTemporary(movie);
            }
        }
    }

    internal sealed partial class EnvironmentFilmLight
    {
        internal static void AudienceFrame(Texture movie,Transform screen,Action capture)
        {
            var light=new EnvironmentFilmLight();
            try
            {
                if (!light.Prepare()) throw new InvalidOperationException("Film light unavailable");
                light.Filter(movie,true,0,false,Vector4.one,Vector4.zero,Vector2.one,false,true);
                light.Bind(screen.position,screen.right*screen.localScale.x*.5f,
                    screen.up*screen.localScale.y*.5f,.85f,0);
                capture();
            }
            finally { light.Dispose(); }
        }
    }
}
#endif
