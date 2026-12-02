using UnityEngine;

namespace CarConfig
{
    /// <summary>A swappable part prefab (rim design). Instantiated once per wheel slot.</summary>
    [CreateAssetMenu(menuName = "Car Configurator/Part Option", fileName = "PartOption")]
    public class PartOption : CarOption
    {
        public GameObject prefab;
        [Tooltip("UI preview image for the option (optional).")]
        public Texture2D icon;
    }
}
