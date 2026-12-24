using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
namespace Japensou.NuclearOption.Type12Retro
{
    internal static class RetroKitVisual
    {
        private static bool reportedFailure;
        private static bool reportedAnimationFailure;
        private static readonly Dictionary<string,Material> materials=new Dictionary<string,Material>();
        private static bool atlasAttempted;
        private static Texture2D atlasAlbedo, atlasNormal;
        internal static GameObject Create(Transform parent, UnitDefinition definition)
        {
            try { return RetroKitModel.Build(parent,definition,key=>MaterialFor(key,definition)); }
            catch(Exception e)
            {
                var partial=parent!=null?parent.GetComponentInChildren<RetroKitModelTag>(true):null;
                if(partial!=null)UnityEngine.Object.Destroy(partial.gameObject);
                if(!reportedFailure)
                {
                    reportedFailure=true;
                    Type12RetroKitPlugin.Report("Retro kit visual unavailable; cargo registration and controller remain enabled: "+e.Message);
                }
                return null;
            }
        }
        private static Material MaterialFor(string key,UnitDefinition definition)
        {
            Material value;
            if(materials.TryGetValue(key,out value)&&value!=null)return value;
            Color color;
            switch(key)
            {
                case "olive":color=new Color(.23f,.28f,.20f);break;
                case "graphite":color=new Color(.075f,.09f,.10f);break;
                case "metal":color=new Color(.31f,.34f,.35f);break;
                case "amber":color=new Color(.90f,.48f,.10f);break;
                case "stencil":color=new Color(.83f,.82f,.70f);break;
                case "ceramic":color=new Color(.39f,.34f,.27f);break;
                case "nozzle":color=new Color(.025f,.028f,.032f);break;
                case "plumecore":color=new Color(1f,.92f,.72f);break;
                case "plumercs":color=new Color(.32f,.72f,1f,.6f);break;
                default:color=new Color(1f,.45f,.08f,.55f);break;
            }
            bool plume=key.StartsWith("plume");
            Shader shader=plume?Shader.Find("Universal Render Pipeline/Particles/Unlit"):Shader.Find("Universal Render Pipeline/Lit");
            if(shader==null)shader=Shader.Find("Universal Render Pipeline/Simple Lit")??Shader.Find("Standard");
            Material material=null;
            bool clonedDonor=false;
            if(shader!=null)material=new Material(shader);
            else if(definition!=null&&definition.unitPrefab!=null)
                foreach(var renderer in definition.unitPrefab.GetComponentsInChildren<Renderer>(true))
                    if(renderer.sharedMaterial!=null&&renderer.sharedMaterial.shader!=null)
                    {material=new Material(renderer.sharedMaterial);clonedDonor=true;break;}
            if(material==null)throw new InvalidOperationException("No loaded compatible shader or donor material");
            if(clonedDonor)
            {
                // An imported armour/camouflage material has no meaningful UVs
                // on this authored kit. Keep its supported shader, not its maps
                // or normal/alpha/emission feature switches.
                foreach(string property in material.GetTexturePropertyNames())
                    material.SetTexture(property,null);
                material.shaderKeywords=new string[0];
            }
            material.name="RDK12 "+key;
            material.enableInstancing=true;
            if (!plume)
            {
                LoadAtlas();
                if (atlasAlbedo != null)
                {
                    bool assigned = false;
                    foreach (string property in new[] { "_BaseMap", "_MainTex" })
                        if (material.HasProperty(property))
                        {
                            material.SetTexture(property, atlasAlbedo);
                            material.SetTextureScale(property, Vector2.one);
                            material.SetTextureOffset(property, Vector2.zero);
                            assigned = true;
                        }
                    if (assigned) color = Color.white;
                }
                if (key == "olive" && atlasNormal != null && material.HasProperty("_BumpMap"))
                {
                    material.SetTexture("_BumpMap", atlasNormal);
                    SetFloatIfPresent(material, "_BumpScale", 0.6f);
                    material.EnableKeyword("_NORMALMAP");
                }
            }
            if(material.HasProperty("_BaseColor"))material.SetColor("_BaseColor",color);
            if(material.HasProperty("_Color"))material.SetColor("_Color",color);
            if(material.HasProperty("_Metallic"))material.SetFloat("_Metallic",key=="metal"?.55f:0f);
            if(material.HasProperty("_Smoothness"))material.SetFloat("_Smoothness",key=="metal"?.38f:.16f);
            if(plume&&material.HasProperty("_EmissionColor"))
            {material.EnableKeyword("_EMISSION");material.SetColor("_EmissionColor",color*2f);}
            if(plume)ConfigurePlume(material);
            materials[key]=material;
            return material;
        }
        private static void LoadAtlas()
        {
            if (atlasAttempted) return;
            atlasAttempted = true;
            try
            {
                atlasAlbedo = ReadTexture("Type12RetroKit.atlas.albedo.png", false);
                atlasNormal = ReadTexture("Type12RetroKit.atlas.normal.png", true);
            }
            catch (Exception error)
            {
                Type12RetroKitPlugin.Report("Retro kit atlas unavailable: " + error.Message);
            }
        }

