using System;
using System.Collections.Generic;
using System.Linq;
using EasyBIS.Core;
using Lumina.Data;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace EasyBIS.Game;

/// <summary>Item data straight from the game's own sheets, so new patches need no plugin update.</summary>
public sealed class GameItems : IStatSource
{
    private readonly ExcelSheet<Item> items;
    private readonly ExcelSheet<ItemLevel> itemLevels;
    private readonly ExcelSheet<BaseParam> baseParams;
    private readonly ExcelSheet<EquipSlotCategory> slotCategories;
    private readonly ExcelSheet<Materia> materia;
    private readonly Lazy<HashSet<uint>> craftable;
    private readonly ExcelModule excel;
    private readonly Dictionary<uint, ItemInfo?> cache = [];
    private Dictionary<uint, (uint Param, int Value)>? materiaValues;
    private readonly Dictionary<string, IReadOnlyList<ItemInfo>> gearByJob = [];

    public GameItems(ExcelModule excel, Language? language = null)
    {
        this.excel = excel;
        items = excel.GetSheet<Item>(language);
        itemLevels = excel.GetSheet<ItemLevel>();
        baseParams = excel.GetSheet<BaseParam>(language);
        slotCategories = excel.GetSheet<EquipSlotCategory>();
        materia = excel.GetSheet<Materia>();
        craftable = new Lazy<HashSet<uint>>(() => excel.GetSheet<Recipe>().Select(r => r.ItemResult.RowId).Where(id => id != 0).ToHashSet());
    }

    public ItemInfo? Get(uint id)
    {
        if (!cache.TryGetValue(id, out var info))
            cache[id] = info = id != 0 && items.GetRowOrDefault(id) is { } row ? Convert(row) : null;
        return info;
    }

    public JobInfo? Job(string job)
    {
        if (excel.GetSheet<ClassJob>(Language.English).Where(j => j.Abbreviation.ExtractText() == job).Select(j => (ClassJob?)j).FirstOrDefault() is not { } row)
            return null;
        (JobRole Role, uint Main, int Percent)? found = row.Role switch
        {
            1 => (JobRole.Tank, Param.Strength, row.ModifierStrength),
            2 when row.PrimaryStat == Param.Dexterity => (JobRole.Melee, Param.Dexterity, row.ModifierDexterity),
            2 => (JobRole.Melee, Param.Strength, row.ModifierStrength),
            3 when row.PrimaryStat == Param.Intelligence => (JobRole.Caster, Param.Intelligence, row.ModifierIntelligence),
            3 => (JobRole.Ranged, Param.Dexterity, row.ModifierDexterity),
            4 => (JobRole.Healer, Param.Mind, row.ModifierMind),
            _ => null,
        };
        return found is { } f ? new JobInfo(f.Role, f.Main, f.Percent, row.ModifierVitality, row.ModifierHitPoints) : null;
    }

    public IReadOnlyList<FoodBonus> Food(uint itemId)
    {
        if (items.GetRowOrDefault(itemId)?.ItemAction.ValueNullable is not { } action
            || excel.GetSheet<ItemFood>().GetRowOrDefault(action.Data[1]) is not { } food)
            return [];
        return food.Params.Where(p => p.BaseParam.RowId != 0 && p.IsRelative)
            .Select(p => new FoodBonus(p.BaseParam.RowId, p.ValueHQ, p.MaxHQ)).ToList();
    }

    (uint Param, int Value)? IStatSource.Materia(uint itemId)
    {
        materiaValues ??= materia.SelectMany(m => m.Item.Select((item, grade) => (Id: item.RowId, m.BaseParam.RowId, Value: (int)m.Value[grade])))
            .Where(m => m.Id != 0).GroupBy(m => m.Id).ToDictionary(g => g.Key, g => (g.First().RowId, g.First().Value));
        return materiaValues.TryGetValue(itemId, out var value) ? value : null;
    }

    public (int Slots, bool CanOvermeld) MeldSlots(uint id)
        => items.GetRowOrDefault(id) is { } row ? (row.MateriaSlotCount, row.IsAdvancedMeldingPermitted) : (0, false);

    public IReadOnlyList<ItemInfo> GearFor(string job)
    {
        if (gearByJob.TryGetValue(job, out var known))
            return known;

        var property = typeof(ClassJobCategory).GetProperty(job);
        var categories = property == null
            ? []
            : excel.GetSheet<ClassJobCategory>().Where(c => property.GetValue(c) is true).Select(c => c.RowId).ToHashSet();
        return gearByJob[job] = items
            .Where(i => i.EquipSlotCategory.RowId != 0 && i.LevelItem.RowId >= 300 && categories.Contains(i.ClassJobCategory.RowId))
            .Select(i => Get(i.RowId)!).ToList();
    }

