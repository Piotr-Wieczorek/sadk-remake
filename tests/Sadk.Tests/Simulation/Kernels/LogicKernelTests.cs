using System.Numerics;
using Core.Game.Logic;
using Sadk.Engine.Simulation;
using static Sadk.Tests.Simulation.Kernels.KernelContent;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// The logic primitives: the signed good order, <c>Stock</c> with its separate total, the ticker, the x87 rounding.
/// </summary>
public class LogicKernelTests
{
    readonly KernelContent c = new();

    [Fact]
    public void StockIteratesInSignedGoodIdOrderSoPlankComesBeforeStone()
    {
        var s = new Stock();
        s.AddOne(c.Stone);      // 0x55e952d3
        s.AddOne(c.Corn);       // 0x17626a03
        s.AddOne(c.Plank);      // 0xc5c945a3: negative as a signed int
        s.AddOne(c.FoodScots);  // 0xff351463
        s.AddOne(c.Mutton);     // 0x00001234
        Assert.Equal(new[] { c.Plank, c.FoodScots, c.Mutton, c.Corn, c.Stone }, s.Entries.Select(e => e.Key));
        Assert.True(GoodOrder.Instance.Compare(c.Plank, c.Stone) < 0);
    }

    [Fact]
    public void UnitOperationsKeepTheTotalAndEraseEmptyEntries()
    {
        var s = new Stock();
        s.AddEntry(c.Plank, 3);
        s.AddEntry(c.Stone, 0);
        Assert.Equal(1, s.EntryCount);
        Assert.Equal(3, s.TotalUnits);
        Assert.True(s.RemoveEntry(c.Plank, 3));
        Assert.Equal(0, s.EntryCount);
        Assert.Equal(0, s.TotalUnits);
        Assert.False(s.RemoveOne(c.Plank));
        Assert.False(s.RemoveEntry(c.Stone, 1));       // absent: false

        s.AddEntry(c.Plank, 1);
        Assert.False(s.RemoveEntry(c.Plank, 2));       // partial removal is not rolled back
        Assert.Equal(0, s.GetCount(c.Plank));
        Assert.Equal(0, s.TotalUnits);
    }

    [Fact]
    public void RemoveListNeedsAllOfItAndExchangeIgnoresAFailedCostRemoval()
    {
        var s = new Stock();
        s.AddEntry(c.Flour, 1);
        var bread = Def(c.Bread).Costs;                // flour 1, corn 1
        Assert.False(s.HasAll(bread));
        Assert.True(s.HasAny(bread));
        Assert.False(s.RemoveList(bread));
        Assert.Equal(1, s.GetCount(c.Flour));
        Assert.False(s.RemoveList(Array.Empty<Sadk.Engine.Content.GoodAmount>()));

        s.ExchangeCostForGood(c.Bread, bread);          // the cost is missing: removed nothing, still adds one
        Assert.Equal(1, s.GetCount(c.Bread));
        Assert.Equal(1, s.GetCount(c.Flour));
        s.AddOne(c.Corn);
        s.ExchangeCostForGood(c.Bread, bread);
        Assert.Equal(2, s.GetCount(c.Bread));
        Assert.Equal(0, s.GetCount(c.Flour));
        Assert.Equal(2, s.TotalUnits);
    }

    [Fact]
    public void ClampAndHalvingKeepTheTotalEqualToTheEntriesAsALoadRebuildsIt()
    {
        // village-buildings.md §3.19: the upgraded tower holds plank 3 and stoneBav 5 (8 units, every delivery credited twice); the
        // clamp to 4 leaves plank 3 / stoneBav 4 and the total 7, which a load rebuilds too (the original keeps 8 until a load)
        var input = new Stock();
        input.AddEntry(c.Plank, 3);
        input.AddEntry(c.StoneBav, 5);
        input.ClampEntriesTo(4);
        Assert.Equal(3, input.GetCount(c.Plank));
        Assert.Equal(4, input.GetCount(c.StoneBav));
        Assert.Equal(7, input.TotalUnits);
        AssertLoadsTheSame(input);

        // logic.pl_halfResources S 005b0d90: 3 → 1, 4 → 2, and an entry of 1 goes (the original keeps it at 0 until a load)
        input.AddEntry(c.Corn, 1);
        input.HalveEntries();
        Assert.Equal(new[] { (c.Plank, 1), (c.StoneBav, 2) }, input.Entries.Select(e => (e.Key, e.Value)));
        Assert.Equal(3, input.TotalUnits);
        AssertLoadsTheSame(input);

        static void AssertLoadsTheSame(Stock s)
        {
            var loaded = new Stock();
            loaded.Load(false, s.Entries.ToArray());
            Assert.Equal(s.TotalUnits, loaded.TotalUnits);
            Assert.Equal(s.Entries, loaded.Entries);
        }
    }

