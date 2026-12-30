using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EasyBIS.Core;

public enum GearSlot { Weapon, OffHand, Head, Body, Hand, Legs, Feet, Ears, Neck, Wrist, RingLeft, RingRight }

public sealed record WantedItem(GearSlot Slot, uint ItemId, IReadOnlyList<uint> Materia, IReadOnlyDictionary<string, int> RelicStats);

public sealed record GearSet(string Name, string Description, uint FoodId, IReadOnlyList<WantedItem> Items);

/// <param name="PartyBonus">Main stat bonus for a full party, in percent.</param>
public sealed record GearSheet(string Name, string Job, int Level, int? IlvlSync, IReadOnlyList<GearSet> Sets, string? Race = null, int PartyBonus = 0);

/// <summary>Reads the JSON that xivgear.app exports, for a whole sheet or for a single set.</summary>
public static class SheetParser
{
    public static GearSheet Parse(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json.Trim().TrimStart('\uFEFF'));
        }
        catch (JsonException)
        {
            throw new FormatException("That is not valid JSON.");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new FormatException("That is not an xivgear export.");

            List<GearSet> sets;
            if (root.TryGetProperty("sets", out var array) && array.ValueKind == JsonValueKind.Array)
                sets = array.EnumerateArray().Where(IsRealSet).Select(ParseSet).ToList();
            else if (IsRealSet(root))
                sets = [ParseSet(root)];
            else
                throw new FormatException("No gear sets found. Use the JSON export from xivgear.");

            if (sets.Count == 0)
                throw new FormatException("The sheet does not contain any gear sets.");

            var job = Text(root, "job");
            if (job.Length == 0)
                throw new FormatException("The sheet does not say which job it is for.");

            var name = Text(root, "name");
            return new GearSheet(name.Length > 0 ? name : job + " set", job, Number(root, "level") ?? 100, Number(root, "ilvlSync"), sets,
                Text(root, "race"), Math.Clamp(Number(root, "partyBonus") ?? 0, 0, 5));
        }
    }

    private static bool IsRealSet(JsonElement set)
        => set.ValueKind == JsonValueKind.Object
           && !(set.TryGetProperty("isSeparator", out var sep) && sep.ValueKind == JsonValueKind.True)
           && set.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object
           && items.EnumerateObject().Any();

    private static GearSet ParseSet(JsonElement set)
    {
        var items = new List<WantedItem>();
        foreach (var entry in set.GetProperty("items").EnumerateObject())
        {
            if (!Enum.TryParse<GearSlot>(entry.Name, out var slot) || entry.Value.ValueKind != JsonValueKind.Object
                || Number(entry.Value, "id") is not > 0)
                continue;

            var materia = new List<uint>();
            if (entry.Value.TryGetProperty("materia", out var melds) && melds.ValueKind == JsonValueKind.Array)
                foreach (var meld in melds.EnumerateArray())
                    if (meld.ValueKind == JsonValueKind.Object && Number(meld, "id") is > 0 and var id)
                        materia.Add((uint)id);

            var relic = new Dictionary<string, int>();
            if (entry.Value.TryGetProperty("relicStats", out var stats) && stats.ValueKind == JsonValueKind.Object)
                foreach (var stat in stats.EnumerateObject())
                    if (stat.Value.ValueKind == JsonValueKind.Number && stat.Value.TryGetInt32(out var value) && value > 0)
                        relic[stat.Name] = value;

            items.Add(new WantedItem(slot, (uint)Number(entry.Value, "id")!.Value, materia, relic));
        }

        var name = Text(set, "name");
        return new GearSet(name.Length > 0 ? name : "Unnamed set", Text(set, "description"),
            (uint)Math.Max(0, Number(set, "food") ?? 0), items.OrderBy(i => i.Slot).ToList());
    }

    private static string Text(JsonElement e, string key)
        => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static int? Number(JsonElement e, string key)
        => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
}