    public int? StatCap(ItemInfo item, uint baseParam, int ilvl)
    {
        if (itemLevels.GetRowOrDefault((uint)ilvl) is not { } level || baseParams.GetRowOrDefault(baseParam) is not { } param
            || slotCategories.GetRowOrDefault(item.SlotCategory) is not { } slot || LevelValue(level, baseParam) is not { } value)
            return null;
        var meld = item.MeldIndex < param.MeldParam.Count ? param.MeldParam[item.MeldIndex] : 100;
        return StatMath.Cap(value, SlotPercent(param, slot), meld);
    }

    /// <summary>Materia are stored on gear as a Materia row plus a grade. Sheets use item ids.</summary>
    public uint MateriaItem(uint row, byte grade)
        => row != 0 && materia.GetRowOrDefault(row) is { } m && grade < m.Item.Count ? m.Item[grade].RowId : 0;

    /// <summary>English job code as used by xivgear. The game's default abbreviation depends on the client language.</summary>
    public string JobCode(uint classJob)
        => excel.GetSheet<ClassJob>(Language.English).GetRowOrDefault(classJob)?.Abbreviation.ExtractText() ?? "";

    public uint Icon(uint id) => items.GetRowOrDefault(id)?.Icon ?? 0;

    public bool IsMarketable(uint id) => items.GetRowOrDefault(id) is { } i && i.ItemSearchCategory.RowId != 0 && !i.IsUntradable;

    public bool IsCraftable(uint id) => craftable.Value.Contains(id);

    private static ItemInfo Convert(Item row)
    {
        var stats = new Dictionary<uint, int>();
        void Add(uint param, int value)
        {
            if (param != 0 && value != 0)
                stats[param] = stats.GetValueOrDefault(param) + value;
        }

        Add(12, row.DamagePhys);
        Add(13, row.DamageMag);
        for (var i = 0; i < row.BaseParam.Count; i++)
            Add(row.BaseParam[i].RowId, row.BaseParamValue[i]);
        if (row.CanBeHq)
            for (var i = 0; i < row.BaseParamSpecial.Count; i++)
                Add(row.BaseParamSpecial[i].RowId, row.BaseParamValueSpecial[i]);

        // Purple gear with neither materia slots nor substats is a relic whose stats the player picks.
        var hasSubstats = stats.Keys.Any(k => k is 6 or 19 or 22 or 27 or 44 or 45 or 46);
        var relic = row.EquipSlotCategory.RowId != 0 && row.MateriaSlotCount == 0 && row.Rarity == 4 && !hasSubstats;
        return new ItemInfo(row.RowId, row.Name.ExtractText(), (int)row.LevelItem.RowId, row.LevelEquip,
            row.EquipSlotCategory.RowId, row.CanBeHq, row.IsUnique, relic, row.BaseParamModifier, stats);
    }

    private static int? LevelValue(ItemLevel l, uint param) => param switch
    {
        1 => l.Strength, 2 => l.Dexterity, 3 => l.Vitality, 4 => l.Intelligence, 5 => l.Mind, 6 => l.Piety,
        12 => l.PhysicalDamage, 13 => l.MagicalDamage, 19 => l.Tenacity, 22 => l.DirectHitRate, 27 => l.CriticalHit,
        44 => l.Determination, 45 => l.SkillSpeed, 46 => l.SpellSpeed,
        _ => null,
    };

    private static int SlotPercent(BaseParam p, EquipSlotCategory s)
    {
        if (s.MainHand == 1) return s.OffHand == -1 ? p.TwoHandWeaponPercent : p.OneHandWeaponPercent;
        if (s.OffHand == 1) return p.OffHandPercent;
        if (s.Head == 1) return p.HeadPercent;
        if (s.Body == 1) return p.ChestPercent;
        if (s.Gloves == 1) return p.HandsPercent;
        if (s.Legs == 1) return p.LegsPercent;
        if (s.Feet == 1) return p.FeetPercent;
        if (s.Ears == 1) return p.EarringPercent;
        if (s.Neck == 1) return p.NecklacePercent;
        if (s.Wrists == 1) return p.BraceletPercent;
        return p.RingPercent;
    }
}
