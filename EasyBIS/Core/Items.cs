using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyBIS.Core;

/// <param name="SlotCategory">Row of EquipSlotCategory. Equal rows occupy (and block) the same slots.</param>
/// <param name="Stats">Main stats, substats and weapon damage by BaseParam row, HQ values included.</param>
public sealed record ItemInfo(
    uint Id, string Name, int Ilvl, int EquipLevel, uint SlotCategory, bool CanBeHq, bool IsUnique,
    bool IsCustomRelic, int MeldIndex, IReadOnlyDictionary<uint, int> Stats);

public interface IItemSource
{
    ItemInfo? Get(uint id);

    /// <summary>Every piece of gear the job can wear.</summary>
    IReadOnlyList<ItemInfo> GearFor(string job);

    /// <summary>Highest value a stat can have on an item with this slot and item level. Null when uncapped.</summary>
    int? StatCap(ItemInfo item, uint baseParam, int ilvl);
}

/// <summary>Finds items that end up with the same stats when content syncs the item level down.</summary>
public sealed class SyncEquivalence(IItemSource items)
{
    private const uint Vitality = 3, SkillSpeed = 45, SpellSpeed = 46;

    public static bool IsSynced(ItemInfo item, GearSheet sheet)
        => sheet.IlvlSync is { } sync && (item.Ilvl > sync || item.EquipLevel > sheet.Level);

    private readonly Dictionary<(uint Item, string Job, int Level, int? Sync), IReadOnlyList<ItemInfo>> cache = [];

    public IReadOnlyList<ItemInfo> Alternatives(uint wantedId, GearSheet sheet)
    {
        var key = (wantedId, sheet.Job, sheet.Level, sheet.IlvlSync);
        if (!cache.TryGetValue(key, out var found))
            cache[key] = found = Find(wantedId, sheet);
        return found;
    }

    private IReadOnlyList<ItemInfo> Find(uint wantedId, GearSheet sheet)
    {
        if (items.Get(wantedId) is not { } wanted || !IsSynced(wanted, sheet))
            return [];
        return items.GearFor(sheet.Job)
            .Where(c => c.Id != wanted.Id && Matches(wanted, c, sheet))
            .OrderByDescending(c => c.Ilvl).ThenBy(c => c.Id).ToList();
    }

    private bool Matches(ItemInfo wanted, ItemInfo candidate, GearSheet sheet)
    {
        if (candidate.SlotCategory != wanted.SlotCategory || !IsSynced(candidate, sheet)
            || candidate.IsCustomRelic != wanted.IsCustomRelic)
            return false;

        // Relics with selectable stats carry those outside the item data. Only the two last
        // Manderville steps are known to offer the same choice.
        if (wanted.IsCustomRelic && !(IsManderville(wanted) && IsManderville(candidate)))
            return false;

        foreach (var param in wanted.Stats.Keys.Union(candidate.Stats.Keys))
        {
            if (param == Vitality)
                continue;
            var want = Synced(wanted, param, sheet);
            var have = Synced(candidate, param, sheet);
            // More speed changes the GCD, so it is not simply better.
            if (param is SkillSpeed or SpellSpeed ? have != want : have < want)
                return false;
        }

        return true;
    }

    private static bool IsManderville(ItemInfo item) => item.EquipLevel == 90 && item.Ilvl is 645 or 665;

    private int Synced(ItemInfo item, uint param, GearSheet sheet)
    {
        var value = item.Stats.GetValueOrDefault(param);
        return items.StatCap(item, param, sheet.IlvlSync!.Value) is { } cap ? Math.Min(value, cap) : value;
    }
}

public static class StatMath
{
    /// <summary>Stat cap of an item, from ItemLevel, BaseParam slot percentage and BaseParam meld percentage.</summary>
    public static int Cap(int ilvlValue, int slotPercent, int meldPercent)
        => (int)Math.Floor(ilvlValue * meldPercent / 100 * slotPercent / 100 / 10.0 + 0.5);
}
