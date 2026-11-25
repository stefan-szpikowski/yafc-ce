using System;
using Xunit;

namespace Yafc.Model.Tests.Model;

public class ChestStateTests {
    [Fact]
    public void ChestAtItsMaximum_IsTheOnlyRequestingChest() {
        // A chest gets more than its full-load amount only while all other chests are full.
        ChestState state = ChestState.AllRequesting(3).WithAtMax(1);

        Assert.Equal("020", state.key);
        _ = Assert.Throws<ArgumentException>(() => new ChestState([true, true, false], 1));
    }

    [Fact]
    public void AnotherRequestingChest_MovesTheChestAtItsMaximumBackToItsFullLoadAmount() {
        ChestState alone = ChestState.AllFull(3).WithAtMax(1);

        Assert.Equal("110", alone.With(0, true).key);
        Assert.Equal("000", alone.With(1, false).key);
        Assert.Equal("010", alone.WithAtMax(-1).key);
        Assert.Same(alone, alone.With(2, false));
    }
}
