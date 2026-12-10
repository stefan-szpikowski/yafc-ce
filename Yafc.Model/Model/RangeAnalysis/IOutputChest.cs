using System;

namespace Yafc.Model;

/// <summary>
/// A goal that the output chest mode (<see cref="ProductionTable.rangeAnalysisEnabled"/>) treats as an output chest when its amount is positive:
/// a desired product of a sheet (<see cref="ProductionLink"/>) or a goal of a page group (<see cref="GroupGoods"/>).
/// </summary>
public interface IOutputChest {
    IObjectWithQuality<Goods> goods { get; }
    /// <summary>The amount when the chest requests.</summary>
    float amount { get; set; }
    /// <summary>The amount when the chest is full, as the player set it; see <see cref="rangeMin"/>.</summary>
    float? amountMin { get; set; }
    /// <summary>The amount when the chest is full: <see cref="amountMin"/>, limited to the range from 0 to <see cref="amount"/>.</summary>
    float rangeMin { get; }
    /// <summary>The link that balances the goods of the chest in the last built model, or <see langword="null"/> if there is none.</summary>
    IProductionLink? chestLink { get; }
    /// <summary><see langword="false"/> if the player removed the goal.</summary>
    internal bool exists { get; }

    /// <summary>
    /// Returns the <see cref="rangeMin"/> of a goal with <paramref name="amount"/> and <paramref name="amountMin"/>. An input (a negative amount)
    /// has no range, so this is its amount.
    /// </summary>
    internal static float RangeMin(float amount, float? amountMin) => amount <= 0 ? amount : Math.Clamp(amountMin ?? 0, 0, amount);
}
