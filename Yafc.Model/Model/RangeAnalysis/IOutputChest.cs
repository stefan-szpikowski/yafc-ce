namespace Yafc.Model;

/// <summary>
/// A goal that the output chest mode (<see cref="ProductionTable.rangeAnalysisEnabled"/>) treats as an output chest when its amount is positive:
/// a desired product of a sheet (<see cref="ProductionLink"/>) or a goal of a page group (<see cref="GroupGoods"/>).
/// </summary>
public interface IOutputChest {
    IObjectWithQuality<Goods> goods { get; }
    /// <summary>The amount when the chest requests.</summary>
    float amount { get; }
    /// <summary>The amount when the chest is full.</summary>
    float rangeMin { get; }
    /// <summary>The link that balances the goods of the chest in the last built model, or <see langword="null"/> if there is none.</summary>
    IProductionLink? chestLink { get; }
    /// <summary><see langword="false"/> if the player removed the goal.</summary>
    internal bool exists { get; }
}
