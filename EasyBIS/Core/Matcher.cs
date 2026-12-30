using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyBIS.Core;

public enum Place { Equipped, Armoury, Bags, Saddlebag, Retainer }

/// <param name="Materia">Item ids of the melded materia.</param>
/// <param name="Where">Text for the user, for example the retainer's name.</param>
/// <param name="EquippedIndex">Position in the game's list of equipped items, or -1.</param>
/// <param name="Container">The game's container id, for items the character carries.</param>
/// <param name="ContainerSlot">Storage position in the container, which is not the position on screen. -1 when unknown.</param>
public sealed record OwnedItem(
    uint ItemId, bool IsHq, int Quantity, IReadOnlyList<uint> Materia, Place Place, string Where, int EquippedIndex = -1,
    uint Container = 0, int ContainerSlot = -1);

public enum SlotStatus { Missing, NeedsMelds, Owned, Equipped }

public sealed record SlotResult(
    WantedItem Wanted, SlotStatus Status, OwnedItem? Item, IReadOnlyList<uint> MissingMateria,
    IReadOnlyList<uint> WrongMateria, IReadOnlyList<ItemInfo> Alternatives)
{
    /// <summary>
    /// The materia to meld now, or 0. Follows the order of the sheet, because the last slots of an overmelded
    /// item do not take the highest grades.
    /// </summary>
    public uint NextMateria
    {
        get
        {
            var filled = Item?.Materia.Count ?? 0;
            if (Status != SlotStatus.NeedsMelds || filled >= Wanted.Materia.Count)
                return 0;
            var planned = Wanted.Materia[filled];
            return MissingMateria.Contains(planned) ? planned : MissingMateria[0];
        }
    }

    /// <summary>Wrong materia take up slots the set needs, so some have to be retrieved first.</summary>
    public bool IsBlocked => Status == SlotStatus.NeedsMelds && Item!.Materia.Count + MissingMateria.Count > Wanted.Materia.Count;
}

public sealed record MateriaNeed(uint ItemId, int Needed, int InStock);

public sealed record SetResult(IReadOnlyList<SlotResult> Slots, IReadOnlyList<MateriaNeed> Materia, int FoodInStock)
{
    private const int FirstRing = 11, SecondRing = 12;

    /// <summary>
    /// Results by position in the game's list of equipped items. A worn ring stays on the finger it is on,
    /// whichever ring slot of the sheet it was matched to.
    /// </summary>
    public IReadOnlyDictionary<int, SlotResult> ByEquippedIndex()
    {
        var map = new Dictionary<int, SlotResult>();
        var otherRings = new Queue<SlotResult>();
        foreach (var slot in Slots)
        {
            if (slot.Wanted.Slot is not (GearSlot.RingLeft or GearSlot.RingRight))
                map[Index(slot.Wanted.Slot)] = slot;
            else if (slot.Item?.EquippedIndex is FirstRing or SecondRing)
                map[slot.Item.EquippedIndex] = slot;
            else
                otherRings.Enqueue(slot);
        }

        foreach (var index in new[] { FirstRing, SecondRing })
            if (!map.ContainsKey(index) && otherRings.TryDequeue(out var ring))
                map[index] = ring;
        return map;
    }

    /// <summary>Items that belong in the set but still sit in the bags or armoury chest, by storage position.</summary>
    public IReadOnlyDictionary<(uint Container, int Slot), SlotResult> ToEquip()
        => Slots.Where(s => s.Item is { Place: Place.Bags or Place.Armoury, ContainerSlot: >= 0 })
            .ToDictionary(s => (s.Item!.Container, s.Item.ContainerSlot));

    /// <summary>Items the character carries whose melds matter for the set, by storage position.</summary>
    public IReadOnlyDictionary<(uint Container, int Slot), SlotResult> ToMeld()
        => Slots.Where(s => s.Item is { ContainerSlot: >= 0 } item && item.ItemId == s.Wanted.ItemId && s.Wanted.Materia.Count > 0)
            .ToDictionary(s => (s.Item!.Container, s.Item.ContainerSlot));

    // Index 5 was the belt.
    private static int Index(GearSlot slot) => slot <= GearSlot.Hand ? (int)slot : (int)slot + 1;

    public int Ready => Slots.Count(s => s.Status is SlotStatus.Owned or SlotStatus.Equipped);
}

