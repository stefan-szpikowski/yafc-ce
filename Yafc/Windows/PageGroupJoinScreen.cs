using System;
using System.Collections.Generic;
using System.Linq;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;
using DesiredProductChoice = Yafc.Model.PageGroupJoin.DesiredProductChoice;
using GoodsChoice = Yafc.Model.PageGroupJoin.GoodsChoice;

namespace Yafc;

/// <summary>
/// Shows what joining a page to a group changes (<see cref="PageGroupJoin"/>), so that the player chooses it before the page joins.
/// </summary>
public class PageGroupJoinScreen : PseudoScreen {
    private readonly PageGroupJoin join;
    private readonly ScrollArea choices;
    private readonly Column<DesiredProductChoice>[] desiredProductsColumns;
    private readonly Column<GoodsChoice>[] linkedGoodsColumns;

    // The widths of the columns.
    private const float GoodsWidth = 10.5f;
    private const float GoalWidth = 7.5f;
    private const float AlgorithmWidth = 12.6f;
    private const float PageAmountWidth = 7f;
    private const float UseWidth = 5.5f;
    private const float UngroupedUseWidth = 7.2f;
    /// <summary>As wide as the uses in the table of desired products, so that both tables have the same width.</summary>
    private const float OnlyThisPageWidth = UseWidth + UngroupedUseWidth + UseWidth + (4 * CellPadding);

    private const float CellPadding = 0.2f;
    private const float LineWidth = 0.1f;
    private const float GoalInputWidth = 5.5f;
    /// <summary>The indent of the options below the goods that they are for.</summary>
    private const float OptionsIndent = 2f;

    private bool joined;

    /// <param name="undoOnCancel">If <see langword="true"/>, closing the screen without joining undoes the pending changes, in which the page left
    /// its previous group.</param>
    private PageGroupJoinScreen(PageGroupJoin join, bool undoOnCancel) : base(78f) {
        this.join = join;

        if (undoOnCancel) {
            cleanupCallback = () => {
                if (!joined) {
                    join.page.owner.undo.FlushPendingChanges();
                    join.page.owner.undo.PerformUndo();
                }
            };
        }

        choices = new ScrollArea(40f, BuildChoices, default, true);

        desiredProductsColumns = [
            new(null, null, GoodsWidth, (gui, c) => BuildGoods(gui, c.link.goods), lineThroughRows: true),
            new(LSs.GroupJoinGoalNow, LSs.GroupJoinGoalNowHint, GoalWidth,
                (gui, c) => BuildAmount(gui, c.existingGroupGoal, c.link.flowUnitOfMeasure)),
            new(LSs.GroupJoinNewGoal, LSs.GroupJoinNewGoalHint, GoalWidth, BuildNewGoal),
            new(LSs.GroupJoinLinkType, LSs.GroupJoinLinkTypeHint, AlgorithmWidth,
                (gui, c) => BuildAlgorithm(gui, c.algorithm, algorithm => c.algorithm = algorithm), lineThroughRows: true),
            new(LSs.GroupJoinPageGoal, LSs.GroupJoinPageGoalHint, PageAmountWidth,
                (gui, c) => BuildAmount(gui, c.link.amount, c.link.flowUnitOfMeasure), lineThroughRows: true),
            new(LSs.GroupJoinGroupUse, LSs.GroupJoinGroupUseHint, UseWidth,
                (gui, c) => BuildAmount(gui, c.groupAmount, c.link.flowUnitOfMeasure)),
            new(LSs.GroupJoinUngroupedUse, LSs.GroupJoinUngroupedUseHint, UngroupedUseWidth,
                (gui, c) => BuildAmount(gui, c.ungroupedAmount, c.link.flowUnitOfMeasure)),
            new(LSs.GroupJoinUnused, LSs.GroupJoinUnusedHint, UseWidth,
                (gui, c) => BuildAmount(gui, c.unusedAmount, c.link.flowUnitOfMeasure)),
        ];

        linkedGoodsColumns = [
            new(null, null, GoodsWidth, (gui, c) => BuildGoods(gui, c.goods), lineThroughRows: true),
            new(LSs.GroupJoinGoalNow, LSs.GroupJoinGoalNowHint, GoalWidth,
                (gui, c) => BuildAmount(gui, c.existingGroupGoal, c.goods.target.flowUnitOfMeasure)),
            new(LSs.GroupJoinNewGoal, LSs.GroupJoinNewLinkedGoalHint, GoalWidth, (gui, c) => {
                if (c.existingGroupGoal != null) {
                    BuildGoalInput(gui, c.groupGoal, c.goods.target.flowUnitOfMeasure, value => c.groupGoal = value);
                }
            }),
            new(LSs.GroupJoinLinkType, LSs.GroupJoinLinkTypeHint, AlgorithmWidth,
                (gui, c) => BuildAlgorithm(gui, c.algorithm, algorithm => c.algorithm = algorithm), lineThroughRows: true),
            new(LSs.GroupJoinPageUse, LSs.GroupJoinPageUseHint, PageAmountWidth,
                (gui, c) => BuildAmount(gui, c.existingGroupGoal == null ? null : c.pageAmount, c.goods.target.flowUnitOfMeasure),
                lineThroughRows: true),
            new(null, null, OnlyThisPageWidth, (gui, c) => {
                if (c.onlyThisPage) {
                    gui.BuildText(LSs.GroupJoinOnlyThisPage, TextBlockDisplayStyle.WrappedText with { Color = SchemeColor.BackgroundTextFaint });
                }
            }),
        ];
    }

