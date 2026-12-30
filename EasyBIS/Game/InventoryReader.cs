using System;
using System.Collections.Generic;
using System.Linq;
using EasyBIS.Core;
using Dalamud.Game.Inventory;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EasyBIS.Game;

/// <summary>
/// Reads gear, materia and food the character owns. The game only knows saddlebag and retainer contents
/// while they are open, so those are remembered from the last visit.
/// </summary>
public sealed class InventoryReader(IGameInventory inventory, IGameGui gui, IPlayerState player, GameItems items, Configuration config)
{
    private static readonly GameInventoryType[] Bags =
        [GameInventoryType.Inventory1, GameInventoryType.Inventory2, GameInventoryType.Inventory3, GameInventoryType.Inventory4];

    private static readonly GameInventoryType[] Armoury =
    [
        GameInventoryType.ArmoryMainHand, GameInventoryType.ArmoryOffHand, GameInventoryType.ArmoryHead,
        GameInventoryType.ArmoryBody, GameInventoryType.ArmoryHands, GameInventoryType.ArmoryLegs,
        GameInventoryType.ArmoryFeets, GameInventoryType.ArmoryEar, GameInventoryType.ArmoryNeck,
        GameInventoryType.ArmoryWrist, GameInventoryType.ArmoryRings,
    ];

    private static readonly GameInventoryType[] Saddlebag =
        [GameInventoryType.SaddleBag1, GameInventoryType.SaddleBag2, GameInventoryType.PremiumSaddleBag1, GameInventoryType.PremiumSaddleBag2];

    private static readonly GameInventoryType[] Retainer =
    [
        GameInventoryType.RetainerPage1, GameInventoryType.RetainerPage2, GameInventoryType.RetainerPage3,
        GameInventoryType.RetainerPage4, GameInventoryType.RetainerPage5, GameInventoryType.RetainerPage6,
        GameInventoryType.RetainerPage7, GameInventoryType.RetainerEquippedItems,
    ];

    private (ulong Owner, int Hash) pending;

    public IReadOnlyList<StoredInventory> Stored => config.Stored.GetValueOrDefault(player.ContentId) ?? [];

    public List<OwnedItem> ReadAll()
    {
        var result = new List<OwnedItem>();
        if (!player.IsLoaded)
            return result;

        result.AddRange(Live([GameInventoryType.EquippedItems], Place.Equipped, "Equipped"));
        result.AddRange(Live(Armoury, Place.Armoury, "Armoury chest"));
        result.AddRange(Live(Bags, Place.Bags, "Inventory"));
        foreach (var stored in Stored)
            result.AddRange(stored.Items.Select(i => new OwnedItem(i.Id, i.Hq, i.Quantity, i.Materia,
                stored.Owner == 0 ? Place.Saddlebag : Place.Retainer, stored.Name)));
        return result;
    }

    /// <summary>Remembers an open saddlebag or retainer. Returns true when something changed and should be saved.</summary>
    public bool RememberOpenStorage()
    {
        if (!player.IsLoaded || player.ContentId == 0)
            return false;

        if (IsOpen("InventoryBuddy"))
            return Remember(0, "Saddlebag", Saddlebag);
        if ((IsOpen("InventoryRetainer") || IsOpen("InventoryRetainerLarge")) && ActiveRetainer() is { } retainer)
            return Remember(retainer.Id, retainer.Name, Retainer);

        pending = default;
        return false;
    }

    private bool Remember(ulong owner, string name, GameInventoryType[] containers)
    {
        // The premium saddlebag never loads without the subscription, so only skip what is not there.
        var loaded = containers.Where(IsLoaded).ToArray();
        if (loaded.Length == 0 || (owner != 0 && !Retainer.Take(7).All(IsLoaded)))
            return false;

        var current = Live(loaded, Place.Retainer, name)
            .Select(i => new StoredItem { Id = i.ItemId, Hq = i.IsHq, Quantity = i.Quantity, Materia = i.Materia.ToList() }).ToList();
        var hash = Hash(current);

        // Contents arrive over several packets. Only trust them once two scans in a row agree.
        if (pending != (owner, hash))
        {
            pending = (owner, hash);
            return false;
        }

        if (!config.Stored.TryGetValue(player.ContentId, out var stored))
            config.Stored[player.ContentId] = stored = [];
        var entry = stored.FirstOrDefault(s => s.Owner == owner);
        if (entry != null && Hash(entry.Items) == hash && entry.Name == name)
            return false;

        if (entry == null)
            stored.Add(entry = new StoredInventory { Owner = owner });
        entry.Name = name;
        entry.Seen = DateTime.UtcNow;
        entry.Items = current;
        return true;
    }

    private static int Hash(List<StoredItem> list)
    {
        var hash = new HashCode();
        foreach (var item in list)
        {
            hash.Add(item.Id);
            hash.Add(item.Hq);
            hash.Add(item.Quantity);
            foreach (var m in item.Materia)
                hash.Add(m);
        }

        return hash.ToHashCode();
    }

    private IEnumerable<OwnedItem> Live(GameInventoryType[] containers, Place place, string where)
    {
        var result = new List<OwnedItem>();
        foreach (var container in containers)
        {
            foreach (var item in inventory.GetInventoryItems(container))
            {
                if (item.IsEmpty || item.Quantity <= 0)
                    continue;

                var melds = new List<uint>();
                // Relics reuse the materia fields for their chosen stats.
                if (!item.IsRelic && items.Get(item.BaseItemId) is not { IsCustomRelic: true })
                    for (var i = 0; i < item.Materia.Length; i++)
                        if (items.MateriaItem(item.Materia[i], item.MateriaGrade[i]) is > 0 and var id)
                            melds.Add(id);
                result.Add(new OwnedItem(item.BaseItemId, item.IsHq, item.Quantity, melds, place, where,
                    place == Place.Equipped ? (int)item.InventorySlot : -1,
                    (uint)container, (int)item.InventorySlot));
            }
        }

        return result;
    }

    private bool IsOpen(string addon)
    {
        var ptr = gui.GetAddonByName(addon, 1);
        return !ptr.IsNull && ptr.IsVisible;
    }

    private static unsafe bool IsLoaded(GameInventoryType type)
    {
        var manager = InventoryManager.Instance();
        var container = manager == null ? null : manager->GetInventoryContainer((InventoryType)(uint)type);
        return container != null && container->IsLoaded;
    }

    private static unsafe (ulong Id, string Name)? ActiveRetainer()
    {
        var manager = RetainerManager.Instance();
        var retainer = manager == null ? null : manager->GetActiveRetainer();
        return retainer == null || retainer->RetainerId == 0 ? null : (retainer->RetainerId, retainer->NameString);
    }
}
