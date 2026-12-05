// ===========================================================================================================
// libphext-cs: The Fourth Root - parallel loader internals tests (0.6.7)
// Ported from the tests_par_internals module inside libphext-rs src/phext.rs.
// In Rust those tests live in the same file as the private functions they pin;
// the C# analog reaches the internal ParLoader machinery via
// InternalsVisibleTo("Phext.Tests") in Phext.csproj.
// ===========================================================================================================

using System.Text;
using Xunit;
using Phext;

namespace Phext.Tests;

public class ParInternalsTests
{
    private sealed class Rng
    {
        private ulong _state;
        public Rng(ulong seed) => _state = seed;
        public ulong Next()
        {
            unchecked { _state = _state * 6364136223846793005UL + 1442695040888963407UL; }
            return _state >> 11;
        }
    }

    private static int[] Ones() => new[] { 1, 1, 1, 1, 1, 1, 1, 1, 1 };

    [Fact]
    public void FuseEqualsReplayAndLawOfOnes()
    {
        var rng = new Rng(0x5eed);
        for (int iter = 0; iter < 20000; iter++)
        {
            var baseArr = Ones();
            int bumps = (int)(rng.Next() % 12UL);
            for (int i = 0; i < bumps; i++)
            {
                int d = (int)(rng.Next() % 9UL);
                baseArr[d] += (int)(rng.Next() % 50UL);
            }
            int steps = (int)(rng.Next() % 20UL);
            var local = Ones();
            var replay = (int[])baseArr.Clone();
            var seq = new List<int>();
            for (int s = 0; s < steps; s++)
            {
                int d = (int)(rng.Next() % 9UL);
                seq.Add(d);
                ParLoader.ApplyDimArr(local, d);
                ParLoader.ApplyDimArr(replay, d);
            }
            var fused = ParLoader.FuseArr(baseArr, local);
            Assert.True(replay.SequenceEqual(fused),
                $"base [{string.Join(",", baseArr)}] seq [{string.Join(",", seq)}]: fused [{string.Join(",", fused)}] != replay [{string.Join(",", replay)}]");
            foreach (int component in fused)
            {
                Assert.True(component >= 1, $"Law of Ones violated: [{string.Join(",", fused)}]");
            }
        }
    }

    [Fact]
    public void RegressionResetCounterexample()
    {
        // base (.., 1, 5) at [section, scroll], then a section break:
        // true next is (.., 2, 1); naive offset addition gives (.., 2, 5).
        var baseArr = Ones();
        baseArr[8] = 5;
        var local = Ones();
        ParLoader.ApplyDimArr(local, 7); // section break
        var fused = ParLoader.FuseArr(baseArr, local);
        Assert.Equal(2, fused[7]);
        Assert.Equal(1, fused[8]);
    }

    [Fact]
    public void LeafFramesMatchSequentialOdometer()
    {
        // every leaf's frame equals the coordinate state the sequential walk
        // carries at the leaf's first byte
        var data = new List<byte>();
        for (int lib = 0; lib < 3; lib++)
        {
            if (lib > 0) data.Add((byte)PhextConstants.LIBRARY_BREAK);
            for (int shelf = 0; shelf < 2; shelf++)
            {
                if (shelf > 0) data.Add((byte)PhextConstants.SHELF_BREAK);
                for (int i = 0; i < 30; i++)
                {
                    if (i > 0) data.Add((byte)PhextConstants.SCROLL_BREAK);
                    data.AddRange(Encoding.ASCII.GetBytes($"lib{lib} shelf{shelf} scroll{i}"));
                }
                data.Add((byte)PhextConstants.SECTION_BREAK);
                data.AddRange(Encoding.ASCII.GetBytes("tail"));
            }
        }
        byte[] bytes = data.ToArray();
        foreach (int threshold in new[] { 1, 64, 4096, PhextEngine.DefaultLeafThreshold })
        {
            var leaves = ParLoader.ExpandLeaves(bytes, threshold);
            foreach (var leaf in leaves)
            {
                var expect = Ones();
                for (int i = 0; i < leaf.Start; i++)
                {
                    int? d = ParLoader.DimOfByte(bytes[i]);
                    if (d.HasValue) ParLoader.ApplyDimArr(expect, d.Value);
                }
                Assert.True(expect.SequenceEqual(leaf.Frame),
                    $"threshold {threshold} leaf at {leaf.Start}: frame [{string.Join(",", leaf.Frame)}] != expected [{string.Join(",", expect)}]");
                Assert.True(
                    leaf.Start == 0 || leaf.Start == bytes.Length || ParLoader.DimOfByte(bytes[leaf.Start - 1]).HasValue,
                    $"leaf start {leaf.Start} is not a legal cut");
            }
        }
    }
}
