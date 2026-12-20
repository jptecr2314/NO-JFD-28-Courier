using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal sealed class Aac29EngineDamage : MonoBehaviour
    {
        private static readonly int LiveryMap = Shader.PropertyToID("_Livery");
        private static readonly int Glossiness = Shader.PropertyToID("_Glossiness");
        [SerializeField] private AeroPart nacelle, pylon;
        [SerializeField] private MeshRenderer[] shells;
        [SerializeField] private GameObject mount;
        private OwnedAirframePaint paint;
        private LiveryData appliedLivery;
        private MaterialPropertyBlock properties;

        internal static Renderer[] Build(AeroPart part, AeroPart support, Transform close, Transform far,
            Vector3 axis, Bounds shape, bool right)
        {
            var state = part.gameObject.AddComponent<Aac29EngineDamage>();
            state.nacelle = part;
            state.pylon = support;
            var filters = new[] { OuterSkin(close), OuterSkin(far) };
            var skin = Aac29NacelleFinish.Skin(filters[0].sharedMesh, right);
            state.shells = filters.Select(filter =>
            {
                Aac29NacelleFinish.SmoothBarrelLighting(filter.sharedMesh, axis);
                var renderer = filter.GetComponent<MeshRenderer>();
                Aac29ExhaustFinish.Apply(filter.sharedMesh, renderer, skin);
                return renderer;
            }).ToArray();
            NativePartitionIntegration.Set(part, "damageMaterial", new DamageMaterial
            {
                renderers = new List<Renderer>(state.shells),
                indices = new byte[state.shells.Length],
                threshold = 0
            });

            var mountAxis = support.transform.InverseTransformPoint(close.TransformPoint(
                new Vector3(axis.x, axis.y + shape.extents.y * .76f, Mathf.Lerp(shape.min.z, shape.max.z, .39f))));
            state.mount = Aac29EngineStructure.ExposedMount(support.transform, mountAxis,
                support.transform.InverseTransformDirection(close.up), support.transform.InverseTransformDirection(close.forward));
            state.mount.SetActive(false);
            return Aac29EngineStructure.Build(close, axis, shape);
        }

        private static MeshFilter OuterSkin(Transform model) => model.GetComponentsInChildren<MeshFilter>(true)
            .Single(mesh => mesh.sharedMesh.subMeshCount == 1 &&
                mesh.GetComponent<MeshRenderer>().sharedMaterial.name == "SHGT_LiveryPaintTwoSided");

        private void LateUpdate()
        {
            if (!nacelle) return;
            if (!paint && nacelle.parentUnit) paint = nacelle.parentUnit.GetComponent<OwnedAirframePaint>();
            if (paint && paint.Current && paint.Current != appliedLivery)
            {
                appliedLivery = paint.Current;
                if (properties == null) properties = new MaterialPropertyBlock();
                foreach (var shell in shells)
                {
                    shell.GetPropertyBlock(properties, 0);
                    properties.SetTexture(LiveryMap, appliedLivery.Texture);
                    properties.SetFloat(Glossiness, appliedLivery.Glossiness);
                    shell.SetPropertyBlock(properties, 0);
                }
            }
            bool exposed = nacelle.IsDetached() && pylon && !pylon.IsDetached();
            if (mount.activeSelf != exposed) mount.SetActive(exposed);
        }
    }
}
