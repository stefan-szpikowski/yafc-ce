using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

/// <summary>
/// Shows why a deadlocked scenario of the range analysis cannot be balanced, as a tree from one link (<see cref="DeadlockExplanation"/>):
/// each good has no outlet or no source; under it, the recipes that could help it and the goods that stop each of them. The root and the goods
/// right under it are expanded at first; a chain of goods with one recipe and one reason each is shown on one line.
/// </summary>
public class DeadlockExplanationScreen : PseudoScreen {
    /// <summary>The goods down to this depth are expanded at first (0 is the root).</summary>
    private const int ExpandedDepth = 1;
    /// <summary>At most this many goods of a chain are shown on one line.</summary>
    private const int ChainGoodsPerLine = 4;
    private const float IndentStep = 1.5f;

    private readonly DeadlockExplanation? explanation;
    private readonly ScrollArea scrollArea;
    /// <summary>The nodes whose expansion was switched by the player (the others are expanded down to <see cref="ExpandedDepth"/>).</summary>
    private readonly HashSet<string> toggled = [];
    /// <summary>The sections that show all their recipes.</summary>
    private readonly HashSet<string> showAll = [];

    private DeadlockExplanationScreen(DeadlockExplanation? explanation) : base(50f) {
        this.explanation = explanation;
        scrollArea = new ScrollArea(35f, BuildTree);
    }

    /// <summary>Shows the explanation of <paramref name="scenario"/>, from <paramref name="root"/> or from the default link of the scenario.</summary>
    public static void Show(RangeAnalysis analysis, ChestScenario scenario, IProductionLink? root = null)
        => MainScreen.Instance.ShowPseudoScreen(new DeadlockExplanationScreen(analysis.Explain(scenario, root)));

    public override void Build(ImGui gui) {
        BuildHeader(gui, LSs.DeadlockExplanationTitle);

        if (explanation == null) {
            gui.BuildText(LSs.DeadlockExplanationNotPossible, TextBlockDisplayStyle.WrappedText);
        }
        else {
            ExplainedGood root = explanation.root;
            string amount = Amount(root, System.Math.Abs(explanation.rootImbalance));
            gui.BuildText((explanation.rootImbalance >= 0 ? LSs.DeadlockExplanationRootSurplus : LSs.DeadlockExplanationRootShortage).L(Name(root), amount),
                new TextBlockDisplayStyle(Font.subheader, true));
            gui.BuildText(LSs.DeadlockExplanationIntro, TextBlockDisplayStyle.WrappedText);
            scrollArea.Build(gui);
        }

        if (gui.BuildButton(LSs.Done)) {
            Close();
        }
    }

    private void BuildTree(ImGui gui) {
        if (explanation != null) {
            BuildGood(gui, explanation.root, null, "", 0, 0f, []);
        }
    }

    private static string Name(ExplainedGood good) => good.link?.goods.target.locName ?? good.name;

    private static string Amount(ExplainedGood good, double perSecond)
        => DataUtils.FormatAmount((float)perSecond, good.link?.goods.target.flowUnitOfMeasure ?? UnitOfMeasure.PerSecond);

    private static string Id(object node) => RuntimeHelpers.GetHashCode(node).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Returns the only recipe and the only reason of a good that is a link of a chain, or <see langword="null"/>.</summary>
    private static (ExplainedRecipe recipe, ExplainedGood next)? ChainLink(ExplainedGood good, ExplainedRecipe? via, HashSet<ExplainedGood> ancestors) {
        if (ancestors.Contains(good) || good.chestFull != null) {
            return null;
        }

        var sections = good.Sections().Where(s => s.recipes.Any(r => r != via)).ToList();

        if (sections.Count != 1 || sections[0].recipes.Count(r => r != via) != 1) {
            return null;
        }

        ExplainedRecipe recipe = sections[0].recipes.First(r => r != via);
        List<ExplainedBlocker> blockers = recipe.MainBlockers();

        return recipe.state == ExplainedRecipeState.AtFixedLimit || blockers.Count != 1 ? null : (recipe, blockers[0].good);
    }

