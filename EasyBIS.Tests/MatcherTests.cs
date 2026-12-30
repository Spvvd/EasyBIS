using EasyBIS.Core;
using Xunit;

namespace EasyBIS.Tests;

public class MatcherTests
{
    private const uint Ring = 1, OtherRing = 2, Hq = 3, Food = 4, Dh = 100, Crit = 101;

    private sealed class Fake : IItemSource
    {
        private static ItemInfo Item(uint id, bool hq = false, bool unique = false)
            => new(id, "i" + id, 630, 90, 12, hq, unique, false, 0, new Dictionary<uint, int>());

        public ItemInfo? Get(uint id) => id switch { Ring => Item(id, unique: true), Hq or Food => Item(id, true), _ => Item(id) };
        public IReadOnlyList<ItemInfo> GearFor(string job) => [];
        public int? StatCap(ItemInfo item, uint baseParam, int ilvl) => null;
    }

    private static WantedItem Want(GearSlot slot, uint id, params uint[] melds) => new(slot, id, melds, new Dictionary<string, int>());

    private static OwnedItem Own(uint id, Place place = Place.Bags, bool hq = false, int count = 1, params uint[] melds)
        => new(id, hq, count, melds, place, place.ToString());

    private static SetResult Run(WantedItem[] wanted, params OwnedItem[] owned)
    {
        var set = new GearSet("s", "", Food, wanted);
        return new Matcher(new Fake()).Evaluate(new GearSheet("s", "SGE", 90, null, [set]), set, owned);
    }

    [Fact]
    public void MissingItemStillNeedsAllItsMateria()
    {
        var r = Run([Want(GearSlot.Neck, 9, Dh, Dh)], Own(Dh, count: 1));
        Assert.Equal(SlotStatus.Missing, r.Slots[0].Status);
        Assert.Equal(new MateriaNeed(Dh, 2, 1), Assert.Single(r.Materia));
    }

    [Fact]
    public void ReportsMissingAndWrongMelds()
    {
        var r = Run([Want(GearSlot.Neck, 9, Dh, Crit)], Own(9, Place.Equipped, melds: [Dh, Dh])).Slots[0];
        Assert.Equal(SlotStatus.NeedsMelds, r.Status);
        Assert.Equal([Crit], r.MissingMateria);
        Assert.Equal([Dh], r.WrongMateria);
    }

    [Fact]
    public void PrefersTheMeldedCopyOverTheEquippedOne()
    {
        var r = Run([Want(GearSlot.Neck, 9, Dh)], Own(9, Place.Equipped), Own(9, Place.Retainer, melds: [Dh])).Slots[0];
        Assert.Equal((SlotStatus.Owned, Place.Retainer), (r.Status, r.Item!.Place));
    }

    [Fact]
    public void OneRingCannotFillBothSlots()
    {
        var r = Run([Want(GearSlot.RingLeft, OtherRing), Want(GearSlot.RingRight, OtherRing)], Own(OtherRing));
        Assert.Equal(1, r.Ready);
        Assert.Equal(2, Run([Want(GearSlot.RingLeft, OtherRing), Want(GearSlot.RingRight, OtherRing)], Own(OtherRing), Own(OtherRing)).Ready);
    }

    [Fact]
    public void NormalQualityDoesNotCountForHqItems()
    {
        Assert.Equal(0, Run([Want(GearSlot.Head, Hq)], Own(Hq)).Ready);
        var r = Run([Want(GearSlot.Head, Hq)], Own(Hq, hq: true), Own(Food, count: 5), Own(Food, hq: true, count: 3));
        Assert.Equal((1, 3), (r.Ready, r.FoodInStock));
    }
}

public class EquippedIndexTests
{
    private static SlotResult Slot(GearSlot slot, int equippedAt = -2)
        => new(new WantedItem(slot, 1, [], new Dictionary<string, int>()), equippedAt >= 0 ? SlotStatus.Equipped : SlotStatus.Missing,
            equippedAt >= 0 ? new OwnedItem(1, false, 1, [], Place.Equipped, "", equippedAt) : null, [], [], []);

    private static IReadOnlyDictionary<int, SlotResult> Map(params SlotResult[] slots) => new SetResult(slots, [], 0).ByEquippedIndex();

    [Fact]
    public void SkipsTheRemovedBeltSlot()
    {
        var map = Map(Enum.GetValues<GearSlot>().Select(s => Slot(s)).ToArray());
        Assert.Equal([0, 1, 2, 3, 4, 6, 7, 8, 9, 10, 11, 12], map.Keys.Order());
        Assert.Equal(GearSlot.Legs, map[6].Wanted.Slot);
        Assert.Equal(GearSlot.Wrist, map[10].Wanted.Slot);
    }

    [Theory]
    [InlineData(11, 12)]
    [InlineData(12, 11)]
    public void WornRingKeepsItsFinger(int worn, int free)
    {
        var map = Map(Slot(GearSlot.RingLeft), Slot(GearSlot.RingRight, worn));
        Assert.Equal(SlotStatus.Equipped, map[worn].Status);
        Assert.Equal(SlotStatus.Missing, map[free].Status);
    }
}

public class ToEquipTests
{
    [Fact]
    public void ListsOnlyItemsInBagsAndArmoury()
    {
        SlotResult Slot(GearSlot slot, Place place, int at) => new(new WantedItem(slot, 1, [], new Dictionary<string, int>()), SlotStatus.Owned,
            new OwnedItem(1, false, 1, [], place, "", Container: 3200, ContainerSlot: at), [], [], []);
        var missing = new SlotResult(new WantedItem(GearSlot.Neck, 1, [], new Dictionary<string, int>()), SlotStatus.Missing, null, [], [], []);
        var result = new SetResult([Slot(GearSlot.Head, Place.Armoury, 4), Slot(GearSlot.Body, Place.Retainer, -1), Slot(GearSlot.Legs, Place.Equipped, -1), missing], [], 0);
        Assert.Equal(GearSlot.Head, Assert.Single(result.ToEquip()).Value.Wanted.Slot);
        Assert.True(result.ToEquip().ContainsKey((3200, 4)));
    }
}

public class MeldOrderTests
{
    private static SlotResult Slot(uint[] wanted, uint[] melded, uint[] missing, uint[] wrong) => new(
        new WantedItem(GearSlot.Body, 1, wanted, new Dictionary<string, int>()),
        missing.Length > 0 ? SlotStatus.NeedsMelds : SlotStatus.Owned,
        new OwnedItem(1, false, 1, melded, Place.Armoury, "", Container: 3201, ContainerSlot: 2), missing, wrong, []);

    [Fact]
    public void FollowsTheOrderOfTheSheet() => Assert.Equal(12u, Slot([12, 12, 11], [12], [12, 11], []).NextMateria);

    [Fact]
    public void MeldedOutOfOrderTakesWhatIsLeft() => Assert.Equal(12u, Slot([12, 11], [11], [12], []).NextMateria);

    [Fact]
    public void FinishedItemNeedsNothing() => Assert.Equal(0u, Slot([12, 11], [12, 11], [], []).NextMateria);

    [Fact]
    public void WrongMateriaInAFullItemBlocks()
    {
        var slot = Slot([12, 11], [12, 99], [11], [99]);
        Assert.True(slot.IsBlocked);
        Assert.Equal(0u, slot.NextMateria);
        Assert.False(Slot([12, 11], [12], [11], []).IsBlocked);
    }

    [Fact]
    public void ListsCarriedItemsWithMelds()
        => Assert.True(new SetResult([Slot([12], [], [12], [])], [], 0).ToMeld().ContainsKey((3201, 2)));
}
