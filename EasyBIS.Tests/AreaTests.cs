using EasyBIS.Core;
using Xunit;

namespace EasyBIS.Tests;

public class AreaTests
{
    private static readonly Area Slot = new(10, 10, 20, 20);

    [Fact]
    public void UncoveredAreaStaysWhole() => Assert.Equal([Slot], Slot.Without([new Area(20, 0, 50, 50)]));

    [Fact]
    public void CoveredAreaIsGone() => Assert.Empty(Slot.Without([new Area(0, 0, 50, 50)]));

    [Fact]
    public void TwoWindowsTogetherCoverIt() => Assert.Empty(Slot.Without([new Area(0, 0, 15, 50), new Area(15, 0, 50, 50)]));

    [Fact]
    public void PartlyCoveredAreaIsCutAtTheWindowEdge() => Assert.Equal([new Area(10, 10, 14, 20)], Slot.Without([new Area(14, 0, 50, 50)]));

    [Fact]
    public void HoleInTheMiddleLeavesTheRest()
        => Assert.Equal(100 - 16, Slot.Without([new Area(13, 13, 17, 17)]).Sum(a => (a.Right - a.Left) * (a.Bottom - a.Top)));

    // Values logged from the game: the focused window has the lower order, tooltips are on layer 5.
    [Theory]
    [InlineData(4, 137, 4, 143, true)]
    [InlineData(4, 143, 4, 140, false)]
    [InlineData(4, 143, 4, 143, false)]
    [InlineData(5, 200, 4, 137, true)]
    [InlineData(4, 137, 5, 200, false)]
    public void FrontWindow(uint layer, int order, uint ofLayer, int ofOrder, bool front)
        => Assert.Equal(front, WindowOrder.IsInFront(layer, (ushort)order, ofLayer, (ushort)ofOrder));
}
