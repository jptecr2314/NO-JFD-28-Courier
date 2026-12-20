using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Japensou.NuclearOption.Assets;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Japensou.NuclearOption.Superheavy
{
    internal static class SuperheavyCargoIcons
    {
        private static readonly Dictionary<UnitDefinition,Sprite> Icons=new Dictionary<UnitDefinition,Sprite>();
        private static readonly Dictionary<WeaponMount,WeaponInfo> Infos=new Dictionary<WeaponMount,WeaponInfo>();
        private static readonly ConditionalWeakTable<WeaponMount, Sprite> GroundUnitsIcons =
            new ConditionalWeakTable<WeaponMount, Sprite>();
        private static readonly ConditionalWeakTable<WeaponMount, Sprite> GroundUnitsProfiles =
            new ConditionalWeakTable<WeaponMount, Sprite>();
        private static readonly ConditionalWeakTable<Mesh, ReliefGeometry> ReliefMeshes =
            new ConditionalWeakTable<Mesh, ReliefGeometry>();
        private const string RetroPrefix = "JP_RDK_";
        private const int Width=512,Height=256,Layer=31;
        internal static void Populate(WeaponManager manager)
        {
            foreach(var mount in manager.hardpointSets.Where(s=>s?.weaponOptions!=null)
                .SelectMany(s=>s.weaponOptions).Where(m=>m!=null&&m.Cargo&&m.prefab!=null&&m.info!=null).Distinct())
            {
                if (IsGroundUnits(mount))
                {
                    PrepareGroundUnitsProfile(mount);
                    continue;
                }
                if(Infos.ContainsKey(mount))continue;
                var cargo=mount.prefab.GetComponentInChildren<MountedCargo>(true);
                if(cargo?.cargo==null)continue;
                if(!Icons.TryGetValue(cargo.cargo,out var icon))
                {
                    try{icon=Render(ProfileSource(mount).prefab,cargo.cargo);}catch(Exception error)
                    {Debug.LogWarning("Courier cargo profile "+cargo.cargo.jsonKey+": "+error.Message);}
                    if(icon==null)continue;
                    Icons[cargo.cargo]=icon;
                }
                // Avoid changing a weapon info shared by unrelated vehicles.
                var previous=mount.info;
                var info=Object.Instantiate(previous);info.name=previous.name+"_CourierProfile_"+cargo.cargo.jsonKey;
                info.weaponIcon=icon;info.description=cargo.cargo.description;
                foreach(var item in mount.prefab.GetComponentsInChildren<MountedCargo>(true))
                    if(item.info==previous)item.info=info;
                mount.info=info;Infos[mount]=info;
            }
        }

        private static bool IsGroundUnits(WeaponMount mount) =>
            mount?.jsonKey?.StartsWith(SuperheavyQolStores.GroundUnitsCargoPrefix, StringComparison.Ordinal) == true ||
            mount?.jsonKey?.StartsWith(RetroPrefix + SuperheavyQolStores.GroundUnitsCargoPrefix, StringComparison.Ordinal) == true;

        private static WeaponMount ProfileSource(WeaponMount mount)
        {
            string key = mount.jsonKey;
            if (key?.StartsWith(RetroPrefix, StringComparison.Ordinal) == true && Encyclopedia.WeaponLookup != null &&
                Encyclopedia.WeaponLookup.TryGetValue(key.Substring(RetroPrefix.Length), out var standard) &&
                standard != null && standard.prefab != null)
                return standard;
            return mount;
        }

        internal static void PrepareGroundUnitsProfile(WeaponMount mount)
        {
            if (!IsGroundUnits(mount) || !mount.prefab || !mount.info ||
                GroundUnitsIcons.TryGetValue(mount, out _))
                return;
            var cargo = mount.prefab.GetComponentInChildren<MountedCargo>(true);
            if (cargo == null || cargo.cargo == null)
                return;

            var source = ProfileSource(mount);
            if (!GroundUnitsProfiles.TryGetValue(source, out var icon))
            {
                // The pack supplies its reusable vehicle profile on the normal mount.
                icon = source.info != null ? source.info.weaponIcon : null;
                if (icon == cargo.cargo.friendlyIcon)
                    icon = null;
                if (icon == null)
                {
                    try
                    {
                        icon = Render(source.prefab, cargo.cargo, groundUnits: true);
                    }
                    catch (Exception error)
                    {
                        Debug.LogWarning($"Courier cargo profile {mount.jsonKey}: {error.Message}");
                        return;
                    }
                    if (icon == null)
                        return;
                    icon.name = icon.texture.name = "CourierProfile_" + source.jsonKey;
                }
                GroundUnitsProfiles.Add(source, icon);
            }

            var copies = new Dictionary<WeaponInfo, WeaponInfo>();
            WeaponInfo WithProfile(WeaponInfo original)
            {
                if (!copies.TryGetValue(original, out var info))
                {
                    info = Object.Instantiate(original);
                    info.name = original.name + "_CourierProfile";
                    info.weaponIcon = icon;
                    copies.Add(original, info);
                }
                return info;
            }

            // The Retro Kit stores separate metadata for the loadout and the mounted station.
            mount.info = WithProfile(mount.info);
            foreach (var item in mount.prefab.GetComponentsInChildren<MountedCargo>(true))
                if (item.cargo == cargo.cargo)
                    item.info = item.info != null ? WithProfile(item.info) : mount.info;
            GroundUnitsIcons.Add(mount, icon);
        }
        private static Shader profileShader;

        private static Sprite Render(GameObject source,UnitDefinition definition,bool groundUnits=false)
        {
            var shader=FindProfileShader();
            if(shader==null)return null;
            var host=new GameObject("Courier cargo profile capture");host.transform.position=new Vector3(90000,90000,90000);
            var materials=new List<Material>();
            var groundPalette=new Dictionary<float,Material>();
            var cameraObject=new GameObject("Courier cargo profile camera");var camera=cameraObject.AddComponent<Camera>();camera.enabled=false;
            var target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32);
            var texture=new Texture2D(Width,Height,TextureFormat.RGBA32,false);
            var previous=RenderTexture.active;
            bool success=false;
            try
            {
                var low=new HashSet<Renderer>();var primary=new HashSet<Renderer>();
                foreach(var group in source.GetComponentsInChildren<LODGroup>(true))
                {var lods=group.GetLODs();if(lods.Length==0)continue;primary.UnionWith(lods[0].renderers);foreach(var lod in lods.Skip(1))low.UnionWith(lod.renderers);}
                low.ExceptWith(primary);
                var retro = source.GetComponentInChildren<MountedCargo>(true)?.transform.Find("Retro landing frame");
                Bounds bounds=default;bool any=false;int number=0;
                Material ProfileMaterial(float shade)
                {
                    if (groundUnits && groundPalette.TryGetValue(shade, out var cached))
                        return cached;
                    var material = new Material(shader);
                    var color = new Color(shade, shade, shade, 1f);
                    material.SetColor("_BaseColor", color);
                    material.color = color;
                    materials.Add(material);
                    if (groundUnits)
                        groundPalette.Add(shade, material);
                    return material;
                }
                foreach(var original in source.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if((retro && original.transform.IsChildOf(retro)) || low.Contains(original)||!original.enabled||(groundUnits&&original.forceRenderingOff)||
                        !SuperheavyQolStores.IsVisibleInTemplate(original.transform,source.transform)||
                        !original.TryGetComponent<MeshFilter>(out var filter)||filter.sharedMesh==null)continue;
                    var node=new GameObject(original.name);node.layer=Layer;node.transform.SetParent(host.transform,false);
                    node.transform.localPosition=source.transform.InverseTransformPoint(original.transform.position);
                    node.transform.localRotation=Quaternion.Inverse(source.transform.rotation)*original.transform.rotation;
                    var scale=original.transform.lossyScale;var rootScale=source.transform.lossyScale;
                    node.transform.localScale=new Vector3(scale.x/rootScale.x,scale.y/rootScale.y,scale.z/rootScale.z);
                    node.AddComponent<MeshFilter>().sharedMesh=filter.sharedMesh;
                    var renderer=node.AddComponent<MeshRenderer>();
                    if (groundUnits)
                    {
                        var originalMaterials = original.sharedMaterials;
                        var profileMaterials = new Material[filter.sharedMesh.subMeshCount];
                        float fallbackShade = GroundShade(original.name + " " + filter.sharedMesh.name, .41f);
                        for (int i = 0; i < profileMaterials.Length; i++)
                        {
                            float shade = i < originalMaterials.Length && originalMaterials[i]
                                ? GroundShade(originalMaterials[i].name, fallbackShade) : fallbackShade;
                            profileMaterials[i] = ProfileMaterial(shade);
                        }
                        renderer.sharedMaterials = profileMaterials;
                    }
                    else
                        renderer.sharedMaterials=Enumerable.Repeat(ProfileMaterial(.35f+(number++%8)*.075f),filter.sharedMesh.subMeshCount).ToArray();
                    renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
                    if(!any){bounds=renderer.bounds;any=true;}else bounds.Encapsulate(renderer.bounds);
                }
                if(!any)return null;
                camera.cullingMask=1<<Layer;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
                camera.orthographic=true;camera.orthographicSize=Mathf.Max(bounds.size.y*.7f,bounds.size.z*.35f);
                camera.aspect=2f;camera.nearClipPlane=.1f;camera.farClipPlane=200f;camera.allowHDR=false;camera.allowMSAA=false;
                camera.transform.position=bounds.center+Vector3.left*50f;
                camera.transform.rotation=Quaternion.LookRotation(Vector3.right,Vector3.up);
                if(groundUnits)FrameGroundProfile(camera,bounds);
                camera.targetTexture=target;
                target.Create();
                if(GraphicsSettings.currentRenderPipeline==null)camera.Render();
                else RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});
                RenderTexture.active=target;texture.ReadPixels(new Rect(0,0,Width,Height),0,0);texture.Apply();
                var pixels=texture.GetPixels32();
                int marked;
                var ink=groundUnits?GroundInk(pixels,out marked):LegacyInk(pixels,out marked);
                if(marked<40)return null;
                if (groundUnits)
                    AddMeshRelief(ink, pixels, host.transform, camera);
                texture.SetPixels32(ink);texture.Apply();texture.name="CourierProfile_"+definition.jsonKey;
                texture.filterMode=FilterMode.Bilinear;texture.wrapMode=TextureWrapMode.Clamp;
                var sprite=Sprite.Create(texture,new Rect(0,0,Width,Height),new Vector2(.5f,.5f),100f,0,SpriteMeshType.FullRect);
                sprite.name=texture.name;success=true;return sprite;
            }
            finally
            {
                RenderTexture.active=previous;camera.targetTexture=null;host.SetActive(false);target.Release();Dispose(target);
                Dispose(host);Dispose(cameraObject);foreach(var material in materials)Dispose(material);
                if(!success)Dispose(texture);
            }
        }

        private static Shader FindProfileShader()
        {
            if(profileShader)return profileShader;
            const string unlit="Universal Render Pipeline/Unlit";
            profileShader=Shader.Find(unlit);
            if(!profileShader)
                profileShader=Resources.FindObjectsOfTypeAll<Shader>().FirstOrDefault(s=>s&&s.name==unlit);
            return profileShader?profileShader:Shader.Find("Unlit/Color");
        }

        private static void FrameGroundProfile(Camera camera,Bounds bounds)
        {
            // Stock logistics art is a left-facing orthographic side elevation.
            // Leave room for the native HUD's ammunition count and cargo label.
            camera.orthographicSize = Mathf.Max(bounds.extents.z / camera.aspect, bounds.extents.y) * 1.38f;
            camera.transform.position -= Vector3.up * (camera.orthographicSize * .05f);
        }

        private static float GroundShade(string name, float fallback)
        {
            name=name.ToLowerInvariant();
            if (name.Contains("hub") || name.Contains("wheel rim")) return .52f;
            if(name.Contains("glass")||name.Contains("window")||name.Contains("tire")||name.Contains("tyre")||
                name.Contains("track")||name.Contains("wheel")||name.Contains("axle")||name.Contains("rubber"))return .24f;
            if(name.Contains("barrel")||name.Contains("launcher")||name.Contains("missile")||
                name.Contains("antenna")||name.Contains("radar")||name.Contains("pod"))return .76f;
            if(name.Contains("turret")||name.Contains("hatch")||name.Contains("rail")||
                name.Contains("retro")||name.Contains("pylon"))return .57f;
            return fallback;
        }

        private static Color32[] GroundInk(Color32[] source,out int marked)
        {
            const int clear=20;
            const int rim=255;
            const int detail=176;
            var lines=new byte[source.Length];
            marked=0;
            for(int y=1;y<Height-1;y++)for(int x=1;x<Width-1;x++)
            {
                int i=y*Width+x;
                int shade=source[i].r;
                if(shade<=clear)continue;
                int weakest=Math.Min(Math.Min(source[i-1].r,source[i+1].r),
                    Math.Min(source[i-Width].r,source[i+Width].r));
                // One side of a value step contributes ink, so panel lines stay thinner than the silhouette.
                byte line=(byte)(weakest<=clear?rim:shade-weakest>15?detail:0);
                lines[i]=line;
                if(line>0)marked++;
            }
            var result=new Color32[source.Length];
            for(int y=1;y<Height-1;y++)for(int x=1;x<Width-1;x++)
            {
                int i=y*Width+x;
                int adjacent=Math.Max(Math.Max(lines[i-1],lines[i+1]),Math.Max(lines[i-Width],lines[i+Width]));
                int shade=source[i].r;
                int fill=shade>clear?16+shade/12:0;
                byte gray=(byte)Math.Max(Math.Max(lines[i],fill),adjacent==rim?200:adjacent*2/5);
                // Stock selector shaders tint this grayscale ink additively over black.
                result[i]=new Color32(gray,gray,gray,255);
            }
            return result;
        }

        private static Color32[] LegacyInk(Color32[] pixels,out int marked)
        {
            var ink=new Color32[pixels.Length];
            marked=0;
            for(int y=1;y<Height-1;y++)for(int x=1;x<Width-1;x++)
            {
                int i=y*Width+x;int value=pixels[i].r;byte line=0;
                if(value>20)
                    foreach(int n in new[]{i-1,i+1,i-Width,i+Width})
                        line=(byte)Math.Max(line,pixels[n].r<=20?255:Math.Abs(value-pixels[n].r)>9?190:0);
                ink[i]=new Color32(line,line,line,255);if(line>0)marked++;
            }
            if(marked<40)return ink;
            var softened=(Color32[])ink.Clone();
            for(int y=1;y<Height-1;y++)for(int x=1;x<Width-1;x++)
            {
                int i=y*Width+x;
                byte value=(byte)Math.Max(ink[i].r,Math.Max(Math.Max(ink[i-1].r,ink[i+1].r),Math.Max(ink[i-Width].r,ink[i+Width].r))*3/5);
                softened[i]=new Color32(value,value,value,255);
            }
            return softened;
        }

        private sealed class ReliefGeometry
        {
            internal readonly Vector3[] Vertices;
            internal readonly int[] Triangles;

            internal ReliefGeometry(Mesh mesh)
            {
                Vertices = mesh.vertices;
                Triangles = mesh.triangles;
            }
        }

        private static void AddMeshRelief(Color32[] ink, Color32[] mask, Transform host, Camera camera)
        {
            var depths = new float[ink.Length];
            var normals = new Vector3[ink.Length];
            for (int i = 0; i < depths.Length; i++) depths[i] = float.PositiveInfinity;
            float scale = Height / (2f * camera.orthographicSize);
            foreach (var filter in host.GetComponentsInChildren<MeshFilter>())
            {
                var mesh = filter.sharedMesh;
                // Common chassis and running gear need only one mesh readback across the cargo catalog.
                if (!ReliefMeshes.TryGetValue(mesh, out var geometry))
                {
                    Mesh readable = null;
                    try
                    {
                        readable = mesh.isReadable ? mesh : NativeMeshCopy.Read(mesh);
                        geometry = new ReliefGeometry(readable);
                        ReliefMeshes.Add(mesh, geometry);
                    }
                    catch (Exception error)
                    {
                        Debug.LogWarning($"Courier cargo icon relief {mesh.name}: {error.Message}");
                        continue;
                    }
                    finally
                    {
                        if (readable != null && readable != mesh) Dispose(readable);
                    }
                }
                var transform = camera.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                var points = new Vector3[geometry.Vertices.Length];
                for (int i = 0; i < points.Length; i++)
                {
                    var point = transform.MultiplyPoint3x4(geometry.Vertices[i]);
                    points[i] = new Vector3(point.x * scale + Width * .5f, point.y * scale + Height * .5f, point.z);
                }
                var triangles = geometry.Triangles;
                for (int i = 0; i < triangles.Length; i += 3)
                    PaintReliefTriangle(points[triangles[i]], points[triangles[i + 1]], points[triangles[i + 2]], scale, depths, normals);
            }

            var light = new Vector3(-.32f, .48f, -.82f).normalized;
            for (int y = 1; y < Height - 1; y++)
            for (int x = 1; x < Width - 1; x++)
            {
                int i = y * Width + x;
                if (mask[i].r <= 20 || float.IsPositiveInfinity(depths[i])) continue;
                int crease = Math.Max(Math.Max(ReliefEdge(i, i + 1), ReliefEdge(i, i - 1)),
                    Math.Max(ReliefEdge(i, i + Width), ReliefEdge(i, i - Width)));
                int shade = Mathf.RoundToInt(20f + 40f * Mathf.Clamp01(Vector3.Dot(normals[i], light)));
                byte value = (byte)Math.Max(ink[i].r, Math.Max(shade, crease));
                ink[i] = new Color32(value, value, value, 255);
            }

            int ReliefEdge(int center, int neighbor)
            {
                if (mask[neighbor].r <= 20 || float.IsPositiveInfinity(depths[neighbor])) return 0;
                float step = depths[neighbor] - depths[center];
                if (step > .10f) return 148;
                if (step < -.02f || Mathf.Abs(step) < .01f && center < neighbor) return 0;
                return Vector3.Dot(normals[center], normals[neighbor]) < .79f ? 116 : 0;
            }
        }

        private static void PaintReliefTriangle(Vector3 a, Vector3 b, Vector3 c, float scale,
            float[] depths, Vector3[] normals)
        {
            var cross = Vector3.Cross(b - a, c - a);
            if (Mathf.Abs(cross.z) < .001f) return;
            if (cross.z < 0f)
            {
                (b, c) = (c, b);
                cross = -cross;
            }
            var normal = new Vector3(-cross.x * scale, -cross.y * scale, -cross.z).normalized;
            int minX = Mathf.Max(1, Mathf.CeilToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - .5f));
            int maxX = Mathf.Min(Width - 2, Mathf.FloorToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - .5f));
            int minY = Mathf.Max(1, Mathf.CeilToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - .5f));
            int maxY = Mathf.Min(Height - 2, Mathf.FloorToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) - .5f));
            float inverse = 1f / cross.z;
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                var point = new Vector2(x + .5f, y + .5f);
                float wa = Cross2(c - b, point - (Vector2)b);
                float wb = Cross2(a - c, point - (Vector2)c);
                float wc = Cross2(b - a, point - (Vector2)a);
                if (wa < 0f || wb < 0f || wc < 0f) continue;
                float depth = (a.z * wa + b.z * wb + c.z * wc) * inverse;
                int index = y * Width + x;
                if (depth >= depths[index]) continue;
                depths[index] = depth;
                normals[index] = normal;
            }
        }

        private static float Cross2(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        private static void Dispose(Object value)
        {if(Application.isPlaying)Object.Destroy(value);else Object.DestroyImmediate(value);}
    }
}
