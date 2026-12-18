using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Japensou.NuclearOption.Superheavy
{
    // Original undercarriage meshes. The authored leg, oleo, fork and wheel transforms
    // remain the animation and damage anchors; the replacement kit adds no physics objects.
    internal sealed class SuperheavyGearDetail
    {
        private const int Paint = 0, Steel = 1, Chrome = 2, Rubber = 3, Brake = 4, Marker = 5;
        private static Material[] palette;
        private static DetailMesh forkLinkMesh, innerLinkMesh, torquePinMesh, upperSeatMesh, pistonMesh;
        private static readonly Dictionary<Vector2Int, DetailMesh> WheelMeshes = new Dictionary<Vector2Int, DetailMesh>();

        private readonly MeshRenderer bearingMount;
        private readonly Transform upperFrame;
        private readonly Transform lowerFrame;
        private readonly Transform firstLink;
        private readonly Transform secondLink;
        private readonly Transform elbowPin;
        private readonly Transform upperSeat;
        private readonly Transform piston;
        private readonly Vector3 lowerAnchor;
        private readonly float cuffOffset;
        private readonly Vector3 gland;
        private readonly float pistonBaseHeight;
        private readonly float upperLength;
        private readonly float lowerLength;
        private readonly float linkWidth;
        private bool posed;
        private Vector3 lastSeal;

        internal static SuperheavyGearDetail Bind(string key, Transform airframe, Transform leg,
            Transform axle, Transform fork, Transform[] wheels)
        {
            var originalLeg = FindAuthored(leg, "SHGT_GearLeg_" + key + "_Mesh");
            var originalAxle = FindAuthored(leg, "SHGT_GearAxle_" + key + "_Mesh");
            if (!originalLeg || !originalAxle || !leg || !axle || !fork)
                return Reject(key, $"fitting renderers {!!originalLeg}/{!!originalAxle}; branch: " +
                    string.Join(", ", leg.GetComponentsInChildren<MeshRenderer>(true).Select(renderer => renderer.name)));

            var wheelSources = new Renderer[wheels.Length];
            var dimensions = new Vector2[wheels.Length];
            for (int i = 0; i < wheels.Length; i++)
            {
                var pivot = wheels[i];
                var renderer = FindAuthored(pivot, pivot.name + "_Mesh");
                var filter = renderer ? renderer.GetComponent<MeshFilter>() : null;
                if (!filter || !filter.sharedMesh)
                    return Reject(key, $"missing mesh below {pivot.name}; branch: " +
                        string.Join(", ", pivot.GetComponentsInChildren<MeshRenderer>(true).Select(item => item.name)));

                Vector3 up = airframe.up;
                Vector3 right = airframe.right;
                Bounds bounds = filter.sharedMesh.bounds;
                var extents = bounds.extents;
                float radius = 0f, width = 0f;
                for (int corner = 0; corner < 8; corner++)
                {
                    var offset = new Vector3((corner & 1) == 0 ? -extents.x : extents.x,
                        (corner & 2) == 0 ? -extents.y : extents.y,
                        (corner & 4) == 0 ? -extents.z : extents.z);
                    var point = filter.transform.TransformPoint(bounds.center + offset) - pivot.position;
                    radius = Mathf.Max(radius, Mathf.Abs(Vector3.Dot(point, up)));
                    width = Mathf.Max(width, Mathf.Abs(Vector3.Dot(point, right)));
                }
                if (radius < .4f || radius > 1.1f || width < .10f || width > .42f)
                    return Reject(key, $"unexpected tyre dimensions from {renderer.name}: radius {radius:F3}, half-width {width:F3}");
                dimensions[i] = new Vector2(radius, width);
                wheelSources[i] = renderer;
            }

            Vector3 strutUp = (leg.position - axle.position).normalized;
            float length = Vector3.Distance(leg.position, axle.position);
            if (length < .85f || length > 10f ||
                !EnsureResources(originalLeg.sharedMaterials.FirstOrDefault(material => material)))
                return Reject(key, $"unsupported oleo length {length:F3} or unavailable material shader");

            Vector3 forward = Vector3.ProjectOnPlane(airframe.forward, strutUp).normalized;
            Quaternion attitude = Quaternion.LookRotation(forward, strutUp);
            var detail = new SuperheavyGearDetail(key == "Nose", leg, fork, attitude, length,
                dimensions[0].x, airframe, wheels);
            for (int i = 0; i < wheels.Length; i++)
            {
                // Keep the source renderer with its original transform and bounds for
                // the native detached wheel collider, even when the wheel is steered.
                wheelSources[i].forceRenderingOff = true;
                // Legacy artist pivots carry the OBJ centimetre-to-metre scale.
                // A world-unit display frame keeps all replacement dimensions in metres.
                bool leftOfAxle = Vector3.Dot(wheels[i].position - axle.position, airframe.right) < 0f;
                var wheelAttitude = Quaternion.LookRotation(leftOfAxle ? -airframe.forward : airframe.forward, airframe.up);
                var tireFrame = Frame(wheels[i], "Undercarriage wheel axis", wheels[i].position, wheelAttitude);
                Render(tireFrame, "Undercarriage tire and hub", WheelMesh(dimensions[i].x, dimensions[i].y - (key == "Nose" ? .018f : 0f)));
            }

            originalLeg.forceRenderingOff = true;
            originalAxle.forceRenderingOff = true;
            var originalFork = FindAuthored(fork, "SHGT_NoseForkPivot_Mesh");
            if (originalFork) originalFork.forceRenderingOff = true;
            detail.Refresh();
            ConfigureLod(leg, detail.bearingMount);
            return detail;
        }

        private static SuperheavyGearDetail Reject(string axle, string reason)
        {
            Debug.LogWarning($"Superheavy detailed landing gear {axle}: {reason}");
            return null;
        }

        private SuperheavyGearDetail(bool nose, Transform leg, Transform fork, Quaternion attitude,
            float length, float wheelRadius, Transform airframe, Transform[] wheels)
        {
            float r = wheelRadius;
            float pistonTop = Mathf.Clamp(length * .46f, .78f * r, 1.7f * r);
            pistonBaseHeight = .34f * r;
            linkWidth = (nose ? .14f : .18f) * r;
            cuffOffset = .24f * r;
            float upperAnchorHeight = pistonTop + cuffOffset;
            lowerAnchor = new Vector3(0f, .40f * r, -.31f * r);
            upperLength = (upperAnchorHeight - lowerAnchor.y) * .62f + .16f * r;
            lowerLength = (upperAnchorHeight - lowerAnchor.y) * .51f + .15f * r;

            upperFrame = Frame(leg, "Undercarriage upper fitting", leg.position, attitude);
            lowerFrame = Frame(fork, "Undercarriage steering and axle", fork.position, attitude);
            bearingMount = BuildBearingMount(leg, airframe, r, nose);
            var upper = new Fabrication();
            var top = Vector3.zero;
            gland = Vector3.down * (length - pistonTop);
            Vector3 seal = gland;
            // The existing authored mouth cuts are 0.48 m and roughly 1.0 m
            // below the main and nose pivots, respectively. The collar steps
            // just clear the lower face, inside the original aperture width.
            float mouth = (nose ? 1f : .48f) / Mathf.Max(.9f, Vector3.Dot(upperFrame.up, airframe.up));
            var shoulder = Vector3.down * mouth;
            float castRadius = (nose ? .32f : .26f) * r;
            float barrelRadius = (nose ? .263f : .214f) * r;
            var barrelAxis = Vector3.down;
            float barrelLength = -seal.y;
            upper.Lathe(top, barrelAxis, new[]
            {
                new Vector2(0f, 0f), new Vector2(0f, castRadius * .91f),
                new Vector2(.13f * r, castRadius), new Vector2(mouth - .14f * r, castRadius),
                new Vector2(mouth + .048f * r, castRadius * .88f), new Vector2(mouth + .22f * r, barrelRadius),
                new Vector2(barrelLength, barrelRadius), new Vector2(barrelLength, 0f)
            }, Paint, 20, false);
            upper.Lathe(top, barrelAxis, new[]
            {
                new Vector2(mouth + .01f * r, castRadius * .875f),
                new Vector2(mouth + .015f * r, castRadius * .94f),
                new Vector2(mouth + .085f * r, castRadius * .94f),
                new Vector2(mouth + .13f * r, castRadius * .86f),
                new Vector2(mouth + .13f * r, castRadius * .815f)
            }, Steel, 20, true);
            upper.Round(seal + Vector3.up * (.18f * r), seal - Vector3.up * (.025f * r), r * .23f, Steel, 16);
            upper.Round(seal, seal - Vector3.up * (.058f * r), r * .172f, Rubber, 16, bevelEdges: false);

            Vector3 pinAxis = upperFrame.InverseTransformDirection(airframe.right);
            upper.Round(-pinAxis * (.43f * r), pinAxis * (.43f * r), (nose ? .21f : .18f) * r, Steel, 16, bevelEdges: false);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 pinEnd = pinAxis * side * (.42f * r);
                upper.Round(pinEnd, pinAxis * side * (.52f * r), .125f * r, Steel, 12);
                upper.Round(pinAxis * side * (.51f * r), pinAxis * side * (.55f * r), .078f * r, Brake, 8, bevelEdges: false);
                Vector3 axis = Vector3.right * side;
                // Short clipped hydraulic runs set into the casting.
                for (int line = 0; line < 2; line++)
                {
                    Vector3 start = shoulder + axis * ((.20f + .05f * line) * r) + Vector3.forward * (.10f * r);
                    Vector3 elbow = start + Vector3.forward * (.125f * r) - Vector3.up * (.11f * r);
                    Vector3 end = new Vector3(start.x, seal.y + .21f * r, elbow.z);
                    upper.Round(start, elbow, r * .025f, Brake, 6, bevelEdges: false);
                    upper.Round(elbow, end, r * .025f, Brake, 6, bevelEdges: false);
                    Vector3 entry = seal + axis * (.13f * r) + Vector3.forward * (.12f * r);
                    upper.Round(end, entry, r * .025f, Brake, 6, bevelEdges: false);
                    upper.Round(Vector3.Lerp(end, entry, .66f), Vector3.Lerp(end, entry, .90f),
                        .042f * r, Steel, 6, bevelEdges: false);
                    upper.Round(end + Vector3.up * (.12f * r), end + Vector3.up * (.18f * r), r * .05f, Steel, 6, bevelEdges: false);
                }
            }
            Vector3 lockTop = shoulder + Vector3.up * (.11f * r) + Vector3.forward * (.14f * r);
            Vector3 lockKnee = shoulder - Vector3.up * (.31f * r) + Vector3.forward * (.35f * r);
            Vector3 lockFoot = shoulder - Vector3.up * (.70f * r) + Vector3.forward * (.13f * r);
            upper.Round(lockTop, lockKnee, .066f * r, Steel, 8, bevelEdges: false);
            upper.Round(lockKnee, lockFoot, .055f * r, Paint, 8, bevelEdges: false);
            upper.Round(lockKnee - Vector3.right * (.088f * r), lockKnee + Vector3.right * (.088f * r),
                .092f * r, Steel, 10, bevelEdges: false);
            foreach (Vector3 joint in new[] { lockTop, lockFoot })
                upper.Round(joint - Vector3.right * (.12f * r), joint + Vector3.right * (.12f * r),
                    .075f * r, Paint, 10, bevelEdges: false);
            Render(upperFrame, "Trunnion, cast mouth collar and upper drag lock", upper.Finish("Undergear upper fitting"), true);

            var lower = new Fabrication();
            var cuff = Vector3.up * (.52f * r);
            lower.Round(cuff - Vector3.up * (.16f * r), cuff + Vector3.up * (.16f * r), .24f * r, Paint, 16);
            lower.Round(cuff - Vector3.up * (.115f * r), cuff - Vector3.up * (.055f * r), .252f * r, Steel, 16, bevelEdges: false);
            lower.Round(cuff + Vector3.up * (.125f * r), cuff + Vector3.up * (.158f * r), .252f * r, Marker, 16, bevelEdges: false);
            var carrier = Vector3.up * (.13f * r);
            lower.Round(carrier, cuff, .18f * r, Paint, 12, bevelEdges: false);

            var wheelCenters = wheels.Select(wheel => lowerFrame.InverseTransformPoint(wheel.position))
                .OrderBy(point => point.x).ToArray();
            Vector3 port = wheelCenters[0];
            Vector3 starboard = wheelCenters[wheelCenters.Length - 1];
            Vector3 axleCenter = (port + starboard) * .5f;
            Vector3 axleAxis = (starboard - port).normalized;
            lower.Round(carrier, axleCenter, .156f * r, Paint, 10, bevelEdges: false);
            lower.Round(port, starboard, .145f * r, Steel, 12, bevelEdges: false);
            foreach (Vector3 wheel in wheelCenters)
            {
                Vector3 outward = axleAxis * Mathf.Sign(Vector3.Dot(wheel - axleCenter, axleAxis));
                lower.Round(wheel - outward * (.30f * r), wheel - outward * (.16f * r),
                    .24f * r, Brake, 16, bevelEdges: false);
            }

            Vector3 steeringDrive = cuff + Vector3.right * (.25f * r);
            lower.Round(steeringDrive - Vector3.forward * (.18f * r), steeringDrive + Vector3.forward * (.16f * r),
                .07f * r, Steel, 10);
            lower.Round(steeringDrive + Vector3.forward * (.15f * r), steeringDrive + Vector3.forward * (.24f * r),
                .047f * r, Chrome, 10);
            lower.Round(lowerAnchor - Vector3.right * (.12f * r),
                lowerAnchor + Vector3.right * (.12f * r), .095f * r, Steel, 10, bevelEdges: false);
            Render(lowerFrame, "Steering cuff, axle carrier and brake packs", lower.Finish("Undergear lower fitting"), true);

            piston = Render(lowerFrame, "Articulated polished oleo", pistonMesh);
            firstLink = Render(lowerFrame, "Upper forked torque link", forkLinkMesh);
            secondLink = Render(lowerFrame, "Lower inner torque link", innerLinkMesh);
            elbowPin = Render(lowerFrame, "Torque link knee pin", torquePinMesh);
            upperSeat = Render(lowerFrame, "Torque link swivel seat and upper pin", upperSeatMesh);
            upperSeat.localScale = new Vector3(linkWidth * 1.18f, linkWidth, -.98f * lowerAnchor.z);
        }

        internal void Refresh()
        {
            if (!upperFrame || !lowerFrame)
                return;
            Vector3 seal = lowerFrame.InverseTransformPoint(upperFrame.TransformPoint(gland));
            // Axle translation moves the lower fitting and wheels. An equal rotation
            // of the cuff and piston keeps the two torque-link hinge axes parallel.
            if (posed && (lastSeal - seal).sqrMagnitude < .000001f) return;
            posed = true;
            lastSeal = seal;
            Vector3 upper = seal + new Vector3(0f, cuffOffset, lowerAnchor.z);
            upperSeat.localPosition = upper;
            Vector3 separation = upper - lowerAnchor;
            float distance = Mathf.Max(separation.magnitude, .01f);
            Vector3 along = separation / distance;
            float projection = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2f * distance);
            float offset = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - projection * projection));
            Vector3 aft = Vector3.ProjectOnPlane(Vector3.back, along).normalized;
            Vector3 knee = lowerAnchor + along * projection + aft * offset;
            Segment(firstLink, knee, upper, linkWidth);
            Segment(secondLink, lowerAnchor, knee, linkWidth);
            elbowPin.localPosition = knee;
            elbowPin.localScale = new Vector3(linkWidth * 1.18f, linkWidth * .86f, linkWidth * .86f);
            Segment(piston, Vector3.up * pistonBaseHeight, seal, linkWidth * .80f);
        }


        private static void Segment(Transform segment, Vector3 start, Vector3 end, float width)
        {
            Vector3 delta = end - start;
            segment.localPosition = start;
            segment.localRotation = Quaternion.LookRotation(delta, Vector3.forward);
            segment.localScale = new Vector3(width, width, Mathf.Max(.001f, delta.magnitude));
        }

        private static MeshRenderer BuildBearingMount(Transform leg, Transform aircraft, float radius, bool nose)
        {
            // This bracket is fixed to the existing attachment. The leg can
            // fold or break away from it without carrying the bearing seat.
            var frame = Frame(leg.parent, "Undercarriage fixed trunnion seat", leg.position, aircraft.rotation);
            var mount = new Fabrication();
            float bore = (nose ? .225f : .197f) * radius;
            float span = (nose ? .42f : .46f) * radius;
            float rim = bore + .083f * radius;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 axis = Vector3.right * side;
                mount.Lathe(axis * span, axis, new[]
                {
                    new Vector2(-.085f * radius, bore), new Vector2(-.085f * radius, rim - .03f * radius),
                    new Vector2(-.035f * radius, rim), new Vector2(.06f * radius, rim),
                    new Vector2(.095f * radius, rim - .03f * radius), new Vector2(.095f * radius, bore)
                }, Paint, 14, true);
                var seat = axis * (span + .023f * radius);
                var pad = seat + Vector3.up * (.35f * radius);
                mount.Round(seat + Vector3.up * (.16f * radius), pad, .13f * radius, Paint, 10, bevelEdges: false);
                if (nose)
                {
                    // This rib terminates on the aft half of the nose well roof:
                    // the wheels swing forward of this bulkhead.
                    Vector3 roof = axis * .82f + Vector3.up * 1.54f - Vector3.forward * .13f;
                    Vector3 riser = Vector3.Lerp(pad, roof, .38f);
                    mount.Round(pad, riser, .115f * radius, Paint, 10, bevelEdges: false);
                    mount.Round(riser, roof, .097f * radius, Paint, 10, bevelEdges: false);
                    mount.Round(roof - Vector3.forward * .16f, roof + Vector3.forward * .16f,
                        .103f * radius, Steel, 10, bevelEdges: false);
                }
                mount.Round(pad - Vector3.forward * (.14f * radius), pad + Vector3.forward * (.14f * radius),
                    .106f * radius, Steel, 10, bevelEdges: false);
                for (int bolt = -1; bolt <= 1; bolt += 2)
                {
                    Vector3 head = pad + Vector3.forward * (bolt * .14f * radius);
                    mount.Round(head - Vector3.up * (.07f * radius), head - Vector3.up * (.10f * radius),
                        .036f * radius, Steel, 6, bevelEdges: false);
                }
            }
            return Render(frame, "Recessed fixed fork bearings", mount.Finish("Undergear fixed bearing seat"), true)
                .GetComponent<MeshRenderer>();
        }

        private static void ConfigureLod(Transform leg, MeshRenderer mount)
        {
            Renderer[] details = leg.GetComponentsInChildren<MeshRenderer>(true)
                .Where(renderer => renderer.sharedMaterials.Any(material =>
                    material && material.name.StartsWith("Undercarriage | ", StringComparison.Ordinal)))
                .Cast<Renderer>().Append(mount).ToArray();
            var host = new GameObject("Undercarriage detail LOD");
            host.transform.SetParent(leg, false);
            var lod = host.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.02f, details) });
            lod.RecalculateBounds();
            lod.SetLODs(new[] { new LOD(Mathf.Clamp(lod.size / 520f, .001f, .025f), details) });
        }

        private static Renderer FindAuthored(Transform root, string name)
        {
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
                if (renderer.name == name)
                    return renderer;
            return null;
        }

        private static Transform Frame(Transform parent, string name, Vector3 position, Quaternion rotation)
        {
            var frame = new GameObject(name).transform;
            frame.SetPositionAndRotation(position, rotation);
            frame.SetParent(parent, true);
            return frame;
        }

        private readonly struct DetailMesh
        {
            internal readonly Mesh Mesh;
            internal readonly Material[] Materials;

            internal DetailMesh(Mesh mesh, Material[] materials)
            {
                Mesh = mesh;
                Materials = materials;
            }
        }

        private static Transform Render(Transform parent, string name, DetailMesh section, bool ownMesh = false)
        {
            var obj = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            obj.transform.SetParent(parent, false);
            obj.GetComponent<MeshFilter>().sharedMesh = section.Mesh;
            obj.GetComponent<MeshRenderer>().sharedMaterials = section.Materials;
            if (ownMesh) obj.AddComponent<SuperheavyOwnedGearMesh>().Mesh = section.Mesh;
            return obj.transform;
        }

        private static bool EnsureResources(Material source)
        {
            if (palette != null) return true;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader && source) shader = source.shader;
            if (!shader) return false;
            palette = new[]
            {
                Surface(shader, "Grey zinc primer", Paint),
                Surface(shader, "Satin alloy", Steel),
                Surface(shader, "Polished oleo", Chrome),
                Surface(shader, "Tyre sidewalls and tread", Rubber),
                Surface(shader, "Phosphated brake steel", Brake),
                Surface(shader, "Hydraulic witness band", Marker)
            };
            var pin = new Fabrication();
            pin.Round(Vector3.left * .77f, Vector3.right * .77f, .21f, Steel, 10, bevelEdges: false);
            pin.Round(Vector3.left * .87f, Vector3.left * .73f, .36f, Brake, 10, bevelEdges: false);
            pin.Round(Vector3.right * .73f, Vector3.right * .87f, .36f, Brake, 10, bevelEdges: false);
            torquePinMesh = pin.Finish("Undergear shared hinge pin");
            var seat = new Fabrication();
            seat.Round(Vector3.zero, Vector3.forward * 1.18f, .58f, Paint, 12, bevelEdges: false);
            seat.Round(Vector3.forward * .68f, Vector3.forward * 1.26f, .77f, Steel, 12, bevelEdges: false);
            seat.Round(Vector3.left * .86f, Vector3.right * .86f, .25f, Steel, 10, bevelEdges: false);
            seat.Round(Vector3.left * .98f, Vector3.left * .83f, .34f, Brake, 8, bevelEdges: false);
            seat.Round(Vector3.right * .83f, Vector3.right * .98f, .34f, Brake, 8, bevelEdges: false);
            upperSeatMesh = seat.Finish("Undergear shared torque-link mounting seat");
            var outerLink = new Fabrication();
            outerLink.LinkCheek(-.52f, .26f);
            outerLink.LinkCheek(.52f, .26f);
            forkLinkMesh = outerLink.Finish("Undergear shared forked torque link");
            var innerLink = new Fabrication();
            innerLink.LinkCheek(0f, .42f);
            innerLinkMesh = innerLink.Finish("Undergear shared inner torque link");
            var sleeve = new Fabrication();
            sleeve.Round(Vector3.zero, Vector3.forward, 1f, Chrome, 16, bevelEdges: false);
            pistonMesh = sleeve.Finish("Undergear shared oleo piston");
            return true;
        }

        private static Texture2D tyreTexture;

        internal static void PrepareTextures()
        {
            SuperheavyGearMetalFinish.Prepare();
            if (!tyreTexture)
                tyreTexture = TyreTexture();
        }

        private static Material Surface(Shader shader, string name, int slot)
        {
            var material = new Material(shader) { name = "Undercarriage | " + name };
            if (slot == Rubber)
            {
                material.SetColor("_BaseColor", Color.white);
                material.SetFloat("_Metallic", 0f);
                material.SetFloat("_Smoothness", .27f);
                material.SetTexture("_BaseMap", tyreTexture ? tyreTexture : (tyreTexture = TyreTexture()));
            }
            else
            {
                SuperheavyGearMetalFinish.Apply(material, slot);
            }
            material.enableInstancing = true;
            return material;
        }

        private static Texture2D TyreTexture()
        {
            const int width = 512, height = 256;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
            {
                name = "Courier family | original moulded tyre and worn tread",
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp,
            };

            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                float v = (y + .5f) / height;
                float sidewall = Mathf.Min(v, 1f - v);
                float contact = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.27f, .39f, sidewall));
                float concentric = 5f * Rib(sidewall, .080f, .009f) - 4f * Rib(sidewall, .093f, .013f) +
                    3f * Rib(sidewall, .205f, .010f) - 5f * Rib(sidewall, .234f, .011f);
                float bead = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.023f, .093f, sidewall));
                for (int x = 0; x < width; x++)
                {
                    float angle = (x + .5f) * (2f * Mathf.PI / width);
                    float a = Mathf.Cos(angle), b = Mathf.Sin(angle);
                    float patch = Mathf.PerlinNoise(21.7f + 3f * a + 8f * sidewall, 34.4f + 3f * b - 3f * sidewall) - .5f;
                    float grain = Mathf.PerlinNoise(11f + 32f * a + 120f * v, 17f + 32f * b - 35f * v) - .5f;
                    uint hash = unchecked((uint)(x + 1 + y * width) * 2654435761u);
                    hash ^= hash >> 13;
                    float speckle = (hash & 255u) / 255f - .5f;
                    float rubber = 43f - 8f * (1f - bead) + 6f * contact + concentric +
                        patch * (13f + 9f * contact) + 5f * grain + 3f * speckle;
                    // Small mould witness marks, with the loaded tread kept clean.
                    float mould = Mathf.Repeat((x + .5f) * 8f / width, 1f);
                    if (mould > .20f && mould < .26f)
                        rubber += 5f * Rib(sidewall, .174f, .008f);
                    byte level = (byte)Mathf.RoundToInt(Mathf.Clamp(rubber, 22f, 63f));
                    pixels[x + y * width] = new Color32(level, (byte)(level - 1), level, 255);
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private static float Rib(float v, float location, float width) =>
            1f - Mathf.SmoothStep(0f, 1f, Mathf.Abs(v - location) / width);

        private static DetailMesh WheelMesh(float radius, float width)
        {
            var key = new Vector2Int(Mathf.RoundToInt(radius * 1000f), Mathf.RoundToInt(width * 1000f));
            if (WheelMeshes.TryGetValue(key, out var mesh)) return mesh;
            var tire = new Fabrication();
            // x is the spin axis. The shoulders roll into five circumferential
            // grooves with a small floor radius; retain the old wheel envelope.
            var x = new[] { -1f,-1f,-.92f,-.72f,-.56f,-.50f,-.45f,-.39f,-.18f,-.125f,-.07f,-.025f,
                .025f,.07f,.125f,.18f,.39f,.45f,.50f,.56f,.72f,.92f,1f,1f };
            var y = new[] { .46f,.72f,.89f,.976f,1f,1f,.974f,.999f,1f,1f,.974f,1f,
                1f,.974f,1f,1f,.999f,.974f,1f,1f,.976f,.89f,.72f,.46f };
            var profile = new Vector2[x.Length];
            var tyreUv = new float[x.Length];
            for (int i = 0; i < x.Length; i++)
            {
                profile[i] = new Vector2(x[i] * width, y[i] * radius);
                // Unfold the radial sidewalls separately from the tread.
                // The original axial projection collapsed the first two bands.
                tyreUv[i] = .30f + .40f * Mathf.InverseLerp(-.72f, .72f, x[i]);
            }
            tyreUv[0] = .025f;
            tyreUv[1] = .125f;
            tyreUv[2] = .225f;
            tyreUv[tyreUv.Length - 3] = .775f;
            tyreUv[tyreUv.Length - 2] = .875f;
            tyreUv[tyreUv.Length - 1] = .975f;
            // Keep the sidewall curve and all tread grooves. Twenty-eight sides
            // retain the four cardinal spokes that define the tyre bounds.
            tire.Lathe(Vector3.zero, Vector3.right, profile, Rubber, 28, true, smooth: true, axialUv: tyreUv);
            const int hubSides = 24;
            tire.Lathe(Vector3.zero, Vector3.right, new[]
            {
                new Vector2(width * .91f, .46f * radius), new Vector2(width * .99f, .46f * radius),
                new Vector2(width * .995f, .36f * radius), new Vector2(width * .91f, .34f * radius),
                new Vector2(width * .91f, .182f * radius)
            }, Paint, hubSides, false);
            tire.Lathe(Vector3.zero, Vector3.right, new[]
            {
                new Vector2(width * .91f, .182f * radius), new Vector2(width * .985f, .182f * radius),
                new Vector2(width * .99f, .155f * radius), new Vector2(width * .99f, .114f * radius)
            }, Steel, hubSides, false);
            tire.Lathe(Vector3.zero, Vector3.right, new[]
            {
                new Vector2(width * .99f, .114f * radius), new Vector2(width, .106f * radius), new Vector2(width, 0f)
            }, Paint, hubSides, false);

            // The inner face seats against the brake pack, so a single dished
            // surface takes the place of a second decorative hub and bolts.
            tire.Lathe(Vector3.zero, Vector3.left, new[]
            {
                new Vector2(width * .93f, .46f * radius), new Vector2(width * .89f, .40f * radius),
                new Vector2(width * .74f, .28f * radius), new Vector2(width * .74f, 0f)
            }, Brake, hubSides, false);
            for (int bolt = 0; bolt < 10; bolt++)
            {
                float angle = bolt * (Mathf.PI * 2f / 10f);
                var circle = new Vector3(0f, Mathf.Cos(angle), Mathf.Sin(angle)) * (.274f * radius);
                tire.Round(circle + Vector3.right * (width * .907f), circle + Vector3.right * (width * .97f),
                    .032f * radius, Brake, 6, bevelEdges: false);
            }
            mesh = tire.Finish("Undergear multi-groove tire and machined hub");
            WheelMeshes.Add(key, mesh);
            return mesh;
        }

        private sealed class Fabrication
        {
            private readonly List<Vector3> points = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> texcoords = new List<Vector2>();
            private readonly List<int>[] indices = Enumerable.Range(0, 6).Select(index => new List<int>()).ToArray();

            internal void Round(Vector3 start, Vector3 end, float radius, int material, int sides, bool bevelEdges = true)
            {
                Vector3 axis = end - start;
                float length = axis.magnitude;
                if (length < .001f) return;
                if (!bevelEdges)
                {
                    Lathe(start, axis / length, new[]
                    {
                        Vector2.zero, new Vector2(0f, radius), new Vector2(length, radius), new Vector2(length, 0f)
                    }, material, sides, false);
                    return;
                }
                float bevel = Mathf.Min(length * .16f, radius * .22f);
                Lathe(start, axis / length, new[]
                {
                    new Vector2(0f, 0f), new Vector2(0f, radius - bevel),
                    new Vector2(bevel, radius), new Vector2(length - bevel, radius),
                    new Vector2(length, radius - bevel), new Vector2(length, 0f)
                }, material, sides, false);
            }

            internal void LinkCheek(float center, float thickness)
            {
                float half = thickness * .5f;
                const float nose = .425f, bore = .185f;
                var eye = new[]
                {
                    new Vector2(-half, bore), new Vector2(-half, nose),
                    new Vector2(half, nose), new Vector2(half, bore)
                };
                var endProfile = new Vector3(1f, 1f, .24f);
                Lathe(new Vector3(center, 0f, 0f), Vector3.right, eye, Steel, 12, true, radialScale: endProfile);
                Lathe(new Vector3(center, 0f, 1f), Vector3.right, eye, Steel, 12, true, radialScale: endProfile);
                var web = new[]
                {
                    new Vector2(0f, .28f), new Vector2(.30f, .215f),
                    new Vector2(.70f, .215f), new Vector2(1f, .28f)
                };
                Lathe(new Vector3(center, 0f, 0f), Vector3.forward, web, Paint, 8, false,
                    radialScale: new Vector3(half / .28f, 1f, 1f));
            }

            internal void Lathe(Vector3 position, Vector3 axis, Vector2[] profile, int material, int sides,
                bool close, bool smooth = false, Vector3? radialScale = null, float[] axialUv = null)
            {
                Vector3 lateral = Vector3.Cross(axis, Mathf.Abs(axis.y) > .90f ? Vector3.forward : Vector3.up).normalized;
                Vector3 vertical = Vector3.Cross(axis, lateral);
                int bands = close ? profile.Length : profile.Length - 1;
                Vector3 scale = radialScale ?? Vector3.one;
                Vector3 reciprocalScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
                float lower = profile.Min(point => point.x), upper = profile.Max(point => point.x);
                float largestRadius = profile.Max(point => point.y);
                Vector2 Outline(Vector2 p, Vector2 q) => new Vector2(p.y - q.y, q.x - p.x).normalized;
                for (int band = 0; band < bands; band++)
                {
                    int next = (band + 1) % profile.Length;
                    Vector2 a = profile[band], b = profile[next];
                    if ((b - a).sqrMagnitude < 1e-9f) continue;
                    float uvA = axialUv == null ? Mathf.InverseLerp(lower, upper, a.x) : axialUv[band];
                    float uvB = axialUv == null ? Mathf.InverseLerp(lower, upper, b.x) : axialUv[next];
                    bool flatEnd = axialUv == null && Mathf.Abs(a.x - b.x) < .00001f && largestRadius > .00001f;
                    Vector2 outlineA = Outline(a, b), outlineB = outlineA;
                    if (smooth)
                    {
                        outlineA = (outlineA + Outline(profile[(band + profile.Length - 1) % profile.Length], a)).normalized;
                        outlineB = (outlineB + Outline(b, profile[(band + 2) % profile.Length])).normalized;
                    }
                    int start = points.Count;
                    for (int spoke = 0; spoke <= sides; spoke++)
                    {
                        float u = (float)spoke / sides;
                        float angle = u * Mathf.PI * 2f;
                        Vector3 radial = lateral * Mathf.Cos(angle) + vertical * Mathf.Sin(angle);
                        points.Add(position + axis * a.x + Vector3.Scale(radial, scale) * a.y);
                        points.Add(position + axis * b.x + Vector3.Scale(radial, scale) * b.y);
                        normals.Add(Vector3.Scale(outlineA.x * axis + outlineA.y * radial, reciprocalScale).normalized);
                        normals.Add(Vector3.Scale(outlineB.x * axis + outlineB.y * radial, reciprocalScale).normalized);
                        if (flatEnd)
                        {
                            // Flat cap faces need area in the map. An axial strip
                            // would pull one line of grime into every spoke.
                            var cap = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (.43f / largestRadius);
                            texcoords.Add(Vector2.one * .5f + cap * a.y);
                            texcoords.Add(Vector2.one * .5f + cap * b.y);
                        }
                        else
                        {
                            texcoords.Add(new Vector2(u, uvA));
                            texcoords.Add(new Vector2(u, uvB));
                        }
                    }

                    for (int spoke = 0; spoke < sides; spoke++)
                    {
                        int i = start + spoke * 2;
                        if (a.y > 0f)
                        {
                            indices[material].Add(i);
                            indices[material].Add(i + 2);
                            indices[material].Add(i + 3);
                        }
                        if (b.y > 0f)
                        {
                            indices[material].Add(i);
                            indices[material].Add(i + 3);
                            indices[material].Add(i + 1);
                        }
                    }
                }
            }

            internal DetailMesh Finish(string name)
            {
                int[] surfaces = Enumerable.Range(0, indices.Length).Where(i => indices[i].Count > 0).ToArray();
                var mesh = new Mesh { name = name, subMeshCount = surfaces.Length };
                mesh.SetVertices(points);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, texcoords);
                for (int i = 0; i < surfaces.Length; i++)
                    mesh.SetTriangles(indices[surfaces[i]], i, false);
                mesh.RecalculateBounds();
                mesh.UploadMeshData(false);
                return new DetailMesh(mesh, surfaces.Select(i => palette[i]).ToArray());
            }
        }
    }

    internal sealed class SuperheavyOwnedGearMesh : MonoBehaviour
    {
        internal Mesh Mesh;

        private void OnDestroy()
        {
            if (Mesh) Destroy(Mesh);
        }
    }
}
