using UnityEngine;

namespace CarConfig
{
    [CreateAssetMenu(menuName = "Car Configurator/Preset", fileName = "CarPreset")]
    public class CarPreset : ScriptableObject
    {
        public string displayName = "Preset";
        [TextArea] public string description;
        public CarConfiguration configuration = new CarConfiguration();
    }
}
