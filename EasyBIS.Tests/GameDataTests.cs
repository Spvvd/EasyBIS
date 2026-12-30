using EasyBIS.Core;
using EasyBIS.Game;
using Lumina.Data;
using Xunit;
using Xunit.Abstractions;

namespace EasyBIS.Tests;

/// <summary>Runs against the installed game. Set FFXIV_SQPACK when it lives elsewhere.</summary>
public sealed class GameFixture
{
    public static readonly string Path = Environment.GetEnvironmentVariable("FFXIV_SQPACK")
        ?? "/mnt/nvme/SteamLibrary/steamapps/common/FINAL FANTASY XIV Online/game/sqpack";

    public GameItems Items { get; } = new(new Lumina.GameData(Path).Excel, Language.English);
}

[Trait("Category", "Game")]
public class GameDataTests(GameFixture game, ITestOutputHelper output) : IClassFixture<GameFixture>
{
    private static GearSheet Load(string name) => SheetParser.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sheets", name)));

    [Theory]
    [InlineData("sge-top-7.55.json")]
    [InlineData("sch-top-7.55.json")]
    public void EverySheetItemExistsAndCompletesTheSet(string file)
    {
        var sheet = Load(file);
        foreach (var set in sheet.Sets)
        {
            var owned = set.Items.Select(i => new OwnedItem(i.ItemId, true, 1, i.Materia, Place.Armoury, "a")).ToList();
            var full = new Matcher(game.Items).Evaluate(sheet, set, owned);
            Assert.Equal(set.Items.Count, full.Ready);
            var none = new Matcher(game.Items).Evaluate(sheet, set, []);
            Assert.All(none.Slots, s => Assert.Equal(SlotStatus.Missing, s.Status));
            foreach (var s in none.Slots)
                output.WriteLine($"{set.Name} {s.Wanted.Slot}: {game.Items.Get(s.Wanted.ItemId)!.Name} | {string.Join(", ", s.Alternatives.Select(a => a.Name))}");
            Assert.All(none.Materia, m => Assert.Contains("Materia X", game.Items.Get(m.ItemId)!.Name));
            Assert.Equal("Popoto Potage", game.Items.Get(set.FoodId)!.Name);
        }
    }

    [Theory]
    [InlineData(50879u, new uint[] { 49398 })]                                    // Crit/SpS body
    [InlineData(49641u, new uint[] { 49564, 50953, 46613 })]                      // Crit/Det earrings
    [InlineData(49656u, new uint[] { 49579, 51185, 49324, 46705 })]               // Crit/Det ring
    [InlineData(49709u, new uint[] { 51915, 51920, 51925, 51930, 46681 })]        // Crit/Det boots
    [InlineData(39937u, new uint[] { 40949 })]                                    // Manderville relic
    [InlineData(51018u, new uint[] { })]                                          // Occultum relic
    [InlineData(40792u, new uint[] { })]                                          // melded i635 gloves are not synced
    public void AlternativesMatchTheIndependentCalculation(uint item, uint[] expected)
    {
        var found = new SyncEquivalence(game.Items).Alternatives(item, Load("sge-top-7.55.json")).Select(a => a.Id);
        Assert.Equal(expected.Order(), found.Order());
    }

    // Expected values come from a separate Python model on xivgear's own item data.
    [Theory]
    [InlineData("sge-top-7.55.json", 0, 3142, 2573, 616, 1939, 1011, 390, "2.39")]
    [InlineData("sge-top-7.55.json", 1, 3142, 2573, 580, 2251, 708, 390, "2.44")]
    [InlineData("sge-top-7.55.json", 2, 3142, 2573, 580, 1939, 1011, 390, "2.39")]
    [InlineData("sge-top-7.55.json", 3, 3142, 2573, 580, 2000, 944, 390, "2.40")]
    [InlineData("sge-top-7.55.json", 4, 3142, 2573, 544, 2251, 708, 390, "2.44")]
    [InlineData("sch-top-7.55.json", 0, 3139, 2573, 472, 1761, 1297, 390, "2.34")]
    [InlineData("sch-top-7.55.json", 1, 3139, 2573, 544, 1627, 1359, 390, "2.33")]
    [InlineData("sch-top-7.55.json", 2, 3139, 2573, 580, 2000, 944, 390, "2.40")]
    [InlineData("sch-top-7.55.json", 3, 3139, 2573, 580, 1939, 1011, 390, "2.39")]
    public void StatsMatchTheIndependentCalculation(string file, int index, int mind, int crit, int directHit, int det, int speed, int piety, string gcd)
    {
        var sheet = Load(file);
        var stats = new SetStats(game.Items);
        var total = stats.Totals(sheet, sheet.Sets[index])!;
        output.WriteLine(string.Join(", ", stats.Lines(sheet, sheet.Sets[index]).Select(l => $"{l.Label} {l.Value} {l.Effect}")));
        Assert.Equal((mind, crit, directHit, det, speed, piety), (total[Param.Mind], total[Param.CriticalHit], total[Param.DirectHit],
            total[Param.Determination], total[Param.SpellSpeed], total[Param.Piety]));
        Assert.Equal(126, total[Param.MagicalDamage]);
        Assert.Equal(gcd, stats.Lines(sheet, sheet.Sets[index])[0].Value);
    }

    [Theory]
    [InlineData("PLD", JobRole.Tank, Param.Strength)]
    [InlineData("DRG", JobRole.Melee, Param.Strength)]
    [InlineData("NIN", JobRole.Melee, Param.Dexterity)]
    [InlineData("VPR", JobRole.Melee, Param.Dexterity)]
    [InlineData("BRD", JobRole.Ranged, Param.Dexterity)]
    [InlineData("BLM", JobRole.Caster, Param.Intelligence)]
    [InlineData("PCT", JobRole.Caster, Param.Intelligence)]
    [InlineData("SGE", JobRole.Healer, Param.Mind)]
    public void JobsHaveTheRightMainStat(string job, JobRole role, uint main)
    {
        var info = game.Items.Job(job)!;
        output.WriteLine(info.ToString());
        Assert.Equal((role, main), (info.Role, info.MainStat));
    }

    [Fact]
    public void CraftersHaveNoCombatStats() => Assert.Null(game.Items.Job("CUL"));

    [Fact]
    public void MateriaAndJobsResolve()
    {
        Assert.Equal("Savage Aim Materia X", game.Items.Get(33932)!.Name);
        Assert.Equal(("SCH", "SGE"), (game.Items.JobCode(28), game.Items.JobCode(40)));
        var rows = Enumerable.Range(1, 60).SelectMany(r => Enumerable.Range(0, 16).Select(g => game.Items.MateriaItem((uint)r, (byte)g)));
        Assert.Contains(33932u, rows);
        Assert.True(game.Items.Get(39931)!.IsCustomRelic);
        Assert.False(game.Items.Get(49599)!.IsCustomRelic);
    }
}
