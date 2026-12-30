using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using EasyBIS.Core;
using EasyBIS.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;

namespace EasyBIS.Windows;

public sealed class MainWindow : Window
{
    internal static readonly Vector4 Green = new(0.45f, 0.85f, 0.45f, 1), Yellow = new(0.95f, 0.8f, 0.35f, 1),
                                    Red = new(0.95f, 0.45f, 0.4f, 1), Grey = new(0.65f, 0.65f, 0.65f, 1),
                                    Blue = new(0.4f, 0.7f, 1f, 1);

    private readonly Configuration config;
    private readonly Action save;
    private readonly GameItems items;
    private readonly InventoryReader inventory;
    private readonly IPlayerState player;
    private readonly ITextureProvider textures;
    private readonly IPluginLog log;
    private readonly Matcher matcher;
    private readonly SetStats stats;
    private (GearSet Set, IReadOnlyList<StatLine> Lines)? shownStats;
    private readonly FileDialogManager files = new();
    private readonly List<GearSheet> sheets = [];

    private SetResult? result;
    private DateTime nextRefresh;
    private string message = "";
    private bool messageIsError;
    private DateTime messageUntil;
    private string lastJob = "";

    public MainWindow(Configuration config, Action save, GameItems items, InventoryReader inventory,
                      IPlayerState player, ITextureProvider textures, IPluginLog log) : base("EasyBIS###EasyBIS")
    {
        (this.config, this.save, this.items, this.inventory) = (config, save, items, inventory);
        (this.player, this.textures, this.log) = (player, textures, log);
        matcher = new Matcher(items);
        stats = new SetStats(items);
        Size = new Vector2(820, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(440, 300), MaximumSize = new Vector2(4000, 4000) };

        for (var i = 0; i < config.Sheets.Count; i++)
        {
            try
            {
                sheets.Add(SheetParser.Parse(config.Sheets[i].Json));
            }
            catch (FormatException e)
            {
                log.Warning(e, "Dropping a saved sheet that can no longer be read");
                config.Sheets.RemoveAt(i--);
            }
        }
    }

    public override void OnOpen() => nextRefresh = default;

    /// <summary>The selected set compared with what the character owns, at most a second old.</summary>
    public (GearSheet Sheet, SetResult Result)? Current()
    {
        FollowJob();
        if (sheets.Count == 0 || !player.IsLoaded)
            return null;

        config.SelectedSheet = Math.Clamp(config.SelectedSheet, 0, sheets.Count - 1);
        var sheet = sheets[config.SelectedSheet];
        var saved = config.Sheets[config.SelectedSheet];
        saved.SelectedSet = Math.Clamp(saved.SelectedSet, 0, sheet.Sets.Count - 1);
        if (result == null || DateTime.UtcNow >= nextRefresh)
        {
            result = matcher.Evaluate(sheet, sheet.Sets[saved.SelectedSet], inventory.ReadAll());
            nextRefresh = DateTime.UtcNow.AddSeconds(1);
        }

        return (sheet, result);
    }

    public string CurrentJob => player.IsLoaded ? items.JobCode(player.ClassJob.RowId) : "";

