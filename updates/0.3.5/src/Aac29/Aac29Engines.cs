using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Japensou.NuclearOption.AirframeData;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29Engines
    {
        private const float StaticThrustPerEngine = 750000f;

        internal struct Result
        {
            internal float DryMass, StockThrust, TotalThrust;
        }

        internal static bool EngineOwner(string id) => id == "Engine_02" || id == "Engine_05";
        internal static float JointLoadScale(AeroPart part)
        {
            var rating = part.GetComponent<Aac29MountRating>();
            return rating ? rating.Scale : 1f;
        }
        private static bool LegacyOwner(string id) => id.StartsWith("Engine_", StringComparison.Ordinal) ||
            id.StartsWith("Pylon_", StringComparison.Ordinal);

        private static readonly string[] LegacyVisualNames = {
            "GE87 Engine ", "GE87 Fan ", "GE87 Pylon ", "GE87 Pair ",
            "SHGT_Engine_", "SHGT_CoreRotor_", "SHGT_FanRotor_", "SHGT_LOD_EngineInternalRotors",
            "SHGT_Airframe_Engine_", "SHGT_Damaged_Engine_"
        };

        private static bool LegacyVisual(Transform item, Transform root)
        {
            for (var node = item; node && node != root; node = node.parent)
                if (LegacyVisualNames.Any(prefix => node.name.StartsWith(prefix, StringComparison.Ordinal)) ||
                    node.name.StartsWith("GE87 Interior | CPS P", StringComparison.Ordinal) &&
                    node.name.IndexOf("TwinEngineSaddle", StringComparison.Ordinal) >= 0 ||
                    node.name.StartsWith("GE87 Interior | CPS E", StringComparison.Ordinal) &&
                    node.name.IndexOf("_EngineBearing", StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        internal static Result Configure(Aircraft aircraft)
        {
            var root = aircraft.transform;
            var baked = aircraft.GetComponent<BakedAirframe>();
            baked.RestoreBindings();
            var parts = baked.Parts.ToDictionary(p => p.Id, p => (AeroPart)p.Part);
            var turbines = root.GetComponentsInChildren<Turbofan>(true);
            var byPart = turbines.ToDictionary(t => (UnitPart)NativePartitionIntegration.Get(t, "part"));
            if (turbines.Length != 8 || !parts.ContainsKey("Engine_02") || !parts.ContainsKey("Engine_05"))
                throw new InvalidOperationException("AAC-29 Courier engine owners changed.");
            float stockThrust = turbines.Sum(t => Read(t, "staticThrust"));
            var stockRatings = byPart.ToDictionary(pair => pair.Key, pair => Read(pair.Value, "staticThrust"));
            float fuelMin = turbines.Sum(t => Read(t, "fuelConsumptionMin"));
            float fuelMax = turbines.Sum(t => Read(t, "fuelConsumptionMax"));
            var active = new HashSet<Turbofan> { byPart[parts["Engine_02"]], byPart[parts["Engine_05"]] };
            var keptNozzles = new HashSet<JetNozzle>(active.SelectMany(Nozzles));
            BindPowerSources(root, turbines, active);
            var oldAudio = new HashSet<AudioSource>(
                turbines.Select(t => NativePartitionIntegration.Get(t, "turbineAudio") as AudioSource)
                .Concat(root.GetComponentsInChildren<JetNozzle>(true)
                    .Select(n => NativePartitionIntegration.Get(n, "thrustAudio") as AudioSource)).Where(s => s));
            var keptAudio = new HashSet<AudioSource>();
            foreach (var dead in turbines.Where(t => !active.Contains(t))) Object.DestroyImmediate(dead);
            foreach (var dead in root.GetComponentsInChildren<JetNozzle>(true).Where(n => !keptNozzles.Contains(n)))
                Object.DestroyImmediate(dead);

            foreach (var pair in parts.Where(p => LegacyOwner(p.Key)))
            {
                foreach (var collider in pair.Value.GetComponents<MeshCollider>())
                {
                    collider.sharedMesh = null;
                    collider.enabled = false;
                }
                if (!EngineOwner(pair.Key) && pair.Key != "Pylon_L_1" && pair.Key != "Pylon_R_1")
                    pair.Value.dragArea = 0;
            }
            RetireCourierMeshes(baked);

            BindSide("left", "R", "05", new Vector3(-12f, 6.801475f, 10.284008f));
            BindSide("right", "L", "02", new Vector3(12f, 6.816131f, 10.284008f));
            BindDownwash(root, active.OrderBy(t => root.InverseTransformPoint(t.transform.position).x).ToArray(), StaticThrustPerEngine);
            baked.ContactObjects = baked.ContactObjects.Where(c => !(c is MeshCollider collider) || collider.sharedMesh).ToArray();
            foreach (var source in oldAudio.Where(s => s && !keptAudio.Contains(s)))
                Object.DestroyImmediate(source);
            var doppler = NativePartitionIntegration.Get(aircraft, "dopplerSounds") as List<AudioSource>;
            if (doppler != null)
            {
                doppler.RemoveAll(s => !s);
                foreach (var source in keptAudio)
                    if (!doppler.Contains(source)) aircraft.RegisterDopplerSound(source);
            }
            return new Result { DryMass = baked.DryMass, StockThrust = stockThrust, TotalThrust = active.Count * StaticThrustPerEngine };

            void BindSide(string side, string suffix, string engineId, Vector3 axis)
            {
                var part = parts["Engine_" + engineId];
                string pylonId = "Pylon_" + suffix + "_1";
                var pylon = parts[pylonId];
                var turbine = byPart[part];
                // Keep the mount calibration from the loaded takeoff tests.
                var mountReferenceThrust = stockThrust * .5f;
                float oldPylonThrust = baked.Parts.Where(p => p.ParentId == pylonId && p.Part is UnitPart)
                    .Sum(p => stockRatings.TryGetValue((UnitPart)p.Part, out var rating) ? rating : 0f);
                if (stockRatings[part] <= 0 || oldPylonThrust <= 0)
                    throw new InvalidOperationException("AAC-29 donor mount rating is missing.");
                part.gameObject.AddComponent<Aac29MountRating>().Scale = mountReferenceThrust / stockRatings[part];
                pylon.gameObject.AddComponent<Aac29MountRating>().Scale = mountReferenceThrust / oldPylonThrust;
                var shape = Aac29Meshes.BoundsOf(side + "/core");
                var visual = Aac29Meshes.Attach(side + "/core", root, part.transform);
                var fan = Aac29Meshes.Attach(side + "/fan", root, part.transform);
                var pylonVisual = Aac29Meshes.Attach(side + "/pylon", root, pylon.transform);
                if (!visual || !pylonVisual) throw new InvalidOperationException("Missing AAC-29 " + side + " geometry.");
                Aac29PylonFit.AlignAftLip(visual, axis);
                var saddle = Aac29PylonFit.Build(visual, pylonVisual, axis);
                ConfigureLod(visual, side, root, part, pylon, fan, axis, shape, saddle);
                AttachHull(part, root, shape, axis);
                AttachPylon(pylon, root, pylonVisual);
                UpdateBounds(part);
                UpdateBounds(pylon);
                if (part.CenterOfMass) part.CenterOfMass.position = root.TransformPoint(shape.center);
                NativePartitionIntegration.Set(turbine, "staticThrust", StaticThrustPerEngine);
                NativePartitionIntegration.Set(turbine, "fuelConsumptionMin", fuelMin * .5f);
                NativePartitionIntegration.Set(turbine, "fuelConsumptionMax", fuelMax * .5f);
                NativePartitionIntegration.Set(turbine, "thrustVectoring", Vector3.zero);
                NativePartitionIntegration.Set(turbine, "thrustVectoringGain", Vector3.zero);
                NativePartitionIntegration.Set(turbine, "failureMessage", "GE9X " + side.ToUpperInvariant() + " FIRE");
                BindEngineDamage(turbine, part, pylon);
                if (NativePartitionIntegration.Get(turbine, "turbineAudio") is AudioSource spool && spool)
                {
                    var at = root.TransformPoint(new Vector3(axis.x, axis.y, shape.max.z - .45f));
                    var relocated = MoveSpoolAudio(spool, part.transform, at);
                    NativePartitionIntegration.Set(turbine, "turbineAudio", relocated);
                    keptAudio.Add(relocated);
                    NativePartitionIntegration.Set(turbine, "turbineMaxPitch", Read(turbine, "turbineMaxPitch") * .82f);
                }
                foreach (var nozzle in Nozzles(turbine))
                {
                    var at = root.TransformPoint(new Vector3(axis.x, axis.y, shape.min.z + .2f));
                    nozzle.transform.position = at;
                    if (NativePartitionIntegration.Get(nozzle, "thrustTransform") is Transform thrust && thrust)
                    {
                        thrust.position = at;
                        thrust.rotation = root.rotation;
                    }
                    if (NativePartitionIntegration.Get(nozzle, "thrustAudio") is AudioSource audio && audio)
                        keptAudio.Add(audio);
                    BindExhaustHeat(nozzle, root, shape.center);
                }
                if (fan)
                {
                    var rotor = fan.gameObject.AddComponent<Aac29Fan>();
                    rotor.Engine = turbine;
                    rotor.Axis = fan.InverseTransformPoint(root.TransformPoint(axis));
                    rotor.Renderers = fan.GetComponentsInChildren<MeshRenderer>(true);
                }
            }

            void UpdateBounds(AeroPart part)
            {
                var contacts = part.GetComponents<MeshCollider>().Where(c => c.sharedMesh).ToArray();
                var bounds = contacts[0].sharedMesh.bounds;
                foreach (var contact in contacts.Skip(1)) bounds.Encapsulate(contact.sharedMesh.bounds);
                int index = Array.IndexOf(baked.PartObjects, part);
                baked.PartBounds[index] = bounds;
                NativePartitionIntegration.Set(part, "bounds", bounds);
                NativePartitionIntegration.Set(part, "collisionSize", bounds.extents);
            }
        }

        private static void RetireCourierMeshes(BakedAirframe baked)
        {
            var root = baked.transform;
            var retired = new HashSet<MeshFilter>(baked.Parts.Where(p => LegacyOwner(p.Id))
                .SelectMany(p => p.Part.GetComponentsInChildren<MeshFilter>(true)));
            retired.UnionWith(baked.Surfaces.Where(s => LegacyOwner(s.PartId)).Select(s => s.Filter));
            retired.UnionWith(root.GetComponentsInChildren<MeshFilter>(true).Where(f => LegacyVisual(f.transform, root)));
            var mixed = baked.Surfaces.Where(s => s.SourceOriginal.Contains("EnginePair_InternalFrames_")).ToArray();
            var editedBatches = mixed.ToDictionary(s => s.Filter, s => new Dictionary<Mesh, Mesh>());
            var presentation = baked.GetComponent<CourierPresentationData>();
            if (presentation)
                for (int i = 0; i < presentation.Filters.Length; i++)
                    if (LegacyOwner(presentation.Owners[i])) retired.Add(presentation.Filters[i]);

            // The mesh references survive Instantiate. A renderer flag alone
            // lets the native clone, livery or LOD code display the old pods again.
            var empty = new Mesh { name = "AAC-29 retired Courier engine", subMeshCount = 1 };
            foreach (var filter in retired.Where(f => f))
            {
                filter.sharedMesh = empty;
                if (filter.TryGetComponent<Renderer>(out var renderer)) renderer.enabled = false;
            }
            foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(r => LegacyVisual(r.transform, root)))
            {
                skin.sharedMesh = empty;
                skin.enabled = false;
            }
            foreach (var surface in mixed)
            {
                var original = surface.Original;
                surface.Filter.sharedMesh = ReplaceSource(surface.Filter, surface.Filter.sharedMesh);
                surface.Original = ReplaceSource(surface.Filter, original);
                surface.Paint1 = ReplaceSource(surface.Filter, surface.Paint1);
                surface.Paint2 = ReplaceSource(surface.Filter, surface.Paint2);
                surface.SourceOriginal = string.Join("\n", surface.SourceOriginal.Split('\n')
                    .Where(name => !name.StartsWith("EnginePair_InternalFrames_", StringComparison.Ordinal)));
            }
            baked.Surfaces = baked.Surfaces.Where(s => !retired.Contains(s.Filter)).ToArray();
            baked.EncodeBindings();
            RewriteMeshSources(baked.DetailPaintFilters, baked.DetailPaintOriginals, baked.DetailPaint1, baked.DetailPaint2);
            if (presentation)
                RewriteMeshSources(presentation.Filters, presentation.Detailed, presentation.Balanced, presentation.Performance,
                    presentation.PlanningSources, presentation.BalancedPaint1, presentation.BalancedPaint2,
                    presentation.PerformancePaint1, presentation.PerformancePaint2, presentation.DetailedDamage1,
                    presentation.DetailedDamage2, presentation.BalancedDamage1, presentation.BalancedDamage2,
                    presentation.PerformanceDamage1, presentation.PerformanceDamage2);
            CurrentAirframeDamagePlugin.Log.LogInfo($"AAC29_RETIRED_COURIER_MESHES {retired.Count} mixedWingBatches={mixed.Length}");

            Mesh ReplaceSource(MeshFilter filter, Mesh source)
            {
                if (!source || !filter) return source;
                if (retired.Contains(filter)) return empty;
                if (!editedBatches.TryGetValue(filter, out var cache)) return source;
                if (!cache.TryGetValue(source, out var result))
                {
                    result = RemoveOldEngineFrame(source, root.worldToLocalMatrix * filter.transform.localToWorldMatrix);
                    cache.Add(source, result);
                }
                return result;
            }

            void RewriteMeshSources(MeshFilter[] filters, params Mesh[][] sources)
            {
                if (filters == null) return;
                foreach (var source in sources.Where(s => s != null && s.Length == filters.Length))
                    for (int i = 0; i < filters.Length; i++)
                        source[i] = ReplaceSource(filters[i], source[i]);
            }
        }

        private static Mesh RemoveOldEngineFrame(Mesh source, Matrix4x4 aircraftSpace)
        {
            // This baked batch combines three airbrake pins above 11.24 m with two old engine frames below 10.19 m.
            const float splitHeight = 10.7f;
            var vertices = source.vertices;
            var keep = vertices.Select(vertex => aircraftSpace.MultiplyPoint3x4(vertex).y > splitHeight).ToArray();
            var sections = new List<int>[source.subMeshCount];
            bool removed = false;
            for (int section = 0; section < sections.Length; section++)
            {
                var old = source.GetTriangles(section);
                var clean = sections[section] = new List<int>(old.Length);
                for (int i = 0; i < old.Length; i += 3)
                {
                    if (keep[old[i]] && keep[old[i + 1]] && keep[old[i + 2]])
                    {
                        clean.Add(old[i]);
                        clean.Add(old[i + 1]);
                        clean.Add(old[i + 2]);
                    }
                    else removed = true;
                }
            }
            if (!removed) return source;
            var result = Object.Instantiate(source);
            result.name = source.name + " (AAC-29 airbrake pins)";
            Bounds bounds = default;
            bool found = false;
            for (int section = 0; section < sections.Length; section++)
            {
                result.SetTriangles(sections[section], section, false);
                foreach (int index in sections[section])
                {
                    if (found) bounds.Encapsulate(vertices[index]);
                    else { bounds = new Bounds(vertices[index], Vector3.zero); found = true; }
                }
            }
            result.bounds = bounds;
            return result;
        }

        private static void BindDownwash(Transform root, Turbofan[] turbines, float thrust)
        {
            foreach (var effect in root.GetComponentsInChildren<Downwash>(true))
            {
                var old = (Array)NativePartitionIntegration.Get(effect, "downwashSources");
                var type = old.GetType().GetElementType();
                var sources = Array.CreateInstance(type, turbines.Length);
                for (int i = 0; i < turbines.Length; i++)
                {
                    var entry = Activator.CreateInstance(type, true);
                    var turbine = turbines[i];
                    NativePartitionIntegration.Set(entry, "thrustSourceObject", turbine.gameObject);
                    NativePartitionIntegration.Set(entry, "castTransform", Nozzles(turbine)[0].transform);
                    NativePartitionIntegration.Set(entry, "maxThrust", thrust);
                    sources.SetValue(entry, i);
                }
                NativePartitionIntegration.Set(effect, "downwashSources", sources);
            }
        }

        private static void BindPowerSources(Transform root, Turbofan[] old, HashSet<Turbofan> current)
        {
            var oldObjects = new HashSet<GameObject>(old.Select(e => e.gameObject));
            foreach (var supply in root.GetComponentsInChildren<PowerSupply>(true))
            {
                var sources = NativePartitionIntegration.Get(supply, "powerSources") as GameObject[];
                if (sources == null) continue;
                int oldCount = sources.Count(oldObjects.Contains);
                if (oldCount == 0) continue;
                var fixedSources = sources.Where(s => s && !oldObjects.Contains(s)).ToArray();
                NativePartitionIntegration.Set(supply, "powerSources", fixedSources.Concat(current.Select(t => t.gameObject)).ToArray());
                if (fixedSources.Length == 0)
                    NativePartitionIntegration.Set(supply, "chargePerRPM", Read(supply, "chargePerRPM") * oldCount / current.Count);
            }
        }

        private static AudioSource MoveSpoolAudio(AudioSource original, Transform owner, Vector3 point)
        {
            var anchor = new GameObject("AAC-29 turbine audio");
            anchor.layer = owner.gameObject.layer;
            anchor.transform.SetParent(owner, false);
            anchor.transform.position = point;
            var source = anchor.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.clip = original.clip;
            source.outputAudioMixerGroup = original.outputAudioMixerGroup;
            source.loop = original.loop;
            source.volume = original.volume;
            source.pitch = original.pitch;
            source.priority = original.priority;
            source.spatialize = original.spatialize;
            source.spatialBlend = original.spatialBlend;
            source.spread = original.spread;
            source.dopplerLevel = original.dopplerLevel;
            source.minDistance = original.minDistance;
            source.maxDistance = original.maxDistance;
            source.rolloffMode = original.rolloffMode;
            if (original.rolloffMode == AudioRolloffMode.Custom)
                source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, original.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
            return source;
        }

        private static void BindEngineDamage(Turbofan engine, AeroPart nacelle, AeroPart pylon)
        {
            var previous = (Array)NativePartitionIntegration.Get(engine, "criticalParts");
            var type = previous.GetType().GetElementType();
            var critical = Array.CreateInstance(type, 2);
            for (int i = 0; i < critical.Length; i++)
            {
                var entry = Activator.CreateInstance(type, true);
                var donor = previous.Cast<object>().FirstOrDefault(p => NativePartitionIntegration.Get(p, "part") as UnitPart == nacelle)
                    ?? previous.Cast<object>().FirstOrDefault();
                NativePartitionIntegration.Set(entry, "part", i == 0 ? nacelle : pylon);
                NativePartitionIntegration.Set(entry, "threshold", donor == null ? 50f : Read(donor, "threshold"));
                NativePartitionIntegration.Set(entry, "weight", donor == null ? 1f : Read(donor, "weight"));
                critical.SetValue(entry, i);
            }
            NativePartitionIntegration.Set(engine, "criticalParts", critical);
        }

        private static Mesh heatEmissionRing;

        private static void BindExhaustHeat(JetNozzle nozzle, Transform root, Vector3 center)
        {
            var settings = NativePartitionIntegration.Get(nozzle, "heatHaze");
            var effect = (ParticleSystem)NativePartitionIntegration.Get(settings, "system");
            if (!effect) return;

            // Keep the stock nozzle in charge of thrust and heat intensity.
            // Emit the distortion from the hot passage outside the solid cone.
            var localExit = new Vector3(center.x, center.y, Aac29ExhaustFinish.ExitZ - .02f);
            var shape = effect.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Mesh;
            shape.mesh = heatEmissionRing ? heatEmissionRing : heatEmissionRing = BuildHeatRing();
            shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
            shape.useMeshColors = false;
            shape.useMeshMaterialIndex = false;
            shape.normalOffset = 0f;
            shape.position = effect.transform.InverseTransformPoint(root.TransformPoint(localExit));
            shape.rotation = (Quaternion.Inverse(effect.transform.rotation) *
                Quaternion.LookRotation(-root.forward, root.up)).eulerAngles;
            shape.scale = Vector3.one;
            shape.randomPositionAmount = 0f;
            shape.randomDirectionAmount = 0f;
            shape.sphericalDirectionAmount = 0f;
        }

        private static Mesh BuildHeatRing()
        {
            const int segments = 32;
            var vertices = new Vector3[segments * 2];
            var normals = new Vector3[vertices.Length];
            var triangles = new int[segments * 6];
            for (int i = 0; i < segments; i++)
            {
                float angle = i * (2f * Mathf.PI / segments);
                var radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                int inner = i * 2;
                int next = (inner + 2) % vertices.Length;
                vertices[inner] = radial * .89f;
                vertices[inner + 1] = radial * 1.06f;
                normals[inner] = normals[inner + 1] = Vector3.forward;
                int triangle = i * 6;
                triangles[triangle] = inner;
                triangles[triangle + 1] = inner + 1;
                triangles[triangle + 2] = next + 1;
                triangles[triangle + 3] = inner;
                triangles[triangle + 4] = next + 1;
                triangles[triangle + 5] = next;
            }
            return new Mesh { name = "AAC-29 hot exhaust emission ring",
                vertices = vertices, normals = normals, triangles = triangles };
        }

        private static JetNozzle[] Nozzles(Turbofan engine) =>
            ((JetNozzle[])NativePartitionIntegration.Get(engine, "nozzles")).Where(n => n).ToArray();

        private static float Read(object value, string field) => (float)NativePartitionIntegration.Get(value, field);

        private static void ConfigureLod(Transform close, string side, Transform root, AeroPart owner, AeroPart pylon,
            Transform fan, Vector3 axis, Bounds shape, Renderer saddle)
        {
            var far = Aac29Meshes.Attach(side + "/lod", root, owner.transform);
            if (!far || !fan) throw new InvalidOperationException("Missing AAC-29 " + side + " engine LOD or fan.");
            Aac29PylonFit.AlignAftLip(far, axis);
            var structure = Aac29EngineDamage.Build(owner, pylon, close, far, axis, shape, side == "right");
            var high = close.GetComponentsInChildren<MeshRenderer>(true).Cast<Renderer>().ToList();
            high.AddRange(fan.GetComponentsInChildren<MeshRenderer>(true));
            var low = far.GetComponentsInChildren<MeshRenderer>(true).Cast<Renderer>().Concat(structure).Append(saddle).ToArray();
            fan.SetParent(close, true);
            far.SetParent(close, true);
            var lod = close.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.085f, high.ToArray()), new LOD(.004f, low) });
            lod.RecalculateBounds();
        }

        private static void AttachHull(AeroPart part, Transform root, Bounds bounds, Vector3 axis)
        {
            var colliders = part.GetComponents<MeshCollider>();
            if (colliders.Length != 3) throw new InvalidOperationException("AAC-29 native nacelle collider slots changed.");
            float length = bounds.size.z;
            float rx = bounds.extents.x * .93f, ry = bounds.extents.y * .92f;
            var fractions = new[] { .04f, .34f, .68f, .98f };
            var radii = new[] { .43f, .70f, 1f, .92f };
            var vertices = new Vector3[24];
            var triangles = new List<int>();
            for (int i = 0; i < 3; i++)
            {
                for (int ring = 0; ring < 2; ring++)
                    for (int k = 0; k < 12; k++)
                    {
                        float angle = k * Mathf.PI / 6f;
                        float r = radii[i + ring];
                        var point = new Vector3(axis.x + rx * r * Mathf.Cos(angle), axis.y + ry * r * Mathf.Sin(angle),
                            bounds.min.z + length * fractions[i + ring]);
                        vertices[ring * 12 + k] = part.transform.InverseTransformPoint(root.TransformPoint(point));
                    }
                triangles.Clear();
                for (int k = 0; k < 12; k++)
                {
                    int next = (k + 1) % 12;
                    triangles.AddRange(new[] { k, next, k + 12, next, next + 12, k + 12 });
                    if (k > 0 && k < 11) triangles.AddRange(new[] { 0, k + 1, k, 12, k + 12, k + 13 });
                }
                var hull = new Mesh { name = "AAC-29 GE9X convex segment " + i };
                hull.vertices = vertices;
                hull.triangles = triangles.ToArray();
                hull.RecalculateBounds();
                colliders[i].sharedMesh = hull;
                colliders[i].convex = true;
                colliders[i].enabled = true;
            }
        }

        private static void AttachPylon(AeroPart part, Transform root, Transform visual)
        {
            var collider = part.GetComponent<MeshCollider>();
            var source = visual.GetComponentInChildren<MeshFilter>(true).sharedMesh;
            var mesh = Object.Instantiate(source);
            mesh.name = "AAC-29 pylon collider";
            mesh.vertices = source.vertices.Select(v => part.transform.InverseTransformPoint(root.TransformPoint(v))).ToArray();
            mesh.RecalculateBounds();
            collider.sharedMesh = mesh;
            collider.convex = true;
            collider.enabled = true;
        }
    }

    internal sealed class Aac29MountRating : MonoBehaviour
    {
        [SerializeField] internal float Scale = 1f;
    }

    internal sealed class Aac29Fan : MonoBehaviour
    {
        [SerializeField] internal Turbofan Engine;
        [SerializeField] internal Vector3 Axis;
        [SerializeField] internal MeshRenderer[] Renderers;

        private void LateUpdate()
        {
            if (!Engine || Renderers == null || !Renderers.Any(r => r && r.enabled && r.isVisible)) return;
            transform.RotateAround(transform.TransformPoint(Axis), transform.forward, Engine.GetRPMRatio() * 1200f * Time.deltaTime);
        }
    }
}
