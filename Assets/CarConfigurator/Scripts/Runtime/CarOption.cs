using UnityEngine;

namespace CarConfig
{
    /// <summary>Base class for anything selectable in the configurator.</summary>
    public abstract class CarOption : ScriptableObject
    {
        public string displayName = "Option";
        [Tooltip("Colour used for the UI swatch.")]
        public Color swatch = Color.white;
        [Tooltip("Optional second swatch colour (shown as a split swatch, e.g. for two-tone seats).")]
        public Color swatchAccent = Color.clear;
        [Tooltip("Extra cost over the base price. 0 = included.")]
        public int price;
    }
}