    [Fact]
    public void LoadAddsToTheStockUnlessItsLoadFlagIsSet()
    {
        var s = new Stock();
        s.AddOne(c.Corn);
        s.Load(true, new[] { KeyValuePair.Create(c.Corn, 2) });
        Assert.Equal(3, s.GetCount(c.Corn));
        Assert.True(s.LoadFlag);
        s.Load(false, new[] { KeyValuePair.Create(c.Corn, 2) });
        Assert.Equal(2, s.GetCount(c.Corn));
        Assert.Equal(2, s.TotalUnits);
    }

    [Fact]
    public void MoveAllAndTransfersMoveUnitsBetweenStocks()
    {
        var a = new Stock();
        var b = new Stock();
        a.AddEntry(c.Corn, 2);
        a.AddEntry(c.Plank, 1);
        Assert.Equal(1, a.TransferEntry(b, c.Plank, 5));
        a.MoveAllTo(b);
        Assert.Equal(0, a.TotalUnits);
        Assert.Equal(0, a.EntryCount);
        Assert.Equal(3, b.TotalUnits);
        Assert.Equal(new[] { c.Plank, c.Corn }, b.Entries.Select(e => e.Key));
    }

    [Fact]
    public void TickerFiresOnEveryPeriodPlusOneCall()
    {
        var t = new Ticker(100);
        var fired = new List<int>();
        for (int call = 1; call <= 303; call++)
            if (t.Tick()) fired.Add(call);
        Assert.Equal(new[] { 101, 202, 303 }, fired);

        var zero = new Ticker(0);
        Assert.True(zero.Tick());
        Assert.True(zero.Tick());
    }

    [Fact]
    public void StockContentsWriteCountAndEntriesInOrder()
    {
        var a = new Stock();
        a.AddOne(c.Stone);
        a.AddOne(c.Plank);
        var w = new ChecksumWriter();
        w.Record(a, static (s, stock) => stock.SaveContents(s));
        var x = new ChecksumWriter();
        x.UInt32(2);
        x.Int32(unchecked((int)0xc5c945a3));
        x.Int32(1);
        x.Int32(0x55e952d3);
        x.Int32(1);
        Assert.Equal(x.Value, w.Value);
    }

    [Fact]
    public void SubtractDoubleRoundsOnceLikeTheX87At24Bits()
    {
        // the productivity decay: FLD float; FSUB double 0.05; FSTP float
        float v = 1.0f;
        var seen = new List<float>();
        for (int i = 0; i < 25; i++)
        {
            float next = X87Single.SubtractDouble(v, 0.05);
            Assert.Equal(Reference(v, 0.05), next);
            v = next < 0 ? 0 : next;
            seen.Add(v);
        }
        Assert.Equal(0.95f, seen[0]);
        Assert.Equal(0f, seen[^1]);

        var rng = new Random(1234);
        for (int i = 0; i < 200_000; i++)
        {
            float a = (float)(rng.NextDouble() * 4 - 1);
            double b = rng.NextDouble() * (rng.Next(3) == 0 ? 1e-3 : 2);
            Assert.Equal(Reference(a, b), X87Single.SubtractDouble(a, b));
        }
        // a double whose exact difference lies just off a float midpoint: rounding in double first would hit the tie
        float f = 1.0f;
        double justAboveHalfUlp = Math.ScaleB(1, -24) + Math.ScaleB(1, -76);
        Assert.Equal(Reference(f, -justAboveHalfUlp), X87Single.SubtractDouble(f, -justAboveHalfUlp));
        Assert.Equal(MathF.BitIncrement(1.0f), X87Single.SubtractDouble(f, -justAboveHalfUlp));
    }

    /// <summary>
    /// <c>a - b</c> rounded once to 24 significant bits, ties to even, in exact integer arithmetic.
    /// </summary>
    static float Reference(float a, double b)
    {
        var (ma, ea) = Decompose(a);
        var (mb, eb) = Decompose(b);
        int e = Math.Min(ea, eb);
        BigInteger diff = (ma << (ea - e)) - (mb << (eb - e));
        if (diff.IsZero) return 0f;
        int sign = diff.Sign;
        diff = BigInteger.Abs(diff);
        int bits = (int)diff.GetBitLength();
        if (bits > 24)
        {
            int shift = bits - 24;
            var q = diff >> shift;
            var rem = diff - (q << shift);
            var half = BigInteger.One << (shift - 1);
            if (rem > half || (rem == half && !q.IsEven)) q += 1;
            diff = q;
            e += shift;
        }
        return (float)(sign * Math.ScaleB((double)diff, e));
    }

    static (BigInteger Mantissa, int Exponent) Decompose(double x)
    {
        if (x == 0) return (BigInteger.Zero, 0);
        long bits = BitConverter.DoubleToInt64Bits(x);
        bool negative = bits < 0;
        int exponent = (int)((bits >> 52) & 0x7FF);
        long mantissa = bits & 0xFFFFFFFFFFFFFL;
        if (exponent == 0) exponent++;
        else mantissa |= 1L << 52;
        exponent -= 1075;
        var m = new BigInteger(mantissa);
        return (negative ? -m : m, exponent);
    }
}
