using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Sadk.Tests.Registry
{
    using Registry = Sadk.Engine.Registry.Registry;

    /// <summary>
    /// <see cref="OmitWhenEmptyAttribute"/> (mods.md §6.5): a field added to a definition leaves the canonical form, and so the
    /// registry checksum, as it was while it is empty, and enters it once it holds something. The two <c>MillDef</c>s differ only
    /// in such a field; the canonical form names a type without its namespace.
    /// </summary>
    public sealed class OmitWhenEmptyTests
    {
        static string Checksum(Def definition)
        {
            var r = new Registry();
            r.DefineKind<Def>("mill", "test");
            r.Define("mill", "m", definition, "test", 1);
            r.Freeze();
            return r.Checksum;
        }

        [Fact]
        public void AnEmptyOptionalFieldLeavesTheChecksumAsItWas()
        {
            After.MillDef WithRule(string distance)
            {
                var d = new After.MillDef { Speed = 3 };
                d.Placement.Rules.Add(new SlotUse("placement.nearWater", ("distance", distance)));
                return d;
            }
            var before = Checksum(new Before.MillDef { Speed = 3 });
            Assert.Equal(before, Checksum(new After.MillDef { Speed = 3 }));
            Assert.NotEqual(before, Checksum(WithRule("6")));
            Assert.Equal(Checksum(WithRule("6")), Checksum(WithRule("6")));
            Assert.NotEqual(Checksum(WithRule("6")), Checksum(WithRule("7")));
        }

        [Fact]
        public void TheBaseBuildingsCanonicalFormHasNoPlacementWhileItHasNoRules()
        {
            BuildingDef Ruled(bool cleared)
            {
                var d = new BuildingDef { Size = 7 };
                d.Placement.Rules.Add(new SlotUse("placement.nearWater", ("distance", "6")));
                if (cleared) d.Placement.Rules.Clear();
                return d;
            }
            var plain = Checksum(new BuildingDef { Size = 7 });
            Assert.NotEqual(plain, Checksum(Ruled(cleared: false)));
            Assert.Equal(plain, Checksum(Ruled(cleared: true)));
        }
    }
}

namespace Sadk.Tests.Registry.Before
{
    public class MillDef : Def
    {
        int speed;

        public int Speed { get => speed; set => Set(ref speed, value); }
    }
}

namespace Sadk.Tests.Registry.After
{
    public class MillDef : Def
    {
        int speed;

        public int Speed { get => speed; set => Set(ref speed, value); }

        [OmitWhenEmpty]
        public PlacementSection Placement { get; } = new();
    }
}
