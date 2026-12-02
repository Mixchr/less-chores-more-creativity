using UnityEngine;

namespace CarConfig
{
    [CreateAssetMenu(menuName = "Car Configurator/Material Option", fileName = "MaterialOption")]
    public class MaterialOption : CarOption
    {
        public Material material;
    }
}
