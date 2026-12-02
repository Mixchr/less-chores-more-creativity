using UnityEngine;

namespace CarConfig
{
    /// <summary>Tags each material slot of a renderer with a <see cref="MaterialRole"/>.</summary>
    [RequireComponent(typeof(Renderer))]
    [DisallowMultipleComponent]
    public class CarPartRenderer : MonoBehaviour
    {
        [Tooltip("One role per material slot (sub-mesh) of the renderer.")]
        public MaterialRole[] roles = { MaterialRole.Fixed };

        Renderer _renderer;
        public Renderer Renderer => _renderer ? _renderer : (_renderer = GetComponent<Renderer>());
    }
}
