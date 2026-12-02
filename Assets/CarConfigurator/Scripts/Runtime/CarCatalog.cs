using System.Collections.Generic;
using UnityEngine;

namespace CarConfig
{
    /// <summary>Every option the configurator offers, grouped by slot.</summary>
    [CreateAssetMenu(menuName = "Car Configurator/Catalog", fileName = "CarCatalog")]
    public class CarCatalog : ScriptableObject
    {
        public string modelName = "Unity EV";
        public int basePrice = 54900;
        public string currencySymbol = "$";

        public List<MaterialOption> paints = new();
        public List<PartOption> rimStyles = new();
        public List<MaterialOption> rimFinishes = new();
        public List<MaterialOption> calipers = new();
        public List<MaterialOption> upholstery = new();
        public List<MaterialOption> seatInserts = new();
        public List<MaterialOption> interiorTrims = new();
        public List<CarPreset> presets = new();

        public IReadOnlyList<CarOption> GetOptions(ConfigSlot slot) => slot switch
        {
            ConfigSlot.Paint => paints,
            ConfigSlot.RimStyle => rimStyles,
            ConfigSlot.RimFinish => rimFinishes,
            ConfigSlot.Calipers => calipers,
            ConfigSlot.Upholstery => upholstery,
            ConfigSlot.SeatInserts => seatInserts,
            ConfigSlot.InteriorTrim => interiorTrims,
            _ => System.Array.Empty<CarOption>()
        };

        public int PriceOf(CarConfiguration cfg)
        {
            int total = basePrice;
            if (cfg == null) return total;
            foreach (ConfigSlot slot in System.Enum.GetValues(typeof(ConfigSlot)))
            {
                var o = cfg.Get(slot);
                if (o) total += o.price;
            }
            return total;
        }

        public string FormatPrice(int value) =>
            currencySymbol + value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
    }
}
