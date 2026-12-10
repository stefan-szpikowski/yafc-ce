using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

/// <summary>
/// Shows what joining a page to a group changes (<see cref="PageGroupJoin"/>), so that the player chooses it before the page joins.
/// </summary>
public class PageGroupJoinScreen : PseudoScreen {
    private readonly PageGroupJoin join;
    private readonly ScrollArea choices;

    private PageGroupJoinScreen(PageGroupJoin join) : base(60f) {
        this.join = join;
        choices = new ScrollArea(40f, BuildChoices, default, true);
    }

    /// <summary>
    /// Joins <paramref name="page"/> to <paramref name="group"/> at once if that changes nothing on the page, or shows the choices first.
    /// </summary>
    public static void Show(ProjectPage page, PageGroup group) {
        PageGroupJoin join = new(page, group);

        if (join.links.Count == 0 && join.desiredProducts.Count == 0 && join.linkedGoods.Count == 0) {
            join.Apply();
        }
        else {
            MainScreen.Instance.ShowPseudoScreen(new PageGroupJoinScreen(join));
        }
    }

    public override void Build(ImGui gui) {
        BuildHeader(gui, null);
        string header = LSs.GroupJoinHeader.L(PageGroupWidgets.NamePlaceholder(0), PageGroupWidgets.NamePlaceholder(1));
        gui.BuildTextWithNames(header, Font.header, true, join.page.name, join.group.name);
        choices.Build(gui);

        using (gui.EnterRow(0.5f, RectAllocator.RightRow)) {
            if (gui.BuildButton(LSs.GroupJoin)) {
                ReturnPressed();
            }

            if (gui.BuildButton(LSs.Cancel, SchemeColor.Grey)) {
                Close();
            }
        }
    }

    /// <summary>The indent of the options below the goods that they are for.</summary>
    private const float OptionsIndent = 2f;

    private void BuildChoices(ImGui gui) {
        gui.spacing = 0.2f;
        bool firstSection = true;

        if (join.links.Count > 0) {
            BuildSectionTitle(gui, LSs.GroupJoinLinks, ref firstSection);

            foreach (var choice in join.links) {
                string? algorithm = choice.link.algorithm == LinkAlgorithm.Match ? null : PageGroupWidgets.AlgorithmName(choice.link.algorithm);
                BuildGoods(gui, choice.link.goods, algorithm);

                using (EnterOptions(gui)) {
                    if (gui.BuildRadioButton(LSs.GroupJoinLinkInGroup, choice.linkInGroup).WithTooltip(gui, LSs.GroupJoinLinkInGroupHint)) {
                        choice.linkInGroup = true;
                    }

                    if (gui.BuildRadioButton(LSs.GroupJoinKeepOnPage, !choice.linkInGroup).WithTooltip(gui, LSs.GroupJoinKeepOnPageHint)) {
                        choice.linkInGroup = false;
                    }
                }
            }
        }

        if (join.desiredProducts.Count > 0) {
            BuildSectionTitle(gui, LSs.GroupJoinDesiredProducts, ref firstSection);

            foreach (var choice in join.desiredProducts) {
                BuildDesiredProduct(gui, choice);
            }
        }

        if (join.linkedGoods.Count > 0) {
            BuildSectionTitle(gui, LSs.GroupJoinLinkedGoods, ref firstSection);

            foreach (var choice in join.linkedGoods) {
                BuildGoods(gui, choice.goods, choice.onlyThisPage ? LSs.GroupJoinOnlyThisPage : null);

                using (EnterOptions(gui)) {
                    if (gui.BuildGroupAlgorithm(choice.algorithm, out var newAlgorithm, inRow: true)) {
                        choice.algorithm = newAlgorithm;
                    }

                    if (choice.existingGroupGoal != null) {
                        using (gui.EnterRowWithHelpIcon(LSs.GroupJoinExistingGoalHint, false)) {
                            gui.BuildText(LSs.GroupLinkGoal, topOffset: 0.5f);
                            BuildGoalInput(gui, choice.groupGoal, choice.goods.target.flowUnitOfMeasure, value => choice.groupGoal = value);
                        }
                    }
                }
            }
        }
    }

