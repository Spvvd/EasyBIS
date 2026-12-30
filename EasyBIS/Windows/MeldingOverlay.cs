using System;
using System.Collections.Generic;
using System.Numerics;
using EasyBIS.Core;
using EasyBIS.Game;
using Dalamud.Interface.Utility;
using Dalamud.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EasyBIS.Windows;

/// <summary>Frames gear and materia of the selected set in the materia melding window.</summary>
public sealed unsafe class MeldingOverlay(Configuration config, MainWindow main, GameItems items, IGameGui gui, IPluginLog log)
{
    // Node ids from ui/uld/MateriaAttach.uld.
    private const uint GearList = 13, MateriaList = 23;

    private bool failed;

    public void Draw()
    {
        if (failed || !config.HighlightMelding)
            return;
        try
        {
            DrawLists();
        }
        catch (Exception e)
        {
            failed = true;
            log.Error(e, "Highlighting the melding window failed and is off until the plugin is reloaded");
        }
    }

    private void DrawLists()
    {
        var addon = (AtkUnitBase*)gui.GetAddonByName("MateriaAttach", 1).Address;
        if (addon == null || !addon->IsVisible || !addon->IsReady || addon->RootNode == null)
            return;
        var agent = AgentMateriaAttach.Instance();
        if (agent == null || agent->Data == null)
            return;
        // No job check: melding is often done on a crafter.
        if (main.Current() is not { } current)
            return;

        var gear = current.Result.ToMeld();
        var above = NativeUi.WindowsAbove(addon);
        var sorted = agent->Data->ItemsSorted;
        var rows = Rows(addon, GearList);
        var positions = MeldList.Match(RowCount(addon, GearList), Gear(agent), Texts(rows));
        foreach (var (row, node, area) in rows)
            if (positions.TryGetValue(row, out var index) && Find(sorted[index].Value, gear) is { } slot)
                Frame(node, slot.IsBlocked ? MainWindow.Red : slot.Status == SlotStatus.NeedsMelds ? MainWindow.Yellow : MainWindow.Green, above, area);

        var picked = agent->SelectedItemIndex;
        if (picked < 0 || picked >= agent->ItemCount || picked >= sorted.Length || Find(sorted[picked].Value, gear) is not { NextMateria: > 0 } target)
            return;
        var materia = agent->Data->MateriaSorted;
        foreach (var (index, node, area) in Rows(addon, MateriaList))
        {
            if (index >= agent->MateriaCount || index >= materia.Length)
                continue;
            var entry = materia[index].Value;
            if (entry == null || entry->Item == null)
                continue;
            var id = entry->Item->ItemId;
            if (id == target.NextMateria)
                Frame(node, MainWindow.Blue, above, area);
            else if (Contains(target.MissingMateria, id))
                Frame(node, MainWindow.Yellow, above, area);
        }
    }

    private List<MeldListItem> Gear(AgentMateriaAttach* agent)
    {
        var result = new List<MeldListItem>();
        var sorted = agent->Data->ItemsSorted;
        for (var i = 0; i < agent->ItemCount && i < sorted.Length; i++)
        {
            var entry = sorted[i].Value;
            if (entry == null || entry->Item == null)
            {
                result.Add(default);
                continue;
            }

            var id = entry->Item->ItemId % 1_000_000;
            var melds = 0;
            foreach (var materia in entry->Item->Materia)
                if (materia != 0)
                    melds++;
            var (slots, overmeld) = items.MeldSlots(id);
            result.Add(new MeldListItem(main.Name(id), melds, slots, overmeld));
        }

        return result;
    }

    private static Dictionary<int, string[]> Texts(List<(int Index, Pointer Node, Area List)> rows)
    {
        var result = new Dictionary<int, string[]>();
        foreach (var (index, row, _) in rows)
        {
            var texts = new List<string>();
            ref var nodes = ref row.Node->GetComponent()->UldManager;
            for (var i = 0; i < nodes.NodeListCount; i++)
                if (nodes.NodeList[i] != null && nodes.NodeList[i]->Type == NodeType.Text)
                    texts.Add(((AtkTextNode*)nodes.NodeList[i])->NodeText.AsDalamudSeString().TextValue);
            result[index] = texts.ToArray();
        }

        return result;
    }

    private static int RowCount(AtkUnitBase* addon, uint listId)
    {
        var owner = addon->GetNodeById(listId);
        var list = owner == null ? null : (AtkComponentList*)owner->GetComponent();
        return list == null ? 0 : list->ListLength;
    }

    private static bool Contains(IReadOnlyList<uint> list, uint id)
    {
        foreach (var entry in list)
            if (entry == id)
                return true;
        return false;
    }

    private static SlotResult? Find(AgentMateriaAttach.MateriaAttachEntry* entry, IReadOnlyDictionary<(uint, int), SlotResult> gear)
        => entry != null && entry->Item != null && gear.TryGetValue(((uint)entry->Item->Container, entry->Item->Slot), out var slot)
           && slot.Item!.ItemId == entry->Item->ItemId % 1_000_000 ? slot : null;

    /// <summary>Visible rows of a list with their position in it. Rows scrolled out of view are reused by the game.</summary>
    private static List<(int Index, Pointer Node, Area List)> Rows(AtkUnitBase* addon, uint listId)
    {
        var rows = new List<(int, Pointer, Area)>();
        var owner = addon->GetNodeById(listId);
        if (owner == null || !NativeUi.IsShown(owner))
            return rows;
        var list = (AtkComponentList*)owner->GetComponent();
        if (list == null || list->ItemRendererList == null)
            return rows;

        var size = new Vector2(owner->Width, owner->Height) * NativeUi.Scale(owner);
        var area = new Area(owner->ScreenX, owner->ScreenY, owner->ScreenX + size.X, owner->ScreenY + size.Y);
        var seen = new HashSet<nint>();
        for (var i = 0; i < list->AllocatedItemRendererListLength; i++)
        {
            var row = list->ItemRendererList[i].AtkComponentListItemRenderer;
            if (row == null || !seen.Add((nint)row) || row->OwnerNode == null)
                continue;
            var node = (AtkResNode*)row->OwnerNode;
            if (row->ListItemIndex >= 0 && row->ListItemIndex < list->ListLength && NativeUi.IsShown(node))
                rows.Add((row->ListItemIndex, new Pointer(node), area));
        }

        return rows;
    }

    private static void Frame(Pointer row, Vector4 colour, List<Area> above, Area list)
    {
        var node = row.Node;
        var scale = NativeUi.Scale(node);
        var min = new Vector2(node->ScreenX, node->ScreenY);
        NativeUi.Frame(ImGuiHelpers.MainViewport.Pos, min, min + new Vector2(node->Width, node->Height) * scale, colour, scale, above, list);
    }

    private readonly struct Pointer(AtkResNode* node)
    {
        public readonly AtkResNode* Node = node;
    }
}
