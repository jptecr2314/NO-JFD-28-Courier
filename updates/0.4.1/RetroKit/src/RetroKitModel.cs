using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace Japensou.NuclearOption.Type12Retro
{
    internal sealed class RetroKitModelTag : MonoBehaviour
    {
        [SerializeField] internal Transform[] Pods = new Transform[4];
        [SerializeField] internal Transform[] Nozzles = new Transform[4];
        [SerializeField] internal List<RetroKitJet> Jets = new List<RetroKitJet>();
        [SerializeField] internal List<RetroKitRod> Rods = new List<RetroKitRod>();
        [SerializeField] internal Vector3 FitScale = Vector3.one;
        [SerializeField] internal float[] ExtraLateralTravel = new float[4];
        [SerializeField] internal float BladeClearanceLift;
        [SerializeField] internal float PodVerticalScale = 1f;
        [SerializeField] internal float[] StowedPodLift = { 1.28f, 1f, 1.28f, 1f };
    }
    [Serializable]
    internal sealed class RetroKitRod
    {
        public Transform Strut;
        public int Pod;
        public Vector3 Start, End;
    }
    [Serializable]
    internal sealed class RetroKitJet
    {
        public Transform Socket;
        public Vector3 ForceAxis;
        public LineRenderer Core, Halo;
        public bool Main;
        public float Power;
    }
    internal static class RetroKitModel
    {
        private static Dictionary<string, Mesh> meshes;
        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

        internal static GameObject Build(Transform parent, UnitDefinition definition, Func<string,Material> material)
        {
            var existing = parent.GetComponentInChildren<RetroKitModelTag>(true);
            if (existing != null) return existing.gameObject;
            if (meshes == null) meshes = Load();
            // Authored in the Type-12 MBT chassis coordinate system (native
            // prefab MBT, not the different Spearhead/MBT1). The Aryx CEV uses
            // this same base frame but adds equipment to its root mesh: its
            // overall bounds must NOT raise/stretch the kit around those extras.
            // Match the mesh transform in mounted cargo and the released unit.
            bool type12 = Type12RetroKitPlugin.IsType12(definition);
            MeshFilter source = type12 ? definition.unitPrefab.GetComponent<MeshFilter>() : FindHull(definition.unitPrefab.transform);
            if (source == null || source.sharedMesh == null)
            {
                source=null;
                foreach (var candidate in definition.unitPrefab.GetComponentsInChildren<MeshFilter>(true))
                    if (candidate.sharedMesh != null && (candidate.name.IndexOf("chassis",StringComparison.OrdinalIgnoreCase)>=0 ||
                        candidate.name.Equals("MBT",StringComparison.OrdinalIgnoreCase))) { source = candidate; break; }
            }
            MeshFilter target = null;
            if (source != null)
                foreach (var candidate in parent.GetComponentsInChildren<MeshFilter>(true))
                    if (candidate.sharedMesh == source.sharedMesh) { target = candidate; break; }
            if (target == null)
                foreach (var candidate in parent.GetComponentsInChildren<MeshFilter>(true))
                    if (candidate.name.IndexOf("PLACEHOLDER",StringComparison.OrdinalIgnoreCase)>=0)
                    { target=candidate; break; }
            if(target==null)throw new InvalidOperationException("Cargo chassis/placeholder anchor not found on "+parent.name);
            Transform anchor = target.transform;
            var root = new GameObject("Retro landing frame"); root.transform.SetParent(type12 ? anchor : parent,false);
            root.transform.localPosition = Vector3.zero;
            root.transform.localScale = Vector3.one;
            var tag = root.AddComponent<RetroKitModelTag>();
            if (!type12)
            {
                FitHull(root.transform, tag, definition.unitPrefab.transform, source, anchor, parent);
                FitBladeClearance(tag, definition, source);
            }
            for(int p=0;p<4;p++)
            {
                var pod = new GameObject("Deployable pod "+p);
                pod.transform.SetParent(root.transform,false); tag.Pods[p] = pod.transform;
                pod.transform.localScale = new Vector3(1f, tag.PodVerticalScale, 1f);
                var nozzle = new GameObject("Telescopic nozzle "+p);
                nozzle.transform.SetParent(pod.transform,false);tag.Nozzles[p]=nozzle.transform;
            }
            var renderers = new List<Renderer>();
            foreach(var pair in meshes)
            {
                string key = pair.Key, palette = key;
                Transform holder = root.transform;
                if (key.Length>3 && key[0]=='p' && key[2]=='-')
                { holder=tag.Pods[key[1]-'0']; palette=key.Substring(3); }
                else if (key.Length>3 && key[0]=='n' && key[2]=='-')
                { holder=tag.Nozzles[key[1]-'0']; palette=key.Substring(3); }
                var go = new GameObject(key); go.transform.SetParent(holder,false);
                go.AddComponent<MeshFilter>().sharedMesh = pair.Value;
                var renderer = go.AddComponent<MeshRenderer>(); renderer.sharedMaterial=material(palette);
                renderers.Add(renderer);
            }
            for(int p=0;p<4;p++)
            {
                float side=p<2?-1f:1f, fore=p%2==0?-1f:1f;
                float x=side*2.36f, z=fore*3.15f;
                AddJet(tag,p,new Vector3(x,-0.955f,z),Vector3.up,true,material);
                AddJet(tag,p,new Vector3(side*2.617f,-0.10f,z),-Vector3.right*side,false,material);
                AddJet(tag,p,new Vector3(x,-0.08f,z+0.756f),Vector3.back,false,material);
                AddJet(tag,p,new Vector3(x,-0.08f,z-0.756f),Vector3.forward,false,material);
                AddJet(tag,p,new Vector3(x,0.323f,z),Vector3.down,false,material);
                foreach(float dz in new[]{-0.4592f,0.4592f})
                {
                    var strut=new GameObject("Telescopic support"); strut.transform.SetParent(root.transform,false);
                    strut.AddComponent<MeshFilter>().sharedMesh=RodMesh();
                    var renderer=strut.AddComponent<MeshRenderer>();renderer.sharedMaterial=material("metal");
                    renderers.Add(renderer);
                    tag.Rods.Add(new RetroKitRod {Strut=strut.transform,Pod=p,
                        Start=new Vector3(side*2.115f,0.22f,z+dz),End=new Vector3(side*2.155f,0.18f,z+dz)});
                }
            }
            if (tag.BladeClearanceLift > 0f)
            {
                Bounds body = BoundsInRoot(definition.unitPrefab.transform, source);
                foreach (float side in new[] { -1f, 1f })
                {
                    float x = body.center.x + side * body.size.x * 0.22f;
                    float z = body.min.z + body.size.z * 0.16f;
                    // Measured native Jackknife deck patches are asymmetric.
                    // Readable meshes provide the actual local surface height.
                    float deck = body.min.y + body.size.y * (side < 0f ? 0.68f : 0.92f);
                    TryDeckHeight(definition.unitPrefab.transform, source, x, z, ref deck);
                    float baseY = body.min.y + 1.445471257f * tag.FitScale.y + tag.BladeClearanceLift;
                    Vector3 bottom = new Vector3((x - body.center.x) / tag.FitScale.x,
                        (deck - 0.03f - baseY) / tag.FitScale.y,
                        (z - body.center.z) / tag.FitScale.z - 0.01587534f);
                    Vector3 top = new Vector3(side * 1.60f, 0.285f, -3.65f);
                    Vector3 delta = top - bottom;
                    var support = new GameObject("Jackknife rear attachment post");
                    support.transform.SetParent(root.transform, false);
                    support.transform.localPosition = (bottom + top) * 0.5f;
                    support.transform.localRotation = Quaternion.FromToRotation(Vector3.up, delta);
                    support.transform.localScale = new Vector3(2f, delta.magnitude, 2f);
                    support.AddComponent<MeshFilter>().sharedMesh = RodMesh();
                    var renderer = support.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = material("metal");
                    renderers.Add(renderer);
                }
            }
            foreach(var jet in tag.Jets)
            { renderers.Add(jet.Core);renderers.Add(jet.Halo); }
            var lod=root.AddComponent<LODGroup>();
            lod.SetLODs(new[]{new LOD(0.002f,renderers.ToArray())});
            Show(tag,Vector3.zero,Vector3.zero,-1f);
            lod.RecalculateBounds();lod.localReferencePoint=new Vector3(0f,0.5f,0f);lod.size=10f;
            Type12RetroKitPlugin.Report("Retro visual fitted: parent="+parent.name+", anchor="+anchor.name+
                ", chassisMesh="+(source!=null?source.sharedMesh.name:"fallback")+", anchorScale="+anchor.lossyScale+
                ", fitScale="+tag.FitScale+", bladeClearanceLift="+tag.BladeClearanceLift+
                ", geometryGroups="+meshes.Count+"; transport pods retracted.");
            return root;
        }

        private static void TryDeckHeight(Transform prefab, MeshFilter source, float x, float z, ref float height)
        {
            if (!source.sharedMesh.isReadable) return;
            Vector3[] vertices = source.sharedMesh.vertices;
            int[] triangles = source.sharedMesh.triangles;
            Matrix4x4 toRoot = prefab.worldToLocalMatrix * source.transform.localToWorldMatrix;
            float found = float.NegativeInfinity;
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                Vector3 a = toRoot.MultiplyPoint3x4(vertices[triangles[i]]);
                Vector3 b = toRoot.MultiplyPoint3x4(vertices[triangles[i + 1]]);
                Vector3 c = toRoot.MultiplyPoint3x4(vertices[triangles[i + 2]]);
                float denominator = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                if (Mathf.Abs(denominator) < 0.000001f) continue;
                float u = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / denominator;
                float v = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / denominator;
                if (u >= -0.00001f && v >= -0.00001f && u + v <= 1.00001f)
                    found = Mathf.Max(found, u * a.y + v * b.y + (1f - u - v) * c.y);
            }
            if (!float.IsNegativeInfinity(found)) height = found;
        }

        private static MeshFilter FindHull(Transform prefab)
        {
            MeshFilter selected = null;
            float selectedScore = float.NegativeInfinity;
            foreach (var mesh in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mesh.sharedMesh == null) continue;
                string name = (mesh.name + " " + mesh.sharedMesh.name).ToLowerInvariant();
                bool chassis = ContainsAny(name, "chassis", "hull");
                if (mesh.transform != prefab && !chassis && ContainsAny(name, "turret", "wheel", "track", "tyre", "tire", "barrel", "missile", "antenna", "axle", "gun", "glass")) continue;
                Bounds bounds = BoundsInRoot(prefab, mesh);
                if (bounds.size.x < 0.4f || bounds.size.z < 0.5f || bounds.size.y < 0.1f) continue;
                float score = mesh.transform == prefab ? 40f : 0f;
                if (chassis) score += 100f;
                else if (ContainsAny(name, "body", "frame")) score += 60f;
                if (ContainsAny(name, "lod1", "lod2", "lod3")) score -= 20f;
                score += Mathf.Min(20f, bounds.size.x * bounds.size.z);
                if (score <= selectedScore) continue;
                selected = mesh;
                selectedScore = score;
            }
            if (selected == null) throw new InvalidOperationException("No usable cargo hull mesh on " + prefab.name);
            return selected;
        }

        private static bool ContainsAny(string value, params string[] words)
        {
            foreach (string word in words)
                if (value.IndexOf(word, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        private static Bounds BoundsInRoot(Transform prefab, MeshFilter mesh)
        {
            Bounds local = mesh.sharedMesh.bounds;
            Matrix4x4 toRoot = prefab.worldToLocalMatrix * mesh.transform.localToWorldMatrix;
            var bounds = new Bounds(toRoot.MultiplyPoint3x4(local.center), Vector3.zero);
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = local.center + Vector3.Scale(local.extents, new Vector3(
                    (corner & 1) == 0 ? -1f : 1f,
                    (corner & 2) == 0 ? -1f : 1f,
                    (corner & 4) == 0 ? -1f : 1f));
                bounds.Encapsulate(toRoot.MultiplyPoint3x4(point));
            }
            return bounds;
        }

        private static void FitHull(Transform frame, RetroKitModelTag tag, Transform prefab,
            MeshFilter source, Transform anchor, Transform cargo)
        {
            // Measure only the selected chassis in the native cargo frame.
            // Turrets, long gun barrels and wheels do not define frame size.
            Bounds hull = BoundsInRoot(prefab, source);
            float bodyHeight = Mathf.Max(hull.size.x * 0.75f, hull.size.z * 0.27f);
            if (hull.size.y > bodyHeight)
            {
                float roof = hull.min.y + bodyHeight;
                if (source.sharedMesh.isReadable)
                {
                    // Some native chassis meshes include a few antenna verts.
                    // A separated upper cluster should not stretch the motors.
                    Matrix4x4 toRoot = prefab.worldToLocalMatrix * source.transform.localToWorldMatrix;
                    var heights = new List<float>();
                    foreach (Vector3 vertex in source.sharedMesh.vertices)
                        heights.Add(toRoot.MultiplyPoint3x4(vertex).y);
                    heights.Sort();
                    for (int i = Mathf.Max(1, (int)(heights.Count * 0.9f)); i < heights.Count; i++)
                        if (heights[i] - heights[i - 1] > 0.35f)
                        { roof = Mathf.Min(roof, heights[i - 1]); break; }
                }
                Vector3 top = hull.max;
                top.y = Mathf.Max(hull.min.y + 0.1f, roof);
                hull.SetMinMax(hull.min, top);
            }
            Vector3 scale = new Vector3(hull.size.x / 4.2355361f,
                hull.size.y / 1.8932245f, hull.size.z / 8.2282085f);
            Vector3 authoredCentre = new Vector3(0f, -0.4988590f, -0.01587534f);
            Vector3 fitPosition = hull.center - Vector3.Scale(authoredCentre, scale);

            // The mounted preview may offset or rotate the chassis relative to
            // MountedCargo. Map its native prefab root through the matched mesh
            // transform so the released and stowed kits use the same placement.
            Matrix4x4 map = cargo.worldToLocalMatrix * anchor.localToWorldMatrix *
                source.transform.worldToLocalMatrix * prefab.localToWorldMatrix;
            Vector3 right = map.MultiplyVector(Vector3.right);
            Vector3 up = map.MultiplyVector(Vector3.up);
            Vector3 forward = map.MultiplyVector(Vector3.forward);
            frame.localPosition = map.MultiplyPoint3x4(fitPosition);
            frame.localRotation = Quaternion.LookRotation(forward, up);
            frame.localScale = Vector3.Scale(scale, new Vector3(right.magnitude, up.magnitude, forward.magnitude));
            tag.FitScale = scale;
            // A truck's cab makes its chassis much taller/narrower than the
            // Type-12 reference. Stretching rocket pods by that height doubled
            // their vertical size and raised HLT cargo above the ramp roof.
            // Keep pods proportionate to their width, and park their bottoms
            // 8 cm above the selected chassis roof. Rails still fit the chassis.
            if (scale.y > scale.x * 1.10f)
            {
                tag.PodVerticalScale = scale.x / scale.y;
                float stowedLift = .447753221f + .08f / scale.y + .647f * tag.PodVerticalScale;
                for (int p = 0; p < tag.StowedPodLift.Length; p++) tag.StowedPodLift[p] = stowedLift;
            }
        }

        private static void FitBladeClearance(RetroKitModelTag tag, UnitDefinition definition, MeshFilter source)
        {
            if (!string.Equals(definition.jsonKey, "UGVDozer1", StringComparison.OrdinalIgnoreCase)) return;
            Transform prefab = definition.unitPrefab.transform;
            Bounds body = BoundsInRoot(prefab, source);
            float reach = 0f;
            float bladeTop = float.NegativeInfinity;
            foreach (var mesh in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mesh.sharedMesh == null || mesh.name.IndexOf("blade", StringComparison.OrdinalIgnoreCase) < 0) continue;
                Bounds blade = BoundsInRoot(prefab, mesh);
                reach = Mathf.Max(reach, Mathf.Abs(blade.min.x - body.center.x), Mathf.Abs(blade.max.x - body.center.x));
                bladeTop = Mathf.Max(bladeTop, blade.max.y);
            }
            if (reach <= 0f) return;
            // Reserve the extension's lateral motion and 8 cm of separation.
            float travel = Mathf.Max(0f, (reach + 0.35f + 0.08f) / tag.FitScale.x - 2.10f);
            tag.ExtraLateralTravel[1] = tag.ExtraLateralTravel[3] = travel;
            float staticBottom = float.PositiveInfinity;
            foreach (var mesh in meshes)
            {
                string group = mesh.Key;
                if (group.Length > 3 && (group[0] == 'p' || group[0] == 'n') && group[2] == '-') continue;
                staticBottom = Mathf.Min(staticBottom, mesh.Value.bounds.min.y);
            }
            float fittedBase = body.min.y + 1.445471257f * tag.FitScale.y;
            float lift = Mathf.Max(0f, bladeTop + 0.08f - (fittedBase + staticBottom * tag.FitScale.y));
            float axisScale = tag.transform.localScale.y / tag.FitScale.y;
            tag.transform.localPosition += tag.transform.localRotation * Vector3.up * (lift * axisScale);
            tag.BladeClearanceLift = lift;
        }

        private static Mesh rod;
        private static Mesh RodMesh()
        {
            if(rod!=null)return rod;
            var verts=new List<Vector3>();var tris=new List<int>();
            for(int ring=0;ring<2;ring++)for(int i=0;i<8;i++)
            {float angle=i*Mathf.PI*0.25f;verts.Add(new Vector3(Mathf.Cos(angle)*0.037f,ring-0.5f,Mathf.Sin(angle)*0.037f));}
            for(int i=0;i<8;i++){int j=(i+1)%8;tris.AddRange(new[]{i,i+8,j,j,i+8,j+8});}
            var uv=new List<Vector2>();
            // The authored atlas's third flat-colour tile is metal.
            foreach(var vertex in verts)uv.Add(new Vector2(362f/1024f,66f/1024f));
            rod=new Mesh();rod.name="RDK telescopic support";rod.SetVertices(verts);rod.SetTriangles(tris,0);rod.SetUVs(0,uv);rod.RecalculateNormals();rod.RecalculateBounds();return rod;
        }

        private static Dictionary<string,Mesh> Load()
        {
            var vertices=new List<Vector3>();
            var coordinates=new List<Vector2>();
            var faces=new Dictionary<string,List<int>>(); string group=null;
            var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Type12RetroKit.model.mesh");
            if(stream==null)throw new InvalidOperationException("Embedded retro-kit mesh missing");
            using(var reader=new StreamReader(stream))
            {
                string line;
                while((line=reader.ReadLine())!=null)
                {
                    var fields=line.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                    if(fields.Length==0 || fields[0][0]=='#')continue;
                    if(fields[0]=="o")
                    {
                        group=fields[1].Split('_')[0];
                        if(!faces.ContainsKey(group))faces[group]=new List<int>();
                    }
                    else if(fields[0]=="v")vertices.Add(new Vector3(float.Parse(fields[1],Culture),float.Parse(fields[2],Culture),float.Parse(fields[3],Culture)));
                    else if(fields[0]=="vt")coordinates.Add(new Vector2(float.Parse(fields[1],Culture),float.Parse(fields[2],Culture)));
                    else if(fields[0]=="f" && group!=null)
                        for(int i=1;i<=3;i++)faces[group].Add(int.Parse(fields[i],Culture)-1);
                }
            }
            if (coordinates.Count != 0 && coordinates.Count != vertices.Count)
                throw new InvalidDataException("Retro mesh UV coordinates must align with its vertices");
            var result=new Dictionary<string,Mesh>();
            foreach(var pair in faces)
            {
                var remap=new Dictionary<int,int>(); var verts=new List<Vector3>(); var tris=new List<int>();
                var uv=new List<Vector2>();
                foreach(int index in pair.Value)
                {
                    if(index<0 || index>=vertices.Count)throw new InvalidDataException("Retro mesh index outside vertex list");
                    int mapped;
                    if(!remap.TryGetValue(index,out mapped))
                    {
                        mapped=verts.Count;remap.Add(index,mapped);verts.Add(vertices[index]);
                        if(coordinates.Count>0)uv.Add(coordinates[index]);
                    }
                    tris.Add(mapped);
                }
                var mesh=new Mesh(); mesh.name="RDK12 "+pair.Key;
                mesh.SetVertices(verts); mesh.SetTriangles(tris,0);
                if(uv.Count>0)mesh.SetUVs(0,uv);
                mesh.RecalculateNormals();
                if(uv.Count>0)BuildTangents(mesh);
                mesh.RecalculateBounds();
                result.Add(pair.Key,mesh);
            }
            return result;
        }

        private static void BuildTangents(Mesh mesh)
        {
            mesh.RecalculateTangents();
            Vector4[] tangents = mesh.tangents;
            Vector3[] normals = mesh.normals;
            for (int i = 0; i < tangents.Length; i++)
            {
                Vector4 value = tangents[i];
                Vector3 direction = new Vector3(value.x, value.y, value.z);
                float length = direction.sqrMagnitude;
                if (!float.IsNaN(length) && !float.IsInfinity(length) && length > 0.01f && Mathf.Abs(value.w) > 0.5f) continue;
                // Uniform-colour atlas tiles intentionally use a single UV.
                // Give those vertices a finite tangent basis as well.
                Vector3 axis = Mathf.Abs(normals[i].y) < 0.9f ? Vector3.up : Vector3.right;
                direction = Vector3.Cross(axis, normals[i]).normalized;
                tangents[i] = new Vector4(direction.x, direction.y, direction.z, 1f);
            }
            mesh.tangents = tangents;
        }

        private static void AddJet(RetroKitModelTag tag,int pod,Vector3 point,Vector3 force,bool main,Func<string,Material> material)
        {
            var socket=new GameObject(main?"Main nozzle exit":"RCS nozzle exit");
            socket.transform.SetParent(main?tag.Nozzles[pod]:tag.Pods[pod],false); socket.transform.localPosition=point;
            var jet=new RetroKitJet{Socket=socket.transform,ForceAxis=force,Main=main};
            jet.Core=Line(socket.transform,"Plasma core",material("plumecore"),main?0.16f:0.045f);
            jet.Halo=Line(socket.transform,"Plume envelope",material(main?"plumemain":"plumercs"),main?0.40f:0.10f);
            tag.Jets.Add(jet);
        }
        private static LineRenderer Line(Transform parent,string name,Material material,float width)
        {
            var obj=new GameObject(name); obj.transform.SetParent(parent,false);
            var line=obj.AddComponent<LineRenderer>(); line.useWorldSpace=false; line.positionCount=2;
            line.sharedMaterial=material; line.startWidth=width; line.endWidth=width*0.05f;
            line.numCapVertices=3; line.enabled=false;
            line.startColor=Color.white; line.endColor=new Color(1f,1f,1f,0f);
            return line;
        }

        internal static void Show(RetroKitModelTag tag,Vector3 worldAcceleration,Vector3 worldAngularAcceleration,float age)
        {
            float deploy=age<0f?0f:Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0.55f,1f,age));
            // Clear the armour sideways first, then lower the modules. A
            // straight diagonal interpolation would sweep through the skirt.
            float lateral=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0f,0.45f,deploy));
            float lowered=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0.45f,1f,deploy));
            for(int p=0;p<4;p++)
            {
                float side=p<2?-1f:1f;
                float lift=tag.StowedPodLift[p];
                float extra=tag.ExtraLateralTravel!=null&&p<tag.ExtraLateralTravel.Length?tag.ExtraLateralTravel[p]:0f;
                tag.Pods[p].localPosition=new Vector3(-side*0.42f*(1f-lateral)+side*extra*lateral,lift*(1f-lowered),0f);
                tag.Nozzles[p].localPosition=Vector3.up*(0.38f*(1f-lowered));
            }
            foreach(var rod in tag.Rods)
            {
                var end=Vector3.Scale(rod.End,new Vector3(1f,tag.PodVerticalScale,1f))+tag.Pods[rod.Pod].localPosition;
                var delta=end-rod.Start;
                rod.Strut.localPosition=(end+rod.Start)*0.5f;
                rod.Strut.localRotation=Quaternion.FromToRotation(Vector3.up,delta);
                rod.Strut.localScale=new Vector3(1f,delta.magnitude,1f);
            }
            var local=tag.transform.InverseTransformDirection(worldAcceleration);
            var angular=tag.transform.InverseTransformDirection(worldAngularAcceleration);
            foreach(var jet in tag.Jets)
            {
                // Torque demand uses physical metres even on a scaled frame.
                Vector3 lever=tag.transform.InverseTransformDirection(jet.Socket.position-tag.transform.position);
                Vector3 demand=local+Vector3.Cross(angular,lever);
                float target=age>=RetroDescentLaw.SeparationDelay?Mathf.Max(0f,Vector3.Dot(demand,jet.ForceAxis)):0f;
                jet.Power=Mathf.MoveTowards(jet.Power,target,Time.fixedDeltaTime*150f);
                bool on=jet.Power>0.2f;
                jet.Core.enabled=jet.Halo.enabled=on;
                if(!on)continue;
                float length=Mathf.Clamp(jet.Power*(jet.Main?0.12f:0.05f),0.12f,jet.Main?4f:1.2f);
                float pulse=1f+0.045f*Mathf.Sin(Time.time*71f+lever.z*4f);
                var end=-jet.ForceAxis*length*pulse;
                jet.Core.SetPosition(0,Vector3.zero);jet.Core.SetPosition(1,end*0.83f);
                jet.Halo.SetPosition(0,Vector3.zero);jet.Halo.SetPosition(1,end);
            }
            RetroKitEffects.Apply(tag,age);
        }
    }
}