    public override void Draw()
    {
        FollowJob();
        files.Draw();

        if (sheets.Count == 0)
        {
            DrawWelcome();
            return;
        }

        config.SelectedSheet = Math.Clamp(config.SelectedSheet, 0, sheets.Count - 1);
        var saved = config.Sheets[config.SelectedSheet];
        saved.SelectedSet = Math.Clamp(saved.SelectedSet, 0, sheets[config.SelectedSheet].Sets.Count - 1);
        DrawHeader(sheets[config.SelectedSheet], saved);
        if (sheets.Count == 0)
            return;

        // The header may just have changed the selection, so look everything up again.
        var current = Current();
        var set = sheets[config.SelectedSheet].Sets[config.Sheets[config.SelectedSheet].SelectedSet];
        DrawStats(sheets[config.SelectedSheet], set);
        if (current is { } shown)
            DrawOverview(shown.Sheet, shown.Result);
        ImGui.Spacing();

        if (!ImGui.BeginTabBar("tabs"))
            return;
        if (ImGui.BeginTabItem("Gear###gear"))
        {
            if (BeginContent())
                DrawGear(current?.Result);
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        var melds = current?.Result.Materia.Sum(m => m.Needed) ?? 0;
        if (ImGui.BeginTabItem(melds > 0 ? $"Materia & food ({melds})###supplies" : "Materia & food###supplies"))
        {
            if (BeginContent())
                DrawSupplies(set, current?.Result);
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Settings###settings"))
        {
            if (BeginContent())
                DrawSettings();
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    /// <summary>Scrolls below the tabs, so the header stays in view. Needs EndChild either way.</summary>
    private static bool BeginContent()
    {
        ImGui.Spacing();
        return ImGui.BeginChild("content", Vector2.Zero);
    }

    private void DrawWelcome()
    {
        ImGui.Spacing();
        ImGui.TextColored(Blue, "Add your first sheet");
        ImGui.TextWrapped("Export a sheet from xivgear.app as JSON. Then copy the text and import it from the clipboard, or pick the saved file.");
        ImGui.Spacing();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Clipboard, "Import from clipboard"))
            Import(ImGui.GetClipboardText(), "the clipboard");
        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FolderOpen, "Import files"))
            PickFiles();
        DrawMessage();
    }

