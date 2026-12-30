using System.Collections.Generic;
using System.Numerics;
using EasyBIS.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EasyBIS.Windows;

/// <summary>Helpers for drawing on top of the game's own windows. They only read game state.</summary>
internal static unsafe class NativeUi
{
    /// <summary>Draws the parts of a frame that no other window covers.</summary>
    /// <param name="within">Only draw inside this area, for rows of a scrolling list.</param>
    public static void Frame(Vector2 viewport, Vector2 min, Vector2 max, Vector4 colour, float scale, List<Area> covering, Area? within = null)
    {
        var draw = ImGui.GetBackgroundDrawList(ImGuiHelpers.MainViewport);
        var line = 2.5f * scale;
        var area = new Area(min.X - line, min.Y - line, max.X + line, max.Y + line);
        if (within is { } limit)
            area = area.Intersect(limit);
        if (area.IsEmpty)
            return;
        foreach (var part in area.Without(covering))
        {
            draw.PushClipRect(viewport + new Vector2(part.Left, part.Top), viewport + new Vector2(part.Right, part.Bottom), true);
            draw.AddRectFilled(viewport + min, viewport + max, ImGui.GetColorU32(colour with { W = 0.14f }), 5 * scale);
            draw.AddRect(viewport + min, viewport + max, ImGui.GetColorU32(colour), 5 * scale, ImDrawFlags.None, line);
            draw.PopClipRect();
        }
    }

    public static float Scale(AtkResNode* node)
    {
        var scale = 1f;
        for (; node != null; node = node->ParentNode)
            scale *= node->ScaleX;
        return scale;
    }

    public static Vector4 Colour(SlotStatus status) => status switch
    {
        SlotStatus.Equipped => MainWindow.Green,
        SlotStatus.NeedsMelds => MainWindow.Yellow,
        SlotStatus.Owned => MainWindow.Blue,
        _ => MainWindow.Red,
    };

    public static bool IsShown(AtkResNode* node)
    {
        for (; node != null; node = node->ParentNode)
            if (!node->IsVisible())
                return false;
        return true;
    }

    /// <summary>Screen areas of game windows in front of this one, so frames do not shine through them.</summary>
    public static List<Area> WindowsAbove(AtkUnitBase* addon)
    {
        var areas = new List<Area>();
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
            return areas;
        ref var units = ref manager->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < units.Count && i < units.Entries.Length; i++)
        {
            var other = units.Entries[i].Value;
            if (other == null || other == addon || !other->IsVisible || other->RootNode == null)
                continue;
            // The tabs inside the Character window are separate windows to the game.
            if (other->ParentId == addon->Id || other->HostId == addon->Id)
                continue;
            if (other->WindowNode == null && other->NameString != "ItemDetail")
                continue;
            if (!WindowOrder.IsInFront(other->DepthLayer, other->DrawOrderIndex, addon->DepthLayer, addon->DrawOrderIndex))
                continue;
            areas.Add(new Area(other->X, other->Y, other->X + other->GetScaledWidth(true), other->Y + other->GetScaledHeight(true)));
        }

        return areas;
    }
}
