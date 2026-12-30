using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyBIS.Core;

/// <param name="Slots">Guaranteed materia slots.</param>
public readonly record struct MeldListItem(string Name, int Melds, int Slots, bool CanOvermeld);

/// <summary>
/// Finds out which gear the rows of the melding window show. The window can hide gear without free slots,
/// but the game's own list still has it, so row numbers alone point to the wrong items.
/// </summary>
public static class MeldList
{
    private static readonly Func<MeldListItem, bool>[] Filters =
    [
        _ => true,
        i => i.Melds < i.Slots,
        i => i.Melds < (i.CanOvermeld ? 5 : i.Slots),
    ];

    /// <param name="rowCount">Rows in the list, including those scrolled out of view.</param>
    /// <param name="visible">Texts on the visible rows, by row.</param>
    /// <returns>Position in <paramref name="items"/> by visible row. Empty unless every visible row shows the expected name.</returns>
    public static IReadOnlyDictionary<int, int> Match(int rowCount, IReadOnlyList<MeldListItem> items, IReadOnlyDictionary<int, string[]> visible)
    {
        Dictionary<int, int>? found = null;
        foreach (var filter in Filters)
        {
            var shown = Enumerable.Range(0, items.Count).Where(i => filter(items[i])).ToList();
            if (shown.Count != rowCount || !visible.All(row => row.Key < rowCount && row.Value.Any(t => Shows(t, items[shown[row.Key]].Name))))
                continue;
            var map = visible.ToDictionary(row => row.Key, row => shown[row.Key]);
            // Two filters that fit but disagree: better no frames than wrong ones.
            if (found != null && map.Any(m => found[m.Key] != m.Value))
                return new Dictionary<int, int>();
            found = map;
        }

        return found ?? [];
    }

    /// <summary>Whether a text is the item's name. The game cuts long names off with dots.</summary>
    public static bool Shows(string text, string name)
    {
        // The game's own symbols, such as the one for high quality, are in the private use area.
        var clean = new string(text.Where(c => !char.IsControl(c) && c is < '\uE000' or > '\uF8FF').ToArray()).Trim();
        var cut = clean.EndsWith("...") ? clean[..^3] : clean.EndsWith('…') ? clean[..^1] : null;
        return cut == null ? clean.Length > 0 && clean == name : cut.Length > 3 && name.StartsWith(cut.TrimEnd(), StringComparison.Ordinal);
    }
}