    /// <param name="level">The level of the good in the tree: 0 for the root, 1 for the goods that stop its recipes, …</param>
    private void BuildGood(ImGui gui, ExplainedGood good, ExplainedRecipe? via, string key, int level, float indent, HashSet<ExplainedGood> ancestors) {
        // A chain: goods with one recipe and one reason each, on one line (a few per line).
        List<(ExplainedGood good, ExplainedRecipe recipe)> chain = [];

        while (level > 0 && chain.Count < 20 && ChainLink(good, via, ancestors) is { } link) {
            chain.Add((good, link.recipe));
            _ = ancestors.Add(good);
            via = link.recipe;
            good = link.next;
        }

        for (int start = 0; start < chain.Count; start += ChainGoodsPerLine) {
            using (gui.EnterRow()) {
                gui.AllocateRect(indent + IndentStep, 0f);

                foreach (var (chainGood, chainRecipe) in chain.Skip(start).Take(ChainGoodsPerLine)) {
                    _ = gui.BuildFactorioObjectButtonWithText(chainGood.link?.goods);
                    gui.BuildIcon(Icon.ArrowRight, 1f, SchemeColor.BackgroundTextFaint);
                    _ = gui.BuildFactorioObjectButton(chainRecipe.row?.RecipeRow?.recipe, ButtonDisplayStyle.Default);
                    gui.BuildIcon(Icon.ArrowRight, 1f, SchemeColor.BackgroundTextFaint);
                }
            }
        }

        foreach (var (chainGood, _) in chain) {
            _ = ancestors.Remove(chainGood);
        }

        string nodeKey = key + "/" + Id(good);
        bool loop = ancestors.Contains(good);
        bool expandable = !loop && good.Sections().Any(s => s.recipes.Any(r => r != via));
        bool expanded = expandable && ((level <= ExpandedDepth) != toggled.Contains(nodeKey));

        using (gui.EnterRow()) {
            gui.AllocateRect(indent, 0f);

            if (expandable) {
                if (gui.BuildButton(expanded ? Icon.ChevronDown : Icon.ChevronRight)) {
                    if (!toggled.Add(nodeKey)) {
                        _ = toggled.Remove(nodeKey);
                    }

                    scrollArea.RebuildContents();
                }
            }
            else {
                gui.AllocateRect(1.5f, 0f);
            }

            _ = gui.BuildFactorioObjectButtonWithText(good.link?.goods, Describe(good, loop));
        }

        if (!expanded) {
            return;
        }

        _ = ancestors.Add(good);

        foreach (ExplanationSection section in good.Sections()) {
            BuildSection(gui, good, section, via, nodeKey, level, indent, ancestors);
        }

        _ = ancestors.Remove(good);
    }

    private static string Describe(ExplainedGood good, bool loop) {
        List<string> parts = [good.kind == ExplainedGoodKind.NoOutlet ? LSs.DeadlockExplanationNoOutlet : LSs.DeadlockExplanationNoSource];
        double flow = System.Math.Max(good.production, good.consumption);

        if (flow > 0) {
            parts.Add(LSs.DeadlockExplanationFlow.L(Amount(good, flow)));
        }

        if (good.chestFull == true) {
            parts.Add(LSs.DeadlockExplanationChestFull);
        }
        else if (good.chestFull == false) {
            parts.Add(LSs.DeadlockExplanationChestRequests.L(Amount(good, good.chestAmount ?? 0)));
        }

        if (loop) {
            parts.Add(LSs.DeadlockExplanationExplainedAbove);
        }

        return string.Join(LSs.ListSeparator, parts);
    }