    private void DrawHeader(GearSheet sheet, SavedSheet saved)
    {
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var buttons = 3 * (34 * ImGuiHelpers.GlobalScale + spacing);
        var width = Math.Max(120 * ImGuiHelpers.GlobalScale, (ImGui.GetContentRegionAvail().X - buttons - spacing) / 2);

        ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo("##sheet", $"{sheet.Job}: {sheet.Name}"))
        {
            for (var i = 0; i < sheets.Count; i++)
                if (ImGui.Selectable($"{sheets[i].Job}: {sheets[i].Name}##sheet{i}", i == config.SelectedSheet))
                    Select(i, config.Sheets[i].SelectedSet);
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo("##set", sheet.Sets[saved.SelectedSet].Name))
        {
            for (var i = 0; i < sheet.Sets.Count; i++)
            {
                if (ImGui.Selectable($"{sheet.Sets[i].Name}##set{i}", i == saved.SelectedSet))
                    Select(sheets.IndexOf(sheet), i);
                if (ImGui.IsItemHovered() && sheet.Sets[i].Description.Length > 0)
                    ImGui.SetTooltip(sheet.Sets[i].Description);
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered() && sheet.Sets[saved.SelectedSet].Description.Length > 0)
            ImGui.SetTooltip(sheet.Sets[saved.SelectedSet].Description);

        ImGui.SameLine();
        if (ImGuiComponents.IconButton("clipboard", FontAwesomeIcon.Clipboard))
            Import(ImGui.GetClipboardText(), "the clipboard");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Import a sheet from the clipboard");
        ImGui.SameLine();
        if (ImGuiComponents.IconButton("files", FontAwesomeIcon.FolderOpen))
            PickFiles();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Import sheets from files");
        ImGui.SameLine();
        if (ImGuiComponents.IconButton("remove", FontAwesomeIcon.Trash) && ImGui.GetIO().KeyCtrl)
        {
            sheets.RemoveAt(config.SelectedSheet);
            config.Sheets.RemoveAt(config.SelectedSheet);
            Select(0, null);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hold Ctrl and click to remove the selected sheet from the plugin");
        DrawMessage();
    }

    private void DrawMessage()
    {
        // Errors stay until the next import.
        if (message.Length > 0 && (messageIsError || DateTime.UtcNow < messageUntil))
            ImGui.TextColored(messageIsError ? Red : Green, message);
    }

    private void PickFiles()
    {
        // Z: is the Linux root under Wine.
        var start = Directory.Exists(config.LastFolder) ? config.LastFolder
            : Directory.Exists(@"Z:\home") ? @"Z:\home" : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        files.OpenFileDialog("Import xivgear sheets", "xivgear export{.json}", (ok, paths) =>
        {
            if (!ok)
                return;
            foreach (var path in paths)
                ImportFile(path);
        }, 0, start, false);
    }

    /// <summary>The finished set's stats, as xivgear shows them.</summary>
    private void DrawStats(GearSheet sheet, GearSet set)
    {
        if (!ReferenceEquals(shownStats?.Set, set))
            shownStats = (set, stats.Lines(sheet, set));
        var lines = shownStats!.Value.Lines;
        if (lines.Count == 0)
            return;

        ImGui.Spacing();
        var columns = Math.Clamp((int)(ImGui.GetContentRegionAvail().X / (82 * ImGuiHelpers.GlobalScale)), 1, lines.Count);
        if (!ImGui.BeginTable("stats", columns, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.SizingStretchProp))
            return;
        foreach (var line in lines)
        {
            ImGui.TableNextColumn();
            ImGui.BeginGroup();
            ImGui.TextColored(Grey, line.Label);
            ImGui.TextUnformatted(line.Value);
            // Always three lines, so every cell has the same height.
            foreach (var effect in line.Effect.Split(' ', 2) is [var chance, var damage] && damage.StartsWith('x') ? [chance, damage] : new[] { line.Effect })
                ImGui.TextColored(Blue, effect.Length > 0 ? effect : " ");
            ImGui.EndGroup();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{line.Name}\nFor the finished set with food{(sheet.PartyBonus > 0 ? $" and {sheet.PartyBonus}% party bonus" : "")}");
        }

        ImGui.EndTable();
    }

    /// <summary>One bar segment per slot in the status colours, with the counts below. It doubles as the colour legend.</summary>
    private static void DrawOverview(GearSheet sheet, SetResult current)
    {
        if (current.Slots.Count == 0)
            return;
        var statuses = new[] { SlotStatus.Equipped, SlotStatus.Owned, SlotStatus.NeedsMelds, SlotStatus.Missing };
        ImGui.Spacing();
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 10 * ImGuiHelpers.GlobalScale);
        var gap = 3 * ImGuiHelpers.GlobalScale;
        var step = (size.X + gap) / current.Slots.Count;
        var index = 0;
        foreach (var status in statuses)
            foreach (var _ in current.Slots.Where(s => s.Status == status))
            {
                var min = start + new Vector2(step * index++, 0);
                draw.AddRectFilled(min, min + new Vector2(step - gap, size.Y), ImGui.GetColorU32(NativeUi.Colour(status)), 3 * ImGuiHelpers.GlobalScale);
            }

        ImGui.Dummy(size);
        ImGui.TextUnformatted($"{current.Ready} of {current.Slots.Count} ready");
        foreach (var status in statuses)
        {
            var count = current.Slots.Count(s => s.Status == status);
            if (count == 0)
                continue;
            ImGui.SameLine(0, 18 * ImGuiHelpers.GlobalScale);
            ImGui.TextColored(NativeUi.Colour(status), $"{count} {StatusName(status)}");
        }

        if (sheet.IlvlSync is { } sync)
        {
            ImGui.SameLine(0, 18 * ImGuiHelpers.GlobalScale);
            ImGui.TextColored(Grey, $"Synced to i{sync}");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Level {sheet.Level}, item level {sync}. Items with the same synced stats count too.");
        }
    }

    private static string StatusName(SlotStatus status) => status switch
    {
        SlotStatus.Equipped => "equipped", SlotStatus.Owned => "to equip", SlotStatus.NeedsMelds => "to meld", _ => "missing",
    };

