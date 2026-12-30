using EasyBIS.Core;
using Xunit;

namespace EasyBIS.Tests;

public class MeldListTests
{
    // The start of a list logged from the game.
    private static readonly MeldListItem[] Gear =
    [
        new("Grand Champion's Ear Cuff of Casting", 2, 2, false),
        new("Bygone Brass Choker of Fending", 0, 2, false),
        new("Augmented Credendum Necklace of Healing", 2, 2, false),
        new("Augmented Credendum Necklace of Casting", 1, 2, false),
    ];

    [Fact]
    public void HiddenGearDoesNotShiftTheRows()
    {
        var map = MeldList.Match(2, Gear, new Dictionary<int, string[]> { [0] = ["780", "Bygone Brass Choker of Fending"], [1] = ["660", "Augmented Credendum Necklac..."] });
        Assert.Equal((1, 3), (map[0], map[1]));
    }

    [Fact]
    public void UnfilteredScrolledList()
        => Assert.Equal(3, MeldList.Match(4, Gear, new Dictionary<int, string[]> { [3] = ["Augmented Credendum Necklac..."] })[3]);

    [Fact]
    public void OneWrongNameMeansNoFrames()
        => Assert.Empty(MeldList.Match(2, Gear, new Dictionary<int, string[]> { [0] = ["Bygone Brass Choker of Fending"], [1] = ["Something else"] }));

    [Fact]
    public void UnknownFilterMeansNoFrames()
        => Assert.Empty(MeldList.Match(3, Gear, new Dictionary<int, string[]> { [0] = ["Bygone Brass Choker of Fending"] }));

    [Theory]
    [InlineData("Dark Horse Champion's Ring \uE03C", "Dark Horse Champion's Ring", true)]
    [InlineData("Dark Horse Champion's Ring", "Dark Horse Champion's Ring of Healing", false)]
    [InlineData("...", "Dark Horse Champion's Ring", false)]
    public void ComparesNames(string text, string name, bool same) => Assert.Equal(same, MeldList.Shows(text, name));
}