    private void BuildSection(ImGui gui, ExplainedGood good, ExplanationSection section, ExplainedRecipe? via, string key, int level,
        float goodIndent, HashSet<ExplainedGood> ancestors) {

        float indent = goodIndent + IndentStep;
        string sectionKey = key + "/" + section.question;
        List<ExplainedRecipe> others = [.. section.recipes.Where(r => r != via)];

        if (others.Count == 0) {
            // A chest explains itself; the recipe through which the reader came is in the line above.
            if (good.chestFull == null && !section.recipes.Contains(via!)) {
                using (gui.EnterRow()) {
                    gui.AllocateRect(indent, 0f);
                    gui.BuildText(section.question is ExplanationQuestion.NotUsedMore or ExplanationQuestion.NotUsedLess
                        ? LSs.DeadlockExplanationNoOtherRecipeUses : LSs.DeadlockExplanationNoOtherRecipeMakes, TextBlockDisplayStyle.HintText);
                }
            }

            return;
        }

        List<ExplainedRecipe> shown = showAll.Contains(sectionKey) ? others : section.MainRecipes(via);

        using (gui.EnterRow()) {
            gui.AllocateRect(indent, 0f);
            gui.BuildText(section.question switch {
                ExplanationQuestion.NotMadeLess => LSs.DeadlockExplanationNotMadeLess,
                ExplanationQuestion.NotUsedMore => LSs.DeadlockExplanationNotUsedMore,
                ExplanationQuestion.NotMadeMore => LSs.DeadlockExplanationNotMadeMore,
                _ => LSs.DeadlockExplanationNotUsedLess,
            }, Font.subheader);
        }

        foreach (ExplainedRecipe recipe in shown) {
            BuildRecipe(gui, good, recipe, sectionKey, level, indent + IndentStep, ancestors);
        }

        if (shown.Count < others.Count) {
            using (gui.EnterRow()) {
                gui.AllocateRect(indent + IndentStep, 0f);

                if (gui.BuildLink(LSs.DeadlockExplanationShowMore.L(others.Count - shown.Count))) {
                    _ = showAll.Add(sectionKey);
                    scrollArea.RebuildContents();
                }
            }
        }
    }

    private void BuildRecipe(ImGui gui, ExplainedGood good, ExplainedRecipe recipe, string key, int level, float indent,
        HashSet<ExplainedGood> ancestors) {

        string state = recipe.state switch {
            ExplainedRecipeState.Idle => LSs.DeadlockExplanationIdle,
            ExplainedRecipeState.AtFixedLimit => LSs.DeadlockExplanationAtLimit,
            _ => (recipe.amountOfGood > 0 ? LSs.DeadlockExplanationMakes : LSs.DeadlockExplanationUses).L(Amount(good, recipe.flow)),
        };

        using (gui.EnterRow()) {
            gui.AllocateRect(indent, 0f);
            _ = gui.BuildFactorioObjectButtonWithText(recipe.row?.RecipeRow?.recipe, state);
        }

        // What stops the recipe, grouped by what it would do with the other goods.
        foreach (var group in recipe.blockers.GroupBy(b => b.effect)) {
            using (gui.EnterRow()) {
                gui.AllocateRect(indent + IndentStep, 0f);
                gui.BuildText(group.Key switch {
                    ExplainedEffect.MakesMore => LSs.DeadlockExplanationWouldMakeMore,
                    ExplainedEffect.NeedsMore => LSs.DeadlockExplanationWouldNeedMore,
                    ExplainedEffect.MakesLess => LSs.DeadlockExplanationWouldMakeLess,
                    _ => LSs.DeadlockExplanationWouldUseLess,
                }, TextBlockDisplayStyle.HintText);

                foreach (ExplainedBlocker blocker in group.Take(6)) {
                    _ = gui.BuildFactorioObjectButton(blocker.good.link?.goods, ButtonDisplayStyle.Default);
                }
            }
        }

        string recipeKey = key + "/" + Id(recipe);

        foreach (ExplainedBlocker blocker in recipe.MainBlockers()) {
            BuildGood(gui, blocker.good, recipe, recipeKey, level + 1, indent + IndentStep, ancestors);
        }
    }
}