    private static void BuildSectionTitle(ImGui gui, string title, ref bool firstSection) {
        if (!firstSection) {
            gui.AllocateSpacing(1.5f);
        }

        firstSection = false;
        gui.BuildText(title, Font.subheader);
    }

    /// <summary>
    /// Draws the goods of a choice, with <paramref name="info"/> below them, and some space above them, which separates them from the choice
    /// above.
    /// </summary>
    private static void BuildGoods(ImGui gui, IObjectWithQuality<Goods> goods, string? info) {
        gui.AllocateSpacing(0.8f);
        _ = gui.BuildFactorioObjectButtonWithText(goods);

        if (info != null) {
            using (EnterOptions(gui)) {
                gui.BuildText(info, TextBlockDisplayStyle.WrappedText with { Color = SchemeColor.BackgroundTextFaint });
            }
        }
    }

    /// <summary>
    /// Starts the options of a choice, indented below its goods.
    /// </summary>
    private static ImGui.Context EnterOptions(ImGui gui) => gui.EnterGroup(new Padding(OptionsIndent, 0f, 0f, 0f));

    private static void BuildGoalInput(ImGui gui, float goal, UnitOfMeasure unit, System.Action<float> setGoal) {
        using var group = gui.EnterGroup(default, RectAllocator.Stretch, spacing: 0f);
        group.SetWidth(5f);
        DisplayAmount amount = new(goal, unit);

        if (gui.BuildFloatInput(amount, TextBoxDisplayStyle.DefaultTextInput)) {
            setGoal(amount.Value);
        }
    }

    private static void BuildDesiredProduct(ImGui gui, PageGroupJoin.DesiredProductChoice choice) {
        UnitOfMeasure unit = choice.link.flowUnitOfMeasure;
        bool product = choice.link.amount > 0;
        string groupAmount = DataUtils.FormatAmount(choice.groupAmount, unit);
        string info = DataUtils.FormatAmount(choice.link.amount, unit) + ", " + (product ? LSs.GroupJoinGroupUses.L(groupAmount) : LSs.GroupJoinGroupMakes.L(groupAmount));

        if (choice.ungroupedAmount > 0) {
            string amount = DataUtils.FormatAmount(choice.ungroupedAmount, unit);
            info += ", " + (product ? LSs.GroupJoinUngroupedUse.L(amount) : LSs.GroupJoinUngroupedMake.L(amount));
        }

        if (choice.existingGroupGoal is float goal) {
            info += ", " + LSs.GroupJoinExistingGoal.L(DataUtils.FormatAmount(goal, unit));
        }

        BuildGoods(gui, choice.link.goods, info);

        using (EnterOptions(gui)) {
            using (gui.EnterRow()) {
                if (gui.BuildRadioButton(LSs.GroupJoinDropLinkInGroup, choice.action == PageGroupJoin.DesiredProductAction.LinkInGroup)
                    .WithTooltip(gui, LSs.GroupJoinDropLinkInGroupHint)) {

                    choice.action = PageGroupJoin.DesiredProductAction.LinkInGroup;
                }

                string groupGoal = choice.existingGroupGoal == null ? LSs.GroupJoinDropAddGoal : LSs.GroupJoinDropUpdateGoal;

                if (gui.BuildRadioButton(groupGoal, choice.action == PageGroupJoin.DesiredProductAction.GroupGoal).WithTooltip(gui, LSs.GroupJoinDropGoalHint)) {
                    choice.action = PageGroupJoin.DesiredProductAction.GroupGoal;
                }

                if (choice.action == PageGroupJoin.DesiredProductAction.GroupGoal) {
                    BuildGoalInput(gui, choice.groupGoal, unit, value => choice.groupGoal = value);
                }

                if (gui.BuildRadioButton(LSs.GroupJoinKeepDesiredProduct, choice.action == PageGroupJoin.DesiredProductAction.Keep)
                    .WithTooltip(gui, LSs.GroupJoinKeepDesiredProductHint)) {

                    choice.action = PageGroupJoin.DesiredProductAction.Keep;
                }
            }
        }
    }

    protected override void ReturnPressed() {
        join.Apply();
        Close();
    }
}
