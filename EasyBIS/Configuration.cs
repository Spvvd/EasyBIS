using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace EasyBIS;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public List<SavedSheet> Sheets { get; set; } = [];

    public int SelectedSheet { get; set; }

    /// <summary>Switch to a sheet for the current job when changing jobs.</summary>
    public bool FollowJob { get; set; } = true;

    public bool HideDone { get; set; }

    /// <summary>Colour the gear slots in the game's Character window.</summary>
    public bool HighlightCharacter { get; set; } = true;

    /// <summary>Frame items of the set that are in the inventory or armoury chest.</summary>
    public bool HighlightInventory { get; set; } = true;

    /// <summary>Frame gear and materia in the materia melding window.</summary>
    public bool HighlightMelding { get; set; } = true;

    public string LastFolder { get; set; } = "";

    /// <summary>What was last seen in saddlebags and retainers, by character.</summary>
    public Dictionary<ulong, List<StoredInventory>> Stored { get; set; } = [];
}

[Serializable]
public class SavedSheet
{
    /// <summary>The xivgear export exactly as imported.</summary>
    public string Json { get; set; } = "";

    public int SelectedSet { get; set; }
}

[Serializable]
public class StoredInventory
{
    /// <summary>Retainer id, or 0 for the saddlebag.</summary>
    public ulong Owner { get; set; }

    public string Name { get; set; } = "";

    public DateTime Seen { get; set; }

    public List<StoredItem> Items { get; set; } = [];
}

[Serializable]
public class StoredItem
{
    public uint Id { get; set; }
    public bool Hq { get; set; }
    public int Quantity { get; set; }
    public List<uint> Materia { get; set; } = [];
}
