using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyBIS.Core;

/// <summary>Rows of the game's BaseParam sheet.</summary>
public static class Param
{
    public const uint Strength = 1, Dexterity = 2, Vitality = 3, Intelligence = 4, Mind = 5, Piety = 6, PhysicalDamage = 12,
        MagicalDamage = 13, Tenacity = 19, DirectHit = 22, CriticalHit = 27, Determination = 44, SkillSpeed = 45, SpellSpeed = 46;
}

public enum JobRole { Tank, Melee, Ranged, Healer, Caster }

/// <param name="MainPercent">Job modifier of the main stat.</param>
/// <param name="HpPercent">Job modifier of the hit points.</param>
public sealed record JobInfo(JobRole Role, uint MainStat, int MainPercent, int VitalityPercent, int HpPercent);

public sealed record FoodBonus(uint Param, int Percent, int Max);

public interface IStatSource : IItemSource
{
    /// <summary>Null for jobs without combat stats.</summary>
    JobInfo? Job(string job);

    /// <summary>High quality bonuses of a food item.</summary>
    IReadOnlyList<FoodBonus> Food(uint itemId);

    (uint Param, int Value)? Materia(uint itemId);
}

/// <param name="Effect">What the value does, for example "22.4% x1.574". Empty when there is nothing to add.</param>
public sealed record StatLine(string Label, string Name, string Value, string Effect);

/// <summary>Calculates the stats of a set the way xivgear does (its formulas are in the xivmath package).</summary>
public sealed class SetStats(IStatSource items)
{
    private sealed record LevelInfo(int Main, int Sub, int Div, int Hp, double TankHp, double OtherHp);

    private static readonly Dictionary<int, LevelInfo> Levels = new()
    {
        [50] = new(202, 341, 341, 1400, 15.5, 11.2), [60] = new(218, 354, 600, 1500, 17.5, 12.9),
        [70] = new(292, 364, 900, 1700, 18.8, 14), [80] = new(340, 380, 1300, 2000, 26.6, 18.8),
        [90] = new(390, 400, 1900, 3000, 34.6, 24.3), [100] = new(440, 420, 2780, 4000, 43, 30.1),
    };

    // Strength, dexterity, vitality, intelligence, mind.
    private static readonly Dictionary<string, int[]> Races = new()
    {
        ["Duskwight"] = [0, 0, -1, 3, 1], ["Wildwood"] = [0, 3, -1, 2, -1],
        ["Seekers of the Sun"] = [2, 3, 0, -1, -1], ["Keepers of the Moon"] = [-1, 2, -2, 1, 3],
        ["Sea Wolf"] = [2, -1, 3, -2, 1], ["Hellsguard"] = [0, -2, 3, 0, 2],
        ["The Lost"] = [3, -3, 3, -3, 3], ["Helion"] = [3, -3, 3, -3, 3],
        ["Highlander"] = [3, 0, 2, -2, 0], ["Midlander"] = [2, -1, 0, 3, -1],
        ["Plainsfolk"] = [-1, 3, -1, 2, 0], ["Dunesfolk"] = [-1, 1, -2, 2, 3],
        ["Rava"] = [0, 3, -2, 1, 1], ["Veena"] = [-1, 0, -1, 3, 2],
        ["Xaela"] = [3, 0, 2, 0, -2], ["Raen"] = [-1, 2, -1, 0, 3],
    };

    private static readonly Dictionary<string, uint> RelicParams = new()
    {
        ["crit"] = Param.CriticalHit, ["dhit"] = Param.DirectHit, ["determination"] = Param.Determination, ["piety"] = Param.Piety,
        ["tenacity"] = Param.Tenacity, ["skillspeed"] = Param.SkillSpeed, ["spellspeed"] = Param.SpellSpeed,
    };

    /// <summary>Totals by BaseParam row, with food, race and party bonus. Null when the job or level is not supported.</summary>
    public IReadOnlyDictionary<uint, int>? Totals(GearSheet sheet, GearSet set)
    {
        if (!Levels.TryGetValue(sheet.Level, out var level) || items.Job(sheet.Job) is not { } job)
            return null;

        var total = new Dictionary<uint, int>
        {
            [job.MainStat] = level.Main * job.MainPercent / 100, [Param.Vitality] = level.Main * job.VitalityPercent / 100,
            [Param.Determination] = level.Main, [Param.Piety] = level.Main,
            [Param.CriticalHit] = level.Sub, [Param.DirectHit] = level.Sub, [Param.Tenacity] = level.Sub,
            [Param.SkillSpeed] = level.Sub, [Param.SpellSpeed] = level.Sub,
        };
        void Add(uint param, int value) => total[param] = total.GetValueOrDefault(param) + value;

        foreach (var wanted in set.Items)
            if (items.Get(wanted.ItemId) is { } item)
                foreach (var (param, value) in ItemStats(item, wanted, sheet))
                    Add(param, value);
        if (sheet.Race != null && Races.TryGetValue(sheet.Race, out var race))
            for (var i = 0; i < race.Length; i++)
                Add((uint)i + 1, race[i]);

        // Food counts from the value before the party bonus.
        var food = items.Food(set.FoodId).Select(f => (f.Param, Value: Math.Min(f.Max, total.GetValueOrDefault(f.Param) * f.Percent / 100))).ToList();
        foreach (var param in new[] { job.MainStat, Param.Vitality })
            total[param] = total[param] * (100 + sheet.PartyBonus) / 100;
        foreach (var (param, value) in food)
            Add(param, value);
        return total;
    }

