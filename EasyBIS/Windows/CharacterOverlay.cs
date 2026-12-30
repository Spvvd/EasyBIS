using System;
using System.Numerics;
using EasyBIS.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EasyBIS.Windows;

/// <summary>Draws coloured frames over the gear slots of the game's Character window. Never changes the window itself.</summary>
public sealed unsafe class CharacterOverlay(Configuration config, MainWindow main, IGameGui gui, IPluginLog log)
{
    // Node ids from ui/uld/Character.uld, by position in the list of equipped items. Slots in the left
    // column have the condition bar in front of the icon, which moves the icon 8 units to the right.
    private static readonly (int Index, uint Node, float IconX)[] Slots =
    [
        (0, 49, 8), (1, 50, 0), (2, 51, 8), (3, 52, 8), (4, 54, 8), (6, 53, 8), (7, 55, 8),
        (8, 56, 0), (9, 57, 0), (10, 58, 0), (11, 59, 0), (12, 60, 0),
    ];

    private const float IconSize = 44;

    private bool failed;

    public void Draw()
    {
        if (failed || !config.HighlightCharacter)
            return;
        try
        {
            DrawSlots();
        }
        catch (Exception e)
        {
            // Better no highlight than an error every frame.
            failed = true;
            log.Error(e, "Highlighting the Character window failed and is off until the plugin is reloaded");
        }
    }

    private void DrawSlots()
    {
        var addon = (AtkUnitBase*)gui.GetAddonByName("Character", 1).Address;
        if (addon == null || !addon->IsVisible || !addon->IsReady || addon->RootNode == null)
            return;
        if (main.Current() is not { } current || current.Sheet.Job != main.CurrentJob)
            return;

        var results = current.Result.ByEquippedIndex();
        var covering = NativeUi.WindowsAbove(addon);
        var viewport = ImGuiHelpers.MainViewport.Pos;
        var scale = addon->Scale;
        SlotResult? hovered = null;

        foreach (var (index, nodeId, iconX) in Slots)
        {
            if (!results.TryGetValue(index, out var slot))
                continue;
            var node = addon->GetNodeById(nodeId);
            if (node == null || !NativeUi.IsShown(node))
                continue;

            var min = new Vector2(node->ScreenX + iconX * scale, node->ScreenY);
            var max = min + new Vector2(IconSize * scale);
            NativeUi.Frame(viewport, min, max, NativeUi.Colour(slot.Status), scale, covering);

            var mouse = ImGui.GetMousePos() - viewport;
            if (!ImGui.GetIO().WantCaptureMouse && new Area(min.X, min.Y, max.X, max.Y).Contains(mouse.X, mouse.Y)
                && !covering.Exists(w => w.Contains(mouse.X, mouse.Y)))
                hovered = slot;
        }

        if (hovered != null)
            DrawDetails(hovered, addon, viewport);
    }

    /// <summary>Beside the Character window, because the game shows its own tooltip at the cursor.</summary>
    private void DrawDetails(SlotResult slot, AtkUnitBase* addon, Vector2 viewport)
    {
        var width = addon->GetScaledWidth(true);
        var fitsLeft = addon->X > 340 * ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowPos(viewport + new Vector2(fitsLeft ? addon->X - 4 : addon->X + width + 4, addon->Y + 40),
            ImGuiCond.Always, new Vector2(fitsLeft ? 1 : 0, 0));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.AlwaysAutoResize
                                       | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        if (ImGui.Begin("###EasyBISSlot", flags))
        {
            ImGui.TextUnformatted(main.Name(slot.Item?.ItemId ?? slot.Wanted.ItemId));
            main.DrawStatus(slot);
            if (slot.Status == SlotStatus.Missing && slot.Alternatives.Count > 0)
            {
                ImGui.TextColored(MainWindow.Grey, "Same stats:");
                foreach (var item in slot.Alternatives)
                    ImGui.TextColored(MainWindow.Grey, $"  {item.Name}");
            }
        }

        ImGui.End();
    }
}
