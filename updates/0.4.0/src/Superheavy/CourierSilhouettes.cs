using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Japensou.NuclearOption.Superheavy
{
    // Render the actual carried meshes, including non-readable meshes. No scene
    // objects, cameras or material changes. One small readback per distinct model.
    internal sealed class CourierSilhouettes
    {
        readonly Dictionary<UnitDefinition,Sprite> cache=new Dictionary<UnitDefinition,Sprite>();
        Material material;
        internal void Release(){
            foreach(var s in cache.Values)if(s){Object.Destroy(s.texture);Object.Destroy(s);}
            cache.Clear();
            if(material)Object.Destroy(material);
            material=null;
        }
        const int W=256,H=128;
        internal Sprite Get(UnitDefinition u){
            if(cache.TryGetValue(u,out var result))return result;
            cache[u]=null;
            if(!u.unitPrefab||SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null)return null;
            if(!material){
                const string name="Universal Render Pipeline/Unlit";
                var shader=Shader.Find(name)??Resources.FindObjectsOfTypeAll<Shader>().FirstOrDefault(s=>s&&s.name==name);
                if(!shader)return null;
                material=new Material(shader);
                material.SetFloat("_Cull",0);material.SetColor("_BaseColor",Color.white);
            }
            var root=u.unitPrefab.transform;
            var rt=RenderTexture.GetTemporary(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var old=RenderTexture.active;
            Texture2D tex=null;
            try{
                using(var draw=new CommandBuffer()){
                    draw.SetRenderTarget(rt);
                    draw.ClearRenderTarget(true,true,Color.clear);
                    float half=Mathf.Max(u.length*.25f,u.width*.5f)*1.05f;
                    var view=Matrix4x4.identity;
                    view.SetRow(0,new Vector4(0,0,-1,0));
                    view.SetRow(1,new Vector4(-1,0,0,0));
                    view.SetRow(2,new Vector4(0,1,0,-50));
                    var meshes=new List<(Mesh mesh,Matrix4x4 matrix)>();
                    foreach(var f in root.GetComponentsInChildren<MeshFilter>(false)){
                        var mesh=f.sharedMesh;
                        if(!mesh||!f.TryGetComponent<MeshRenderer>(out var r)||!r.enabled||
                            !r.sharedMaterial||r.sharedMaterial==GameAssets.i.LoDMat||f.gameObject.layer==PhysicsLayers.GrassBlockerProxy)continue;
                        var m=root.worldToLocalMatrix*f.transform.localToWorldMatrix;
                        meshes.Add((mesh,m));
                    }
                    // Project height bands so the turret, cab and tracks remain distinct at HUD size.
                    var block=new MaterialPropertyBlock();
                    for(int band=0;band<12;band++){
                        if(band!=0)draw.ClearRenderTarget(true,false,Color.clear);
                        float top=band==0?100:50+u.spawnOffset.y-u.height*(band/12f);
                        draw.SetViewProjectionMatrices(view,Matrix4x4.Ortho(-2*half,2*half,-half,half,.01f,top));
                        int index=0;
                        foreach(var pair in meshes){
                            for(int sub=0;sub<pair.mesh.subMeshCount;sub++){
                                float gray=.10f+.052f*band+.046f*((index++)%5);
                                block.SetColor("_BaseColor",new Color(gray,gray,gray,1));
                                draw.DrawMesh(pair.mesh,pair.matrix,material,sub,0,block);
                            }
                        }
                    }
                    Graphics.ExecuteCommandBuffer(draw);
                }
                RenderTexture.active=rt;
                tex=new Texture2D(W,H,TextureFormat.RGBA32,false,true){wrapMode=TextureWrapMode.Clamp};
                tex.ReadPixels(new Rect(0,0,W,H),0,0,false);
                var pixels=tex.GetPixels32();
                int solid=0;var raw=(Color32[])pixels.Clone();
                for(int i=0;i<pixels.Length;i++)if(pixels[i].a>32){
                    solid++;
                    bool edge=i<W||i>=pixels.Length-W||i%W==0||i%W==W-1||pixels[i-1].a==0||pixels[i+1].a==0||pixels[i-W].a==0||pixels[i+W].a==0;
                    bool seam=!edge&&(Mathf.Abs(raw[i].r-raw[i+1].r)>10||Mathf.Abs(raw[i].r-raw[i+W].r)>10);
                    byte v=edge?(byte)255:seam?(byte)235:(byte)Mathf.Clamp(raw[i].r,50,218);
                    pixels[i]=new Color32(v,v,v,255);
                }
                if(solid<W*H*.04f||solid>=W*H*.98f)return null;
                tex.SetPixels32(pixels);tex.Apply(false,true);
                result=Sprite.Create(tex,new Rect(0,0,W,H),Vector2.one*.5f,100,0,SpriteMeshType.FullRect);
                return cache[u]=result;
            }
            finally{
                RenderTexture.active=old;RenderTexture.ReleaseTemporary(rt);
                if(!result&&tex)Object.Destroy(tex);
            }
        }
    }
}


