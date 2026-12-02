using System;

namespace CarConfig
{
    [Serializable]
    public class CarConfiguration
    {
        public MaterialOption paint;
        public PartOption rimStyle;
        public MaterialOption rimFinish;
        public MaterialOption calipers;
        public MaterialOption upholstery;
        public MaterialOption seatInserts;
        public MaterialOption interiorTrim;

        public CarConfiguration Clone() => (CarConfiguration)MemberwiseClone();

        public CarOption Get(ConfigSlot slot) => slot switch
        {
            ConfigSlot.Paint => paint,
            ConfigSlot.RimStyle => rimStyle,
            ConfigSlot.RimFinish => rimFinish,
            ConfigSlot.Calipers => calipers,
            ConfigSlot.Upholstery => upholstery,
            ConfigSlot.SeatInserts => seatInserts,
            ConfigSlot.InteriorTrim => interiorTrim,
            _ => null
        };

        public void Set(ConfigSlot slot, CarOption option)
        {
            switch (slot)
            {
                case ConfigSlot.Paint: paint = option as MaterialOption; break;
                case ConfigSlot.RimStyle: rimStyle = option as PartOption; break;
                case ConfigSlot.RimFinish: rimFinish = option as MaterialOption; break;
                case ConfigSlot.Calipers: calipers = option as MaterialOption; break;
                case ConfigSlot.Upholstery: upholstery = option as MaterialOption; break;
                case ConfigSlot.SeatInserts: seatInserts = option as MaterialOption; break;
                case ConfigSlot.InteriorTrim: interiorTrim = option as MaterialOption; break;
            }
        }

        public static bool IsPartSlot(ConfigSlot slot) => slot == ConfigSlot.RimStyle;

        public bool SameAs(CarConfiguration other)
        {
            if (other == null) return false;
            foreach (ConfigSlot slot in Enum.GetValues(typeof(ConfigSlot)))
                if (Get(slot) != other.Get(slot)) return false;
            return true;
        }
    }
}
