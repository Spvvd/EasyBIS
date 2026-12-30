using EasyBIS.Core;
using Xunit;

namespace EasyBIS.Tests;

public class SheetParserTests
{
    [Fact]
    public void ReadsSheetAndSkipsSeparators()
    {
        var sheet = SheetParser.Parse("""
            {"name":"S","job":"SGE","level":90,"ilvlSync":635,"sets":[
              {"name":"Header","items":{},"isSeparator":true},
              {"name":"A","food":7,"items":{
                "Weapon":{"id":1,"materia":[],"relicStats":{"crit":293,"piety":0}},
                "Hand":{"id":2,"materia":[{"id":10},{"id":-1}]}}}]}
            """);
        var set = Assert.Single(sheet.Sets);
        Assert.Equal((635, 7u, 2), (sheet.IlvlSync, set.FoodId, set.Items.Count));
        Assert.Equal([10u], set.Items[1].Materia);
        Assert.Equal("crit", Assert.Single(set.Items[0].RelicStats).Key);
    }

    [Fact]
    public void ReadsSingleSetWithoutSync()
    {
        var sheet = SheetParser.Parse("""{"name":"Solo","job":"SCH","level":100,"items":{"Head":{"id":5}}}""");
        Assert.Null(sheet.IlvlSync);
        Assert.Equal("Solo", Assert.Single(sheet.Sets).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"sets":[]}""")]
    [InlineData("""{"sets":[{"items":{"Head":{"id":5}}}]}""")]
    public void RejectsOtherInput(string text) => Assert.Throws<FormatException>(() => SheetParser.Parse(text));
}
