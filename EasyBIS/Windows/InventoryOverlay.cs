using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using EasyBIS.Core;
using EasyBIS.Game;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FFXIVClientStructs.Interop;

namespace EasyBIS.Windows;

/// <summary>Frames items of the selected set in the inventory and armoury chest windows.</summary>
public sealed unsafe class InventoryOverlay(Configuration config, MainWindow main, GameItems items, IGameGui gui, IPluginLog log)
{
    private const int PageSize = 35;

    // Tab buttons from ui/uld/ArmouryBoard.uld, in tab order.
    private const uint FirstArmouryTab = 7;

    private bool failed;
    private bool reportedMismatch;
    private bool mismatch;
    private long mismatchSince;

    public void Draw()
    {
        if (failed || !config.HighlightInventory)
            return;
        try
        {
            mismatch = false;
            DrawWindows();
            if (!mismatch)
                mismatchSince = 0;
        }
        catch (Exception e)
        {
            failed = true;
            log.Error(e, "Highlighting the inventory failed and is off until the plugin is reloaded");
        }
    }

    private void DrawWindows()
    {
        var armoury = (AddonArmouryBoard*)Open("ArmouryBoard");
        var normal = (AddonInventory*)Open("Inventory");
        var large = (AddonInventoryLarge*)Open("InventoryLarge");
        var expansion = Open("InventoryExpansion");
        if (armoury == null && normal == null && large == null && expansion == null)
            return;
        if (main.Current() is not { } current || current.Sheet.Job != main.CurrentJob)
            return;
        var wanted = current.Result.ToEquip();
        var order = ItemOrderModule.Instance();
        if (wanted.Count == 0 || order == null)
            return;

        if (armoury != null)
            DrawArmoury(armoury, order, wanted);

        var bags = order->InventorySorter;
        if (!IsUsable(bags))
            return;
        if (normal != null)
        {
            var above = NativeUi.WindowsAbove(&normal->AtkUnitBase);
            DrawGrid("InventoryGrid", normal->TabIndex, bags, wanted, above);
            DrawBagTabs(&normal->AtkUnitBase, 8, 4, 1, normal->TabIndex, bags, wanted, above);
        }

        if (large != null)
        {
            var above = NativeUi.WindowsAbove(&large->AtkUnitBase);
            DrawGrid("InventoryGrid0", large->TabIndex * 2, bags, wanted, above);
            DrawGrid("InventoryGrid1", large->TabIndex * 2 + 1, bags, wanted, above);
            DrawBagTabs(&large->AtkUnitBase, 7, 2, 2, large->TabIndex, bags, wanted, above);
        }

        if (expansion != null)
        {
            var above = NativeUi.WindowsAbove(expansion);
            for (var page = 0; page < 4; page++)
                DrawGrid($"InventoryGrid{page}E", page, bags, wanted, above);
        }
    }

    private void DrawArmoury(AddonArmouryBoard* addon, ItemOrderModule* order, IReadOnlyDictionary<(uint, int), SlotResult> wanted)
    {
        var above = NativeUi.WindowsAbove(&addon->AtkUnitBase);
        var sorters = order->ArmourySorter;
        for (var tab = 0; tab < 12 && tab < sorters.Length; tab++)
        {
            var sorter = sorters[tab].Value;
            if (!IsUsable(sorter))
                continue;
            if (tab == addon->TabIndex)
                DrawSlots(addon->Slots, 0, sorter, wanted, above);
            else
                DrawTab(&addon->AtkUnitBase, FirstArmouryTab + (uint)tab,
                    wanted.Where(w => w.Key.Item1 == (uint)sorter->InventoryType).Select(w => w.Value), above);
        }
    }

    private void DrawGrid(string name, int page, ItemOrderModuleSorter* sorter,
                          IReadOnlyDictionary<(uint, int), SlotResult> wanted, List<Area> above)
    {
        var grid = (AddonInventoryGrid*)Open(name);
        if (grid != null)
            DrawSlots(grid->Slots, page * PageSize, sorter, wanted, above);
    }

