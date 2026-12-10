using System;
using Yafc.I18n;

namespace Yafc.Model;

/// <summary>
/// The settings of a <see cref="PageGroup"/> for one goods: the algorithm and the goal of its <see cref="GroupLink"/>. Goods without settings
/// use <see cref="LinkAlgorithm.Match"/> and no goal. In the output chest mode, a positive goal is an output chest of the group.
/// </summary>
public class GroupGoods(PageGroup group, IObjectWithQuality<Goods> goods) : ModelObject<PageGroup>(group), IOutputChest {
    public IObjectWithQuality<Goods> goods { get; } = goods ?? throw new ArgumentNullException(nameof(goods), LSs.LoadErrorObjectDoesNotExist);
    public LinkAlgorithm algorithm { get; set; }
    /// <summary>
    /// The goal of the group: a positive amount is requested from outside the group, like a desired product, and a negative amount is
    /// imported, like a desired ingredient.
    /// </summary>
    public float amount { get; set; }
    /// <summary>
    /// The smallest amount of the goal in the output chest mode, when its chest is full, like <see cref="ProductionLink.amountMin"/>.
    /// </summary>
    public float? amountMin { get; set; }

    /// <summary>
    /// The smallest amount of the goal in the output chest mode: <see cref="amountMin"/>, limited to the range from 0 to <see cref="amount"/>.
    /// An import (a negative amount) has no range, so this is its <see cref="amount"/>.
    /// </summary>
    public float rangeMin => IOutputChest.RangeMin(amount, amountMin);

    IProductionLink? IOutputChest.chestLink => owner.FindLink(goods, out IProductionLink? link) ? link : null;
    bool IOutputChest.exists => owner.goods.Contains(this);
}