    private Dictionary<uint, int> ItemStats(ItemInfo item, WantedItem wanted, GearSheet sheet)
    {
        var synced = SyncEquivalence.IsSynced(item, sheet);
        var stats = new Dictionary<uint, int>(item.Stats);
        var melded = new HashSet<uint>();
        foreach (var (key, value) in wanted.RelicStats)
            if (RelicParams.TryGetValue(key, out var param))
                stats[param] = stats.GetValueOrDefault(param) + value;
        // Synced items lose their melds.
        if (!synced)
            foreach (var id in wanted.Materia)
                if (items.Materia(id) is { } materia)
                {
                    stats[materia.Param] = stats.GetValueOrDefault(materia.Param) + materia.Value;
                    melded.Add(materia.Param);
                }

        foreach (var param in stats.Keys.ToList())
            if ((synced || melded.Contains(param)) && items.StatCap(item, param, synced ? sheet.IlvlSync!.Value : item.Ilvl) is { } cap)
                stats[param] = Math.Min(stats[param], cap);
        return stats;
    }

    /// <summary>The columns xivgear shows for the job, in its order. Empty when the stats cannot be calculated.</summary>
    public IReadOnlyList<StatLine> Lines(GearSheet sheet, GearSet set)
    {
        if (Totals(sheet, set) is not { } total)
            return [];
        var level = Levels[sheet.Level];
        var job = items.Job(sheet.Job)!;
        int Of(uint param) => total.GetValueOrDefault(param);
        // Integer math with floor, because values can be below the base.
        int Scaled(int factor, uint param, int from) => (int)Math.Floor((double)factor * (Of(param) - from) / level.Div);
        static string Percent(int thousandths) => FormattableString.Invariant($"{thousandths / 10.0:0.0}%");
        static string Times(int thousandths) => FormattableString.Invariant($"x{thousandths / 1000.0:0.000}");

        var magic = job.Role is JobRole.Healer or JobRole.Caster;
        var speed = magic ? Param.SpellSpeed : Param.SkillSpeed;
        var haste = Haste(sheet.Job, sheet.Level);
        var gcd = (int)Math.Floor(Math.Floor((1000 - Scaled(130, speed, level.Sub)) * 2.5) * (100 - haste) / 1000) / 100.0;
        var hp = level.Hp * job.HpPercent / 100
                 + (int)Math.Floor((Of(Param.Vitality) - level.Main) * (decimal)(job.Role == JobRole.Tank ? level.TankHp : level.OtherHp));
        var crit = Scaled(200, Param.CriticalHit, level.Sub);

        var lines = new List<StatLine>
        {
            new("GCD", haste > 0 ? $"Recast of a 2.5s skill with the job's {haste}% haste" : "Recast of a 2.5s skill",
                FormattableString.Invariant($"{gcd:0.00}"), ""),
            new("WD", "Weapon damage", $"{Of(magic ? Param.MagicalDamage : Param.PhysicalDamage)}", ""),
            new("HP", "Hit points", $"{hp}", ""),
            job.MainStat switch
            {
                Param.Strength => new("STR", "Strength", $"{Of(job.MainStat)}", ""),
                Param.Dexterity => new("DEX", "Dexterity", $"{Of(job.MainStat)}", ""),
                Param.Intelligence => new("INT", "Intelligence", $"{Of(job.MainStat)}", ""),
                _ => new("MND", "Mind", $"{Of(job.MainStat)}", ""),
            },
            new("CRT", "Critical hit: chance and damage", $"{Of(Param.CriticalHit)}", $"{Percent(crit + 50)} {Times(crit + 1400)}"),
            new("DHT", "Direct hit: chance", $"{Of(Param.DirectHit)}", Percent(Scaled(550, Param.DirectHit, level.Sub))),
            new("DET", "Determination: damage", $"{Of(Param.Determination)}", Times(1000 + Scaled(140, Param.Determination, level.Main))),
            new(magic ? "SPS" : "SKS", (magic ? "Spell" : "Skill") + " speed: damage over time", $"{Of(speed)}", Times(1000 + Scaled(130, speed, level.Sub))),
        };
        if (job.Role == JobRole.Healer)
            lines.Add(new("PIE", "Piety: MP per tick", $"{Of(Param.Piety)}", $"{200 + Scaled(150, Param.Piety, level.Main)} MP"));
        if (job.Role == JobRole.Tank)
            lines.Add(new("TNC", "Tenacity: damage", $"{Of(Param.Tenacity)}", Times(1000 + Scaled(112, Param.Tenacity, level.Sub))));
        return lines;
    }

    /// <summary>Haste the job has all the time or keeps up, as xivgear counts it.</summary>
    private static int Haste(string job, int level) => job switch
    {
        "MNK" => level >= 76 ? 20 : 15,
        "NIN" or "VPR" => 15,
        "SAM" => level >= 78 ? 13 : 10,
        _ => 0,
    };
}