    /// <summary>
    /// Joins <paramref name="page"/> to <paramref name="group"/> at once if that changes nothing on the page, or shows the choices first. A page
    /// in another group leaves it first, so that the choices start from the links of the page from before it joined that group. Leaving and
    /// joining are one undo step.
    /// </summary>
    public static void Show(ProjectPage page, PageGroup group) {
        UndoSystem undo = page.owner.undo;
        bool left = page.group != null;

        if (left) {
            // The earlier changes stay a separate undo step. The pseudo screen keeps the undo suspended until it closes.
            undo.FlushPendingChanges();
            undo.Suspend();
            page.owner.SetPageGroup(page, null);
        }

        PageGroupJoin join = new(page, group);

        if (join.links.Count == 0 && join.desiredProducts.Count == 0 && join.linkedGoods.Count == 0) {
            join.Apply();

            if (left) {
                undo.Resume();
            }
        }
        else {
            MainScreen.Instance.ShowPseudoScreen(new PageGroupJoinScreen(join, left));
        }
    }

    public override void Build(ImGui gui) {
        BuildHeader(gui, null);
        gui.BuildHeaderWithNames(LSs.GroupJoinHeader, join.page.name, join.group.name);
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

    private void BuildChoices(ImGui gui) {
        gui.spacing = 0.2f;

        if (join.links.Count > 0) {
            BuildSectionTitle(gui, LSs.GroupJoinLinks);

            foreach (PageGroupJoin.LinkChoice choice in join.links) {
                gui.AllocateSpacing(0.8f);
                _ = gui.BuildFactorioObjectButtonWithText(choice.link.goods);

                using (gui.EnterGroup(new Padding(OptionsIndent, 0f, 0f, 0f))) {
                    if (choice.link.algorithm != LinkAlgorithm.Match) {
                        gui.BuildText(PageGroupWidgets.AlgorithmName(choice.link.algorithm),
                            TextBlockDisplayStyle.WrappedText with { Color = SchemeColor.BackgroundTextFaint });
                    }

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
            BuildSectionTitle(gui, LSs.GroupJoinDesiredProducts, LSs.GroupJoinDesiredProductsHint);
            BuildTable(gui, desiredProductsColumns, join.desiredProducts);
        }

        if (join.linkedGoods.Count > 0) {
            BuildSectionTitle(gui, LSs.GroupJoinLinkedGoods, LSs.GroupJoinLinkedGoodsHint);
            BuildTable(gui, linkedGoodsColumns, join.linkedGoods);
        }
    }

    private static void BuildSectionTitle(ImGui gui, string title, string? hint = null) {
        gui.AllocateSpacing(1.5f); // Only between the sections: the first content has no spacing above it.

        using (gui.EnterRow()) {
            BuildTextWithHint(gui, title, hint, Font.subheader);
        }
    }

    /// <summary>Draws <paramref name="text"/>, with <paramref name="hint"/> in its tooltip if it is not <see langword="null"/>.</summary>
    private static void BuildTextWithHint(ImGui gui, string text, string? hint, TextBlockDisplayStyle? style = null) {
        gui.BuildText(text, style);

        if (hint != null) {
            gui.AddTooltip(hint);
        }
    }

    /// <summary>
    /// Draws a table with lines between its rows and columns. Between the rows, only the lines of the columns with
    /// <see cref="Column{T}.lineThroughRows"/> go on, to divide the table into parts.
    /// </summary>
    private static void BuildTable<T>(ImGui gui, Column<T>[] columns, IReadOnlyList<T> rows) {
        float width = columns.Sum(column => column.outerWidth);
        Rect top = BuildLine(gui, width, SchemeColor.GreyAlt);
        float spacing = gui.spacing;
        gui.spacing = 0f;
        BuildCells(gui, columns, column => column.BuildHeader(gui));
        float headerBottom = BuildLine(gui, width, SchemeColor.GreyAlt).Bottom;

        foreach (T row in rows) {
            BuildCells(gui, columns, column => column.BuildElement(gui, row));
            _ = BuildLine(gui, width, SchemeColor.Grey);
        }

        gui.spacing = spacing;

        if (gui.isBuilding) {
            float x = top.X;
            float bottom = gui.lastRect.Bottom;

            foreach (Column<T> column in columns.SkipLast(1)) {
                x += column.outerWidth;
                gui.DrawRectangle(new Rect(x - (LineWidth / 2), top.Y, LineWidth, headerBottom - top.Y), SchemeColor.GreyAlt);

                if (column.lineThroughRows) {
                    gui.DrawRectangle(new Rect(x - (LineWidth / 2), headerBottom, LineWidth, bottom - headerBottom), SchemeColor.Grey);
                }
            }
        }
    }

    private static Rect BuildLine(ImGui gui, float width, SchemeColor color) {
        Rect line = gui.AllocateRect(width, LineWidth) with { Width = width };

        if (gui.isBuilding) {
            gui.DrawRectangle(line, color);
        }

        return line;
    }

    private static void BuildCells<T>(ImGui gui, Column<T>[] columns, Action<Column<T>> build) {
        using ImGui.Context row = gui.EnterFixedPositioning(0f, 0f, new Padding(CellPadding));
        float x = 0f;

        foreach (Column<T> column in columns) {
            row.SetManualRect(new Rect(x, 0f, column.width, 0f), RectAllocator.LeftRow);
            build(column);
            x += column.outerWidth;
        }
    }

    private static void BuildGoods(ImGui gui, IObjectWithQuality<Goods> goods) => _ = gui.BuildFactorioObjectButtonWithText(goods);

    /// <summary>Draws <paramref name="amount"/>, at the height of the text in a goal input, or nothing if it is <see langword="null"/>.</summary>
    private static void BuildAmount(ImGui gui, float? amount, UnitOfMeasure unit) {
        if (amount is float value) {
            gui.BuildText(DataUtils.FormatAmount(value, unit), topOffset: 0.5f);
        }
    }

    private static void BuildNewGoal(ImGui gui, DesiredProductChoice choice) {
        UnitOfMeasure unit = choice.link.flowUnitOfMeasure;
        BuildGoalInput(gui, choice.groupGoal, unit, value => choice.groupGoal = value);

        if (choice.droppedAmount > 0) {
            gui.BuildIcon(Icon.Warning, 1.5f, SchemeColor.TagColorYellowIconAlt);
            LocalizableString1 warning = choice.link.amount > 0 ? LSs.GroupJoinDroppedWarning : LSs.GroupJoinDroppedIngredientWarning;
            string text = warning.L(DataUtils.FormatAmount(choice.droppedAmount, unit));
            // Below the icon, so that the tooltip does not hide the amounts of the row.
            gui.AddTooltip(text, below: true);
        }
    }

    private static void BuildGoalInput(ImGui gui, float goal, UnitOfMeasure unit, Action<float> setGoal) {
        using ImGui.Context group = gui.EnterGroup(default, RectAllocator.Stretch, spacing: 0f);
        group.SetWidth(GoalInputWidth);
        DisplayAmount amount = new(goal, unit);

        if (gui.BuildFloatInput(amount, TextBoxDisplayStyle.DefaultTextInput)) {
            setGoal(amount.Value);
        }
    }

    /// <summary>
    /// Draws a button with the name of <paramref name="algorithm"/>, which opens the choice of the algorithm.
    /// </summary>
    private static void BuildAlgorithm(ImGui gui, LinkAlgorithm algorithm, Action<LinkAlgorithm> setAlgorithm) {
        if (gui.BuildButton(Icon.DropDown, PageGroupWidgets.AlgorithmName(algorithm), size: 1f)) {
            gui.ShowDropDown(dropDown => {
                if (dropDown.BuildGroupAlgorithm(algorithm, out LinkAlgorithm newAlgorithm)) {
                    setAlgorithm(newAlgorithm);
                    _ = dropDown.CloseDropdown();
                    gui.Rebuild();
                }
            });
        }
    }

    protected override void ReturnPressed() {
        joined = true;
        join.Apply();
        Close();
    }

    /// <summary>
    /// A column of a table of choices, with a hint for its header.
    /// </summary>
    /// <param name="lineThroughRows">Whether the line after this column goes through all rows, not only the header.</param>
    private sealed class Column<T>(string? header, string? hint, float width, Action<ImGui, T> build, bool lineThroughRows = false) {
        public float width { get; } = width;
        /// <summary>The width with the padding on both sides.</summary>
        public float outerWidth => width + (2 * CellPadding);
        public bool lineThroughRows { get; } = lineThroughRows;

        public void BuildHeader(ImGui gui) {
            if (header != null) {
                BuildTextWithHint(gui, header, hint);
            }
        }

        public void BuildElement(ImGui gui, T data) => build(gui, data);
    }
}
