namespace CarConfig
{
    /// <summary>What a material slot on a car part represents. The configurator swaps materials by role.</summary>
    public enum MaterialRole
    {
        Fixed,          // keep the authored material
        Paint,          // exterior body panels
        RimFinish,      // rim face, spokes and lip
        Caliper,        // brake calipers
        Upholstery,     // main seat panels
        SeatInsert,     // seat centre inserts
        InteriorTrim    // dashboard, door cards, console
    }

    /// <summary>Configurable slots, used by the catalog, configuration and UI.</summary>
    public enum ConfigSlot
    {
        Paint,
        RimStyle,
        RimFinish,
        Calipers,
        Upholstery,
        SeatInserts,
        InteriorTrim
    }
}