public sealed class Matcher(IItemSource items)
{
    private readonly SyncEquivalence equivalence = new(items);

    public SetResult Evaluate(GearSheet sheet, GearSet set, IReadOnlyList<OwnedItem> owned)
    {
        var used = new HashSet<OwnedItem>(ReferenceEqualityComparer.Instance);
        var results = new List<SlotResult>();

        foreach (var wanted in set.Items.Where(i => !IsRing(i)))
        {
            var alternatives = equivalence.Alternatives(wanted.ItemId, sheet);
            results.Add(Pick(wanted, alternatives, owned, used).Result);
        }

        // Both rings draw from the same items, so try both orders and keep the better one.
        var rings = set.Items.Where(IsRing).ToList();
        var bestScore = int.MinValue;
        List<SlotResult> bestRings = [];
        foreach (var order in new[] { rings, Enumerable.Reverse(rings).ToList() })
        {
            var ringUsed = new HashSet<OwnedItem>(ReferenceEqualityComparer.Instance);
            var picks = order.Select(w => Pick(w, equivalence.Alternatives(w.ItemId, sheet), owned, ringUsed)).ToList();
            var score = picks.Sum(p => p.Score);
            if (score <= bestScore)
                continue;
            bestScore = score;
            bestRings = picks.Select(p => p.Result).ToList();
        }

        results.AddRange(bestRings);
        results.Sort((a, b) => a.Wanted.Slot.CompareTo(b.Wanted.Slot));

        var materia = results.SelectMany(r => r.MissingMateria).GroupBy(id => id).OrderBy(g => g.Key)
            .Select(g => new MateriaNeed(g.Key, g.Count(), Stock(owned, g.Key))).ToList();
        return new SetResult(results, materia, set.FoodId == 0 ? 0 : Stock(owned, set.FoodId));
    }

    private int Stock(IReadOnlyList<OwnedItem> owned, uint id)
    {
        var needsHq = items.Get(id)?.CanBeHq ?? false;
        return owned.Where(o => o.ItemId == id && (o.IsHq || !needsHq)).Sum(o => o.Quantity);
    }

    private static bool IsRing(WantedItem item) => item.Slot is GearSlot.RingLeft or GearSlot.RingRight;

    private (SlotResult Result, int Score) Pick(
        WantedItem wanted, IReadOnlyList<ItemInfo> alternatives, IReadOnlyList<OwnedItem> owned, HashSet<OwnedItem> used)
    {
        OwnedItem? best = null;
        var bestScore = 0;
        foreach (var item in owned)
        {
            var exact = item.ItemId == wanted.ItemId;
            if (used.Contains(item) || (!exact && alternatives.All(a => a.Id != item.ItemId)))
                continue;
            if (!item.IsHq && (items.Get(item.ItemId)?.CanBeHq ?? false))
                continue;
            // A second copy of a unique ring cannot be worn.
            if (used.Any(u => u.ItemId == item.ItemId) && (items.Get(item.ItemId)?.IsUnique ?? false))
                continue;

            var missing = exact ? Subtract(wanted.Materia, item.Materia).Count : 0;
            var score = 10_000 - 1_000 * missing + (exact ? 100 : 0) + 10 * (Place.Retainer - item.Place);
            if (score <= bestScore)
                continue;
            best = item;
            bestScore = score;
        }

        if (best == null)
            return (new SlotResult(wanted, SlotStatus.Missing, null, wanted.Materia, [], alternatives), 0);

        used.Add(best);
        // Synced items lose their melds, and selectable relics have none, so only the exact item is compared.
        var compare = best.ItemId == wanted.ItemId && wanted.Materia.Count > 0;
        var missingMelds = compare ? Subtract(wanted.Materia, best.Materia) : [];
        var wrongMelds = compare ? Subtract(best.Materia, wanted.Materia) : [];
        var status = missingMelds.Count > 0 ? SlotStatus.NeedsMelds
            : best.Place == Place.Equipped ? SlotStatus.Equipped : SlotStatus.Owned;
        return (new SlotResult(wanted, status, best, missingMelds, wrongMelds, alternatives), bestScore);
    }

    private static List<uint> Subtract(IReadOnlyList<uint> from, IReadOnlyList<uint> what)
    {
        var rest = from.ToList();
        foreach (var id in what)
            rest.Remove(id);
        return rest;
    }
}