    private void DrawGear(SetResult? current)
    {
        if (current == null)
        {
            ImGui.TextColored(Grey, "Log in with a character to compare your gear.");
            return;
        }

        var slots = current.Slots.Where(s => !config.HideDone || s.Status is SlotStatus.Missing or SlotStatus.NeedsMelds).ToList();
        if (slots.Count == 0)
        {
            ImGui.TextColored(Green, "You have everything for this set.");
            return;
        }

        // Weapon and armour on the left, accessories on the right, like the Character window.
        var left = slots.Where(s => !IsAccessory(s.Wanted.Slot)).ToList();
        var right = slots.Where(s => IsAccessory(s.Wanted.Slot)).ToList();
        var wide = left.Count > 0 && right.Count > 0 && ImGui.GetContentRegionAvail().X >= 600 * ImGuiHelpers.GlobalScale;
        if (!ImGui.BeginTable("slots", wide ? 2 : 1, ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.SizingStretchSame))
            return;
        if (wide)
            for (var i = 0; i < Math.Max(left.Count, right.Count); i++)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (i < left.Count)
                    DrawSlot(left[i]);
                ImGui.TableNextColumn();
                if (i < right.Count)
                    DrawSlot(right[i]);
            }
        else
            foreach (var slot in left.Concat(right))
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                DrawSlot(slot);
            }

        ImGui.EndTable();
    }

    private static bool IsAccessory(GearSlot slot) => slot is GearSlot.Ears or GearSlot.Neck or GearSlot.Wrist or GearSlot.RingLeft or GearSlot.RingRight;

    private void DrawSlot(SlotResult slot)
    {
        var shown = slot.Item?.ItemId ?? slot.Wanted.ItemId;
        ImGui.Dummy(new Vector2(0, ImGuiHelpers.GlobalScale));
        DrawIcon(shown, 40, NativeUi.Colour(slot.Status));
        ImGui.SameLine(0, 10 * ImGuiHelpers.GlobalScale);
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Grey, $"{SlotName(slot.Wanted.Slot)}  i{items.Get(shown)?.Ilvl}");
        DrawName(shown);
        DrawStatus(slot);
        if (shown != slot.Wanted.ItemId)
            ImGui.TextColored(Grey, $"Same stats as {Name(slot.Wanted.ItemId)}");
        else if (slot.Status == SlotStatus.Missing && slot.Alternatives.Count > 0)
        {
            ImGui.TextColored(Grey, $"or {slot.Alternatives.Count} other item(s) with the same stats");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(string.Join("\n", slot.Alternatives.Select(a => $"{a.Name} (i{a.Ilvl}){Source(a.Id)}")));
        }

        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        ImGui.Dummy(new Vector2(0, ImGuiHelpers.GlobalScale));
    }

    /// <summary>What to do for a slot. Also used by the Character window tooltip.</summary>
    internal void DrawStatus(SlotResult slot)
    {
        switch (slot.Status)
        {
            case SlotStatus.Equipped:
                ImGui.TextColored(Green, "Equipped");
                break;
            case SlotStatus.Owned:
                ImGui.TextColored(Blue, $"Have it: {slot.Item!.Where}");
                break;
            case SlotStatus.NeedsMelds:
                ImGui.TextColored(Yellow, $"Needs melds: {slot.Item!.Where}");
                break;
            default:
                ImGui.TextColored(Red, "Missing" + Source(slot.Wanted.ItemId));
                break;
        }

        foreach (var group in slot.MissingMateria.GroupBy(m => m))
        {
            DrawIcon(group.Key, ImGui.GetTextLineHeight() / ImGuiHelpers.GlobalScale);
            ImGui.SameLine();
            ImGui.TextUnformatted($"{group.Count()}x {Name(group.Key)}");
        }

        foreach (var group in slot.WrongMateria.GroupBy(m => m))
            ImGui.TextColored(Grey, $"In the way: {group.Count()}x {Name(group.Key)}");
        if (slot.Wanted.RelicStats.Count > 0)
            ImGui.TextColored(Grey, "Check stats: " + string.Join(", ", slot.Wanted.RelicStats.OrderByDescending(s => s.Value).Select(s => $"{StatName(s.Key)} {s.Value}")));
    }

    private void DrawSupplies(GearSet set, SetResult? current)
    {
        if (current == null)
        {
            ImGui.TextColored(Grey, "Log in with a character to compare your gear.");
            return;
        }

        Heading("Materia still to meld");
        if (current.Materia.Count == 0)
            ImGui.TextColored(Green, "Nothing to meld.");
        else if (ImGui.BeginTable("materia", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX))
        {
            ImGui.TableSetupColumn("Materia", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Need", ImGuiTableColumnFlags.WidthFixed, 70 * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, 70 * ImGuiHelpers.GlobalScale);
            ImGui.TableHeadersRow();
            foreach (var need in current.Materia)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                DrawItem(need.ItemId);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{need.Needed}");
                ImGui.TableNextColumn();
                ImGui.TextColored(need.InStock >= need.Needed ? Green : Red, $"{need.InStock}");
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        Heading("Food");
        if (set.FoodId == 0)
        {
            ImGui.TextColored(Grey, "The set has no food selected.");
            return;
        }

        DrawItem(set.FoodId);
        ImGui.SameLine(0, 18 * ImGuiHelpers.GlobalScale);
        ImGui.TextColored(current.FoodInStock > 0 ? Green : Red, $"have {current.FoodInStock}");
    }

    private void DrawSettings()
    {
        Heading("Window");
        Setting("Follow my job", "Switches to a sheet for your job when you change jobs.", config.FollowJob, on =>
        {
            config.FollowJob = on;
            lastJob = "";
        });
        Setting("Only show what's missing", "Hides gear in the Gear tab that is ready.", config.HideDone, on => config.HideDone = on);

        ImGui.Spacing();
        Heading("Highlights in the game's windows");
        Setting("Character window", "Only while you are on the job of the selected sheet.", config.HighlightCharacter, on => config.HighlightCharacter = on);
        Legend((Green, "Equipped and fully melded"), (Blue, "You own it, but it is not equipped"), (Yellow, "Needs melds"), (Red, "Missing"));
        Setting("Inventory and armoury chest", "Only while you are on the job of the selected sheet. Tabs that hold such an item are framed too.",
            config.HighlightInventory, on => config.HighlightInventory = on);
        Legend((Blue, "Equip this"), (Yellow, "Belongs in the set, but needs melds"));
        Setting("Materia melding", "On every job, for the selected set.", config.HighlightMelding, on => config.HighlightMelding = on);
        Legend((Yellow, "Gear: still needs melds"), (Green, "Gear: fully melded"), (Red, "Gear: wrong materia in the way, retrieve it first"),
            (Blue, "Materia: meld this next"), (Yellow, "Materia: also needed, but later"));

        ImGui.Spacing();
        Heading("Saddlebag and retainers");
        var stored = inventory.Stored;
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Grey, stored.Count == 0
            ? "Open your saddlebag and each retainer's inventory once so they are included."
            : "Remembered from the last time you opened them. Open them again to refresh.");
        ImGui.PopTextWrapPos();
        foreach (var entry in stored)
        {
            ImGui.BulletText(entry.Name);
            ImGui.SameLine();
            ImGui.TextColored(Grey, $"last changed {entry.Seen.ToLocalTime():g}");
        }
    }

    private void Setting(string label, string explanation, bool value, Action<bool> set)
    {
        if (ImGui.Checkbox(label, ref value))
        {
            set(value);
            save();
        }

        ImGui.Indent(ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X);
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Grey, explanation);
        ImGui.PopTextWrapPos();
        ImGui.Unindent(ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X);
    }

    private static void Legend(params (Vector4 Colour, string Text)[] entries)
    {
        var indent = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X;
        var box = new Vector2(ImGui.GetTextLineHeight());
        ImGui.Indent(indent);
        foreach (var (colour, text) in entries)
        {
            var min = ImGui.GetCursorScreenPos();
            Outline(min, min + box, colour);
            ImGui.Dummy(box);
            ImGui.SameLine();
            ImGui.TextUnformatted(text);
        }

        ImGui.Unindent(indent);
        ImGui.Spacing();
    }

    private static void Heading(string text)
    {
        ImGui.TextColored(Blue, text);
        ImGui.Separator();
        ImGui.Spacing();
    }

    /// <summary>The same frame as in the game's windows.</summary>
    private static void Outline(Vector2 min, Vector2 max, Vector4 colour)
    {
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, max, ImGui.GetColorU32(colour with { W = 0.14f }), 4 * ImGuiHelpers.GlobalScale);
        draw.AddRect(min, max, ImGui.GetColorU32(colour), 4 * ImGuiHelpers.GlobalScale, ImDrawFlags.None, 2 * ImGuiHelpers.GlobalScale);
    }

    private void DrawIcon(uint id, float size, Vector4? frame = null)
    {
        var area = new Vector2(size * ImGuiHelpers.GlobalScale);
        var min = ImGui.GetCursorScreenPos();
        if (textures.GetFromGameIcon(new GameIconLookup(items.Icon(id))).GetWrapOrDefault() is { } icon)
            ImGui.Image(icon.Handle, area);
        else
            ImGui.Dummy(area);
        if (frame is { } colour)
            Outline(min, min + area, colour);
    }

    private void DrawItem(uint id)
    {
        DrawIcon(id, 24);
        ImGui.SameLine();
        DrawName(id);
    }

    private void DrawName(uint id)
    {
        ImGui.TextUnformatted(Name(id));
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Item level {items.Get(id)?.Ilvl}{Source(id)}\nClick to copy the name");
        if (ImGui.IsItemClicked())
            ImGui.SetClipboardText(Name(id));
    }

    private void ImportFile(string path)
    {
        try
        {
            Import(File.ReadAllText(path), Path.GetFileName(path));
            config.LastFolder = Path.GetDirectoryName(path) ?? "";
            save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Warning(e, "Could not read {Path}", path);
            (message, messageIsError) = ($"Could not read {Path.GetFileName(path)}.", true);
        }
    }

    private void Import(string text, string from)
    {
        try
        {
            var sheet = SheetParser.Parse(text ?? "");
            // Importing a newer export of the same sheet replaces it.
            var index = sheets.FindIndex(s => s.Name == sheet.Name && s.Job == sheet.Job);
            if (index < 0)
            {
                index = sheets.Count;
                sheets.Add(sheet);
                config.Sheets.Add(new SavedSheet());
            }

            sheets[index] = sheet;
            config.Sheets[index].Json = text!;
            Select(index, 0);
            (message, messageIsError) = ($"Imported {sheet.Name} with {sheet.Sets.Count} set(s).", false);
            messageUntil = DateTime.UtcNow.AddSeconds(8);
        }
        catch (FormatException e)
        {
            (message, messageIsError) = ($"Could not import {from}: {e.Message}", true);
        }
    }

    private void Select(int sheet, int? set)
    {
        config.SelectedSheet = sheet;
        if (set is { } index && sheet < config.Sheets.Count)
            config.Sheets[sheet].SelectedSet = index;
        result = null;
        save();
    }

    private void FollowJob()
    {
        if (!config.FollowJob || !player.IsLoaded)
            return;
        var job = items.JobCode(player.ClassJob.RowId);
        if (job == lastJob)
            return;
        lastJob = job;
        var current = config.SelectedSheet < sheets.Count ? sheets[config.SelectedSheet].Job : "";
        var index = sheets.FindIndex(s => s.Job == job);
        if (index >= 0 && current != job)
            Select(index, null);
    }

    internal string Name(uint id) => items.Get(id)?.Name ?? $"Unknown item {id}";

    private string Source(uint id)
    {
        var parts = new List<string>();
        if (items.IsMarketable(id))
            parts.Add("market board");
        if (items.IsCraftable(id))
            parts.Add("craftable");
        return parts.Count == 0 ? "" : $" ({string.Join(", ", parts)})";
    }

    private static string SlotName(GearSlot slot) => slot switch
    {
        GearSlot.OffHand => "Off-hand", GearSlot.Hand => "Hands", GearSlot.Wrist => "Wrists",
        GearSlot.RingLeft or GearSlot.RingRight => "Ring", _ => slot.ToString(),
    };

    private static string StatName(string key) => key switch
    {
        "crit" => "Crit", "dhit" => "Direct Hit", "determination" => "Det", "spellspeed" => "Spell Speed",
        "skillspeed" => "Skill Speed", "piety" => "Piety", "tenacity" => "Tenacity", _ => key,
    };
}
