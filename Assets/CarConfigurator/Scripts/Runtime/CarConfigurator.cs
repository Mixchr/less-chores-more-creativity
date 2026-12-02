using System;
using System.Collections.Generic;
using UnityEngine;

namespace CarConfig
{
    /// <summary>
    /// Owns the current <see cref="CarConfiguration"/>, instantiates the selected rim design into every wheel slot
    /// and assigns materials to every <see cref="CarPartRenderer"/> under <see cref="carRoot"/> by role.
    /// </summary>
    [ExecuteAlways]
    public class CarConfigurator : MonoBehaviour
    {
        public CarCatalog catalog;
        [Tooltip("Applied on Start in Play Mode.")]
        public CarPreset startPreset;
        public CarConfiguration current = new CarConfiguration();

        [Tooltip("Root of the car. All CarPartRenderers below it are themed.")]
        public Transform carRoot;

        [Tooltip("One transform per wheel, at the wheel centre with +Z pointing out of the car.")]
        public Transform[] wheelSlots = Array.Empty<Transform>();

        public event Action Changed;

        readonly List<CarPartRenderer> _renderers = new();

        void OnEnable() => ApplyMaterials();

        void Start()
        {
            if (!Application.isPlaying) return;
            if (startPreset) ApplyPreset(startPreset);
            else RebuildAll();
        }

        // ---------------------------------------------------------------- public API

        public void ApplyPreset(CarPreset preset)
        {
            if (!preset) return;
            current = preset.configuration.Clone();
            RebuildAll();
        }

        public void Select(ConfigSlot slot, CarOption option)
        {
            if (current.Get(slot) == option) return;
            current.Set(slot, option);
            if (CarConfiguration.IsPartSlot(slot)) RebuildRims();
            ApplyMaterials();
            Changed?.Invoke();
        }

        public void RebuildAll()
        {
            RebuildRims();
            ApplyMaterials();
            Changed?.Invoke();
        }

        public void Randomize()
        {
            if (!catalog) return;
            foreach (ConfigSlot slot in Enum.GetValues(typeof(ConfigSlot)))
            {
                var options = catalog.GetOptions(slot);
                if (options.Count > 0) current.Set(slot, options[UnityEngine.Random.Range(0, options.Count)]);
            }
            RebuildAll();
        }

        // ---------------------------------------------------------------- internals

        void RebuildRims()
        {
            foreach (var slot in wheelSlots)
            {
                if (!slot) continue;
                for (int i = slot.childCount - 1; i >= 0; i--)
                {
                    var child = slot.GetChild(i).gameObject;
                    child.SetActive(false); // excluded from GetComponentsInChildren until destroyed
                    if (Application.isPlaying) Destroy(child);
                    else DestroyImmediate(child);
                }

                var option = current.rimStyle;
                if (!option || !option.prefab) continue;

                GameObject instance;
#if UNITY_EDITOR
                if (!Application.isPlaying)
                    instance = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(option.prefab, slot);
                else
#endif
                    instance = Instantiate(option.prefab, slot, false);
                instance.name = option.prefab.name;
                instance.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                instance.transform.localScale = Vector3.one;
                foreach (var t in instance.GetComponentsInChildren<Transform>(true))
                    t.gameObject.layer = slot.gameObject.layer;
            }
        }

        void CollectRenderers()
        {
            _renderers.Clear();
            var root = carRoot ? carRoot : transform;
            root.GetComponentsInChildren(false, _renderers);
        }

        Material MaterialFor(MaterialRole role)
        {
            MaterialOption o = role switch
            {
                MaterialRole.Paint => current.paint,
                MaterialRole.RimFinish => current.rimFinish,
                MaterialRole.Caliper => current.calipers,
                MaterialRole.Upholstery => current.upholstery,
                MaterialRole.SeatInsert => current.seatInserts,
                MaterialRole.InteriorTrim => current.interiorTrim,
                _ => null
            };
            return o ? o.material : null;
        }

        public void ApplyMaterials()
        {
            CollectRenderers();
            foreach (var part in _renderers)
            {
                var rend = part.Renderer;
                if (!rend) continue;
                var mats = rend.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length && i < part.roles.Length; i++)
                {
                    var m = MaterialFor(part.roles[i]);
                    if (m && mats[i] != m) { mats[i] = m; changed = true; }
                }
                if (changed) rend.sharedMaterials = mats;
            }
        }
    }
}