        private static Texture2D ReadTexture(string resource, bool linear)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (stream == null) throw new InvalidOperationException("Missing authored texture " + resource);
                using (var bytes = new MemoryStream())
                {
                    stream.CopyTo(bytes);
                    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
                    texture.name = resource;
                    texture.wrapMode = TextureWrapMode.Repeat;
                    texture.filterMode = FilterMode.Trilinear;
                    texture.anisoLevel = 2;
                    if (texture.LoadImage(bytes.ToArray(), true)) return texture;
                    UnityEngine.Object.Destroy(texture);
                    throw new InvalidDataException("Invalid authored texture " + resource);
                }
            }
        }
        private static void SetFloatIfPresent(Material material,string property,float value)
        {if(material.HasProperty(property))material.SetFloat(property,value);}
        private static void ConfigurePlume(Material material)
        {
            // URP particles/Lit premultiplied transparency. The Standard-mode
            // fallback uses the equivalent Transparent mode. Vertex alpha from
            // LineRenderer can now fade to zero rather than drawing opaque rods.
            SetFloatIfPresent(material,"_Surface",1f);
            SetFloatIfPresent(material,"_Blend",1f);
            SetFloatIfPresent(material,"_Mode",3f);
            SetFloatIfPresent(material,"_AlphaClip",0f);
            SetFloatIfPresent(material,"_Cutoff",0f);
            SetFloatIfPresent(material,"_SrcBlend",(float)UnityEngine.Rendering.BlendMode.One);
            SetFloatIfPresent(material,"_DstBlend",(float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            SetFloatIfPresent(material,"_SrcBlendAlpha",(float)UnityEngine.Rendering.BlendMode.One);
            SetFloatIfPresent(material,"_DstBlendAlpha",(float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            SetFloatIfPresent(material,"_ZWrite",0f);
            material.DisableKeyword("_ALPHATEST_ON");
            material.DisableKeyword("_ALPHABLEND_ON");
            material.DisableKeyword("_ALPHAMODULATE_ON");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            material.SetOverrideTag("RenderType","Transparent");
            material.renderQueue=(int)UnityEngine.Rendering.RenderQueue.Transparent;
            material.SetShaderPassEnabled("ShadowCaster",false);
            material.SetShaderPassEnabled("DepthOnly",false);
        }
        internal static void ShowThrust(GameObject root,Vector3 acceleration,Vector3 angularAcceleration,float age)
        {
            if(root==null)return;
            RetroKitModelTag tag=null;
            try
            {
                tag=root.GetComponent<RetroKitModelTag>();
                if(tag!=null&&tag.enabled)RetroKitModel.Show(tag,acceleration,angularAcceleration,age);
            }
            catch(Exception e)
            {
                // This root contains only cosmetics. Never disable the vehicle
                // or RetroLandingController when a cloned socket/reference fails.
                if(tag!=null)
                {
                    tag.enabled=false;
                    foreach(var renderer in tag.GetComponentsInChildren<Renderer>(true))
                        if(renderer!=null)renderer.enabled=false;
                    tag.gameObject.SetActive(false);
                }
                if(!reportedAnimationFailure)
                {
                    reportedAnimationFailure=true;
                    Type12RetroKitPlugin.Report("Retro kit animation disabled; physics controller remains enabled: "+e.Message);
                }
            }
        }
    }
}