    private void DrawSlots(Span<Pointer<AtkComponentDragDrop>> slots, int first, ItemOrderModuleSorter* sorter,
                           IReadOnlyDictionary<(uint, int), SlotResult> wanted, List<Area> above)
    {
        var viewport = ImGuiHelpers.MainViewport.Pos;
        for (var i = 0; i < slots.Length && first + i < sorter->Items.Count; i++)
        {
            var slot = slots[i].Value;
            var entry = sorter->Items[first + i].Value;
            if (slot == null || slot->OwnerNode == null || entry == null || !wanted.TryGetValue(Location(sorter, entry), out var result))
                continue;

            var node = (AtkResNode*)slot->OwnerNode;
            if (!NativeUi.IsShown(node))
                continue;

            // The window may be a moment behind the sort order. Frame a slot only when it shows the right item.
            var shown = slot->GetIconId() % 1_000_000;
            if (shown != items.Icon(result.Item!.ItemId))
            {
                // Icons load a moment after the window opens, so only a lasting difference is worth a log line.
                mismatch = true;
                if (mismatchSince == 0)
                    mismatchSince = Environment.TickCount64;
                if (reportedMismatch || Environment.TickCount64 - mismatchSince < 2000)
                    continue;
                log.Information("Slot {Slot} shows icon {Shown} instead of {Item}, not framing it", first + i, shown, main.Name(result.Item.ItemId));
                reportedMismatch = true;
                continue;
            }

            Frame(viewport, node, result.Status, above);
        }
    }

    private static void DrawBagTabs(AtkUnitBase* addon, uint firstNode, int tabs, int pagesPerTab, int openTab, ItemOrderModuleSorter* sorter,
                                    IReadOnlyDictionary<(uint, int), SlotResult> wanted, List<Area> above)
    {
        var perTab = pagesPerTab * PageSize;
        for (var tab = 0; tab < tabs; tab++)
        {
            if (tab == openTab)
                continue;
            var found = new List<SlotResult>();
            for (var i = tab * perTab; i < (tab + 1) * perTab && i < sorter->Items.Count; i++)
            {
                var entry = sorter->Items[i].Value;
                if (entry != null && wanted.TryGetValue(Location(sorter, entry), out var result))
                    found.Add(result);
            }

            DrawTab(addon, firstNode + (uint)tab, found, above);
        }
    }

    private static void DrawTab(AtkUnitBase* addon, uint nodeId, IEnumerable<SlotResult> found, List<Area> above)
    {
        var statuses = found.Select(f => f.Status).ToList();
        var node = statuses.Count == 0 ? null : addon->GetNodeById(nodeId);
        if (node != null && NativeUi.IsShown(node))
            Frame(ImGuiHelpers.MainViewport.Pos, node, statuses.Contains(SlotStatus.Owned) ? SlotStatus.Owned : statuses[0], above);
    }

    private static void Frame(Vector2 viewport, AtkResNode* node, SlotStatus status, List<Area> above)
    {
        var scale = NativeUi.Scale(node);
        var min = new Vector2(node->ScreenX, node->ScreenY);
        NativeUi.Frame(viewport, min, min + new Vector2(node->Width, node->Height) * scale, NativeUi.Colour(status), scale, above);
    }

    private static (uint, int) Location(ItemOrderModuleSorter* sorter, ItemOrderModuleSorterItemEntry* entry)
        => ((uint)sorter->InventoryType + entry->Page, entry->Slot);

    /// <summary>False while the game is still sorting.</summary>
    private static bool IsUsable(ItemOrderModuleSorter* sorter) => sorter != null && sorter->SortFunctionIndex == -1;

    private AtkUnitBase* Open(string name)
    {
        var addon = (AtkUnitBase*)gui.GetAddonByName(name, 1).Address;
        return addon != null && addon->IsVisible && addon->IsReady && addon->RootNode != null ? addon : null;
    }
}
