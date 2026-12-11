using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

public class SummaryView : ProjectPageView<Summary> {
    /// <summary>Height of each row</summary>
    private float rowHeight;

    /// <summary>Some padding to have the contents of the first column not 'stick' to the rest of the UI</summary>
    private readonly Padding FirstColumnPadding = new Padding(1f, 1.5f, 0, 0);
    private static float firstColumnWidth;
    private const float DefaultScrollHeight = 10f;

    /// <summary>
    /// A row of the summary: a <paramref name="page"/>, a <paramref name="group"/> above its pages, or, if both are <see langword="null"/>, the
    /// title of the pages outside groups.
    /// </summary>
    private sealed record SummaryRow(ProjectPage? page, PageGroup? group);

    private class SummaryTabColumn : TextDataColumn<SummaryRow> {
        public SummaryTabColumn() : base(LSs.Page, firstColumnWidth) {
        }

        public override void BuildElement(ImGui gui, SummaryRow row) {
            width = firstColumnWidth;

            if (row.group is PageGroup group) {
                if (gui.BuildTextInput(group.name, out string newName, LSs.PageSettingsNewGroupHint, delayed: true) && newName != "") {
                    group.RecordUndo(true).name = newName;
                }

                return;
            }

            if (row.page is not ProjectPage page) {
                gui.BuildText(LSs.SummaryPagesOutsideGroups, Font.subheader);

                return;
            }

            if (page.contentType != typeof(ProductionTable)) {
                return;
            }

            using (gui.EnterGroup(new Padding(0.5f, 0.2f, 0.2f, 0.5f))) {
                gui.spacing = 0.2f;

                if (page.icon != null) {
                    gui.BuildIcon(page.icon.GetIcon(), FirstColumnIconSize);
                }
                else {
                    _ = gui.AllocateRect(0f, FirstColumnIconSize);
                }

                gui.BuildText(page.name);
            }
        }
    }

    private sealed class SummaryDataColumn(SummaryView view) : TextDataColumn<SummaryRow>(LSs.SummaryColumnLinked, float.MaxValue) {
        public override void BuildElement(ImGui gui, SummaryRow row) {
            if (row.group is PageGroup group) {
                BuildGroup(gui, group);

                return;
            }

            if (row.page?.contentType != typeof(ProductionTable)) {
                return;
            }

            ProjectPage page = row.page;

            ProductionTable table = (ProductionTable)page.content;
            using var grid = gui.EnterInlineGrid(ElementWidth, ElementSpacing);
            foreach ((string name, GoodDetails details, bool enoughProduced) in view.GoodsToDisplay()) {
                ProductionLink? link = table.links.Find(x => x.goods.QualityName() == name);
                grid.Next();
                bool isDrawn = false;

                if (link != null) {
                    if (link.amount != 0f) {
                        DrawProvideProduct(gui, link, page, details, enoughProduced);
                        isDrawn = true;
                    }
                }
                else {
                    if (Array.Exists(table.flow, x => x.goods.QualityName() == name)) {
                        ProductionTableFlow flow = Array.Find(table.flow, x => x.goods.QualityName() == name);

                        // With only the issues, the flows that the group balances are shown only if their group link has a problem.
                        bool balanced = flow.link is GroupLink { isConstraint: true } balancedLink && !balancedLink.LinkWarnings.Any();
                        var peak = FlowMaximum(table, flow);
                        // The goods of a group link are shown also without a flow, so that each goods in the row of the group is also in the rows
                        // of the pages that make or use it.
                        bool visible = Math.Abs(flow.amount) > Epsilon || peak != null || flow.link is GroupLink;

                        if (visible && !(balanced && view.model?.filter == SummaryFilter.Issues)) {
                            if (Math.Abs(flow.amount) <= Epsilon) {
                                flow.amount = 0; // 0 instead of the noise of the solution.
                            }

                            Click click = flow.link is GroupLink { isConstraint: true } exchange ? DrawGroupExchange(gui, flow, exchange)
                                : DrawRequestProduct(gui, flow, enoughProduced);

                            if (click == Click.Left && flow.link is GroupLink groupLink) {
                                gui.ShowDropDown(dropDown => dropDown.BuildGroupGoodsSettings(groupLink.group, groupLink.goods));
                            }

                            if (peak is var (sizing, maximum, produced)) {
                                float shown = MathF.Max(produced ? flow.amount : -flow.amount, 0);
                                _ = gui.BuildRangeMaximum(table, sizing, shown, (float)maximum.value, maximum, flow.goods.target.flowUnitOfMeasure, true,
                                    negated: produced);
                            }

                            isDrawn = true;
                        }
                    }
                }
                if (!isDrawn) {
                    // Reserve empty space to prevent 'compressing' empty rows
                    _ = gui.AllocateRect(0f, view.rowHeight);
                }
            }
        }

        /// <summary>
        /// Returns the peak of a flow of a page in the output chest mode, as the sheet lists it: the largest production for goods that the page
        /// makes, the largest consumption for goods that it uses, or for goods that it uses only in other scenarios, the one that is above 0.
        /// <see langword="null"/> without a peak.
        /// </summary>
        /// <returns>The sizing with the peak, and <see langword="true"/> for the production (which the summary shows negated).</returns>
        internal static (RangeSizing sizing, RangeMaximum maximum, bool produced)? FlowMaximum(ProductionTable table, ProductionTableFlow flow) {
            if (!table.rangeAnalysisEnabled || table.rangeAnalysis?.latestSizing is not RangeSizing sizing) {
                return null;
            }

            RangeMaximum? consumption = sizing.TableConsumption(table, flow.goods);
            bool produced = flow.amount > Epsilon || (flow.amount >= -Epsilon && !(consumption?.value > ProductionTableView.MinimumShownMaximum));
            RangeMaximum? maximum = produced ? sizing.TableProduction(table, flow.goods, false) : consumption;

            if (maximum is not RangeMaximum peak || (Math.Abs(flow.amount) <= Epsilon && peak.value <= ProductionTableView.MinimumShownMaximum)) {
                return null;
            }

            return (sizing, peak, produced);
        }

        private void BuildGroup(ImGui gui, PageGroup group) {
            // A group solves itself only while one of its pages is open, so the summary solves it after an edit of its goals here.
            if (group.pages.FirstOrDefault() is ProjectPage page && page.IsSolutionStale()) {
                _ = page.RunSolveJob();
            }

            using var grid = gui.EnterInlineGrid(ElementWidth, ElementSpacing);
            bool onlyIssues = view.model?.filter == SummaryFilter.Issues;

            foreach ((string name, _, _) in view.GoodsToDisplay()) {
                grid.Next();
                GroupLink? link = group.links.FirstOrDefault(l => l.goods.QualityName() == name);

                if (link != null && (!onlyIssues || link.LinkWarnings.Any())) {
                    DrawGroupGoods(gui, group, link);
                }
                else {
                    _ = gui.AllocateRect(0f, view.rowHeight);
                }
            }
        }

        /// <summary>
        /// Draws goods that a group links, with the goal of the group, which the player can edit. A click opens the choice of the algorithm.
        /// </summary>
        private static void DrawGroupGoods(ImGui gui, PageGroup group, GroupLink link) {
            GroupGoods? settings = group.GetGoods(link.goods);
            LinkAlgorithm algorithm = settings?.algorithm ?? LinkAlgorithm.Match;
            float goal = settings?.amount ?? 0;
            // A goal is blue like a desired product of a page, and the goods that the group makes and uses are orange like on the sheets.
            SchemeColor iconColor = link.LinkWarnings.Any() ? SchemeColor.Error : goal != 0 ? SchemeColor.Primary
                : link.isConstraint ? SchemeColor.Secondary : SchemeColor.None;
            UnitOfMeasure unit = link.goods.target.flowUnitOfMeasure;
            ObjectTooltipOptions tooltipOptions = new() {
                DrawBelowHeader = gui => {
                    gui.BuildText(LSs.SummaryGroupLink.L(PageGroupWidgets.AlgorithmName(algorithm)), TextBlockDisplayStyle.WrappedText);
                    gui.BuildGroupLinkFlows(link);
                    gui.BuildText(LSs.SummaryGroupGoal, TextBlockDisplayStyle.WrappedText);

                    if (link.lostProducerOrConsumer) {
                        string lost = link.flags.HasFlags(ProductionLink.Flags.HasProduction) ? LSs.SummaryGroupLostConsumption : LSs.SummaryGroupLostProduction;
                        gui.BuildText(lost, TextBlockDisplayStyle.ErrorText);
                    }

                    foreach (string warning in link.LinkWarnings.Where(_ => !link.lostProducerOrConsumer)) {
                        gui.BuildText(warning, TextBlockDisplayStyle.ErrorText);
                    }

                    gui.AllocateSpacing();
                }
            };

            gui.allocator = RectAllocator.Stretch;
            gui.spacing = 0f;
            GoodsWithAmountEvent evt;

            if (settings != null && PageGroupWidgets.ChestModeTable(group) is ProductionTable table && table.IsChest(settings)) {
                evt = gui.BuildChest(table, settings, iconColor, tooltipOptions);
            }
            else {
                DisplayAmount amount = new(goal, unit);
                // Without the mouse wheel, scrolling the summary does not change the goals.
                evt = gui.BuildFactorioObjectWithEditableAmount(link.goods, amount, ButtonDisplayStyle.ProductionTableScaled(iconColor),
                    allowScroll: false, tooltipOptions: tooltipOptions);

                if (evt == GoodsWithAmountEvent.TextEditing) {
                    group.SetGoods(link.goods, algorithm, amount.Value);
                }
            }

            if (evt == GoodsWithAmountEvent.LeftButtonClick) {
                gui.ShowDropDown(dropDown => dropDown.BuildGroupGoodsSettings(group, link.goods));
            }
            else if (evt == GoodsWithAmountEvent.RightButtonClick && goal != 0) {
                // Like a right click on a desired product, but the goods stay linked in the group, with their algorithm.
                group.SetGoods(link.goods, algorithm, 0);
            }
        }

        /// <summary>
        /// Draws the flow that a page exchanges with its group, which the group balances.
        /// </summary>
        private static Click DrawGroupExchange(ImGui gui, ProductionTableFlow flow, GroupLink link) {
            gui.allocator = RectAllocator.Stretch;
            gui.spacing = 0f;
            ObjectTooltipOptions tooltipOptions = new() {
                DrawBelowHeader = gui => {
                    gui.BuildGroupLinkInfo(link, flow.amount < 0);

                    foreach (string warning in link.LinkWarnings) {
                        gui.BuildText(warning, TextBlockDisplayStyle.ErrorText);
                    }
                }
            };

            return gui.BuildFactorioObjectWithAmount(flow.goods, new(-flow.amount, flow.goods.target.flowUnitOfMeasure),
                ButtonDisplayStyle.ProductionTableScaled(SchemeColor.Secondary), tooltipOptions: tooltipOptions);
        }

        private static void DrawProvideProduct(ImGui gui, ProductionLink element, ProjectPage page, GoodDetails goodInfo, bool enoughProduced) {
            SchemeColor iconColor;

            if (element.amount > 0 && enoughProduced) {
                // Production matches consumption
                iconColor = SchemeColor.Primary;
            }
            else if (element.amount < 0 && goodInfo.extraProduced == -element.amount) {
                // Extra produced matches input goal
                iconColor = SchemeColor.Primary;
            }
            else {
                // Production and consumption does not match
                iconColor = SchemeColor.Error;
            }

            gui.allocator = RectAllocator.Stretch;
            gui.spacing = 0f;
            UnitOfMeasure unit = element.goods.target.flowUnitOfMeasure;
            ObjectTooltipOptions tooltipOptions = default;

            if (iconColor == SchemeColor.Error) {
                string explanation = element.amount > 0 ? LSs.SummaryGoalNotMatched.L(DataUtils.FormatAmount(goodInfo.sum, unit))
                    : LSs.SummaryInputGoalNotMatched.L(DataUtils.FormatAmount(goodInfo.extraProduced, unit));
                tooltipOptions.DrawBelowHeader = gui => {
                    gui.BuildText(explanation, TextBlockDisplayStyle.ErrorText);
                    gui.AllocateSpacing();
                };
            }

            GoodsWithAmountEvent evt;

            if (page.content is ProductionTable table && table.IsChest(element)) {
                evt = gui.BuildChest(table, element, iconColor, tooltipOptions);

                if (evt == GoodsWithAmountEvent.TextEditing) {
                    _ = page.RunSolveJob();
                }
            }
            else {
                DisplayAmount amount = new(element.amount, unit);
                evt = gui.BuildFactorioObjectWithEditableAmount(element.goods, amount, ButtonDisplayStyle.ProductionTableScaled(iconColor),
                    tooltipOptions: tooltipOptions);

                if (evt == GoodsWithAmountEvent.TextEditing && amount.Value != 0) {
                    _ = SetProviderAmount(element, page, amount.Value);
                }
            }

            if (evt == GoodsWithAmountEvent.LeftButtonClick) {
                _ = SetProviderAmount(element, page, YafcRounding(goodInfo.sum));
            }
        }
        private static Click DrawRequestProduct(ImGui gui, ProductionTableFlow flow, bool enoughExtraProduced) {
            SchemeColor iconColor;
            if (flow.amount > Epsilon) {
                if (!enoughExtraProduced) {
                    // Not enough in extra production, while being depended on
                    iconColor = SchemeColor.Error;
                }
                else {
                    // Enough extra product produced
                    iconColor = SchemeColor.Green;
                }
            }
            else {
                // Flow amount negative or (almost, due to rounding errors) zero, just a regular request (nothing to indicate)
                iconColor = SchemeColor.None;
            }

            gui.allocator = RectAllocator.Stretch;
            gui.spacing = 0f;
            ObjectTooltipOptions tooltipOptions = default;

            if (flow.link is GroupLink groupLink) {
                tooltipOptions.DrawBelowHeader += gui => gui.BuildGroupLinkInfo(groupLink, flow.amount < 0);
            }

            if (iconColor != SchemeColor.None) {
                string explanation = iconColor == SchemeColor.Green ? LSs.SummaryExtraEnough : LSs.SummaryExtraNotEnough;
                TextBlockDisplayStyle style = iconColor == SchemeColor.Green ? TextBlockDisplayStyle.WrappedText : TextBlockDisplayStyle.ErrorText;
                tooltipOptions.DrawBelowHeader += gui => {
                    gui.BuildText(explanation, style);
                    gui.AllocateSpacing();
                };
            }

            return gui.BuildFactorioObjectWithAmount(flow.goods, new(-flow.amount, flow.goods.target.flowUnitOfMeasure), ButtonDisplayStyle.ProductionTableScaled(iconColor),
                tooltipOptions: tooltipOptions);
        }

        internal static Task SetProviderAmount(ProductionLink element, ProjectPage page, float newAmount) {
            element.RecordUndo().amount = newAmount;
            return page.RunSolveJob();
        }
    }

    private static readonly float Epsilon = 1e-5f;
    private static readonly float ElementWidth = 3;
    private static readonly float ElementSpacing = 1;
    private static readonly float FirstColumnIconSize = 1.5f;

    private struct GoodDetails {
        public float totalProvided;
        public float totalNeeded;
        public float extraProduced;
        public float sum;
        /// <summary><see langword="true"/> if the link of a group for these goods has a problem, such as a goal that the group cannot meet.</summary>
        public bool groupIssue;
        /// <summary><see langword="true"/> if these goods are a goal of a page (a desired product) or of a group.</summary>
        public bool goal;
    }

    private Project project = null!;
    private SearchQuery searchQuery;

    private readonly LinkedScrollArea leftScrollArea;
    private readonly LinkedScrollArea rightScrollArea;
    private readonly SummaryTabColumn tabColumn;
    private readonly SummaryDataColumn goodsColumn;
    private readonly DataGrid<SummaryRow> leftGrid;
    private readonly DataGrid<SummaryRow> rightGrid;
    private readonly HashSet<ProjectPage> subscribedPages = [];

    private Dictionary<string, GoodDetails> allGoods = [];
    /// <summary>The height of each row of goods from their last build, which the row of its page takes too.</summary>
    private Dictionary<SummaryRow, float> goodsRowHeights = [];

    private IEnumerable<(string name, GoodDetails details, bool enoughProduced)> GoodsToDisplay() {
        foreach (KeyValuePair<string, GoodDetails> goodInfo in allGoods) {
            if (!searchQuery.Match(goodInfo.Key)) {
                continue;
            }

            if (!IsShown(goodInfo.Value)) {
                continue;
            }

            float amountAvailable = YafcRounding((goodInfo.Value.totalProvided > 0 ? goodInfo.Value.totalProvided : 0) + goodInfo.Value.extraProduced);
            float amountNeeded = YafcRounding((goodInfo.Value.totalProvided < 0 ? -goodInfo.Value.totalProvided : 0) + goodInfo.Value.totalNeeded);
            bool enoughProduced = amountAvailable >= amountNeeded;

            yield return (goodInfo.Key, goodInfo.Value, enoughProduced);
        }
    }

    /// <summary>Returns <see langword="true"/> if the goods have a column with the <see cref="Summary.filter"/> of the page.</summary>
    private bool IsShown(GoodDetails details) {
        float amountAvailable = YafcRounding((details.totalProvided > 0 ? details.totalProvided : 0) + details.extraProduced);
        float amountNeeded = YafcRounding((details.totalProvided < 0 ? -details.totalProvided : 0) + details.totalNeeded);

        return model?.filter switch {
            null => false,
            SummaryFilter.Issues => details.groupIssue || (Math.Abs(amountAvailable - amountNeeded) >= Epsilon && amountNeeded != 0),
            SummaryFilter.Goals => details.goal,
            _ => true,
        };
    }

    private IEnumerable<(string name, GoodDetails details, float excess)> GoodsToBalance() {
        foreach (KeyValuePair<string, GoodDetails> goodInfo in allGoods) {
            float amountAvailable = YafcRounding((goodInfo.Value.totalProvided > 0 ? goodInfo.Value.totalProvided : 0) + goodInfo.Value.extraProduced);
            float amountNeeded = YafcRounding((goodInfo.Value.totalProvided < 0 ? -goodInfo.Value.totalProvided : 0) + goodInfo.Value.totalNeeded);

            if (Math.Abs(amountAvailable - amountNeeded) < Epsilon || amountNeeded == 0) {
                continue;
            }

            yield return (goodInfo.Key, goodInfo.Value, amountAvailable - amountNeeded);
        }
    }

    public SummaryView() {
        tabColumn = new SummaryTabColumn();
        goodsColumn = new SummaryDataColumn(this);
        leftGrid = new DataGrid<SummaryRow>(tabColumn);
        rightGrid = new DataGrid<SummaryRow>(goodsColumn);
        // Only the right side draws the visible vertical scrollbar; the left's vertical scrolling is mirrored from
        // the right via Link() so both sides stay aligned without a second visible scrollbar.
        leftScrollArea = new LinkedScrollArea(DefaultScrollHeight, BuildLeftScrollArea, horizontal: false, drawVerticalScrollbar: false);
        rightScrollArea = new LinkedScrollArea(DefaultScrollHeight, BuildRightScrollArea, horizontal: true, drawVerticalScrollbar: true);
        leftScrollArea.Link(rightScrollArea);
    }

    [MemberNotNull(nameof(project))]
    public void SetProject(Project project) {
        if (ReferenceEquals(this.project, project)) {
            SyncPageSubscriptions();
            Recalculate();
            return;
        }

        if (this.project != null) {
            this.project.metaInfoChanged -= ProjectMetaInfoChanged;
            UnsubscribeFromAllPages();
        }

        this.project = project;
        project.metaInfoChanged += ProjectMetaInfoChanged;
        SyncPageSubscriptions();

        Recalculate();
    }

    private void ProjectMetaInfoChanged() {
        SyncPageSubscriptions();
        Recalculate();
    }

    private void SyncPageSubscriptions() {
        foreach (ProjectPage page in subscribedPages.Where(page => !project.pages.Contains(page)).ToList()) {
            page.contentChanged -= Recalculate;
            _ = subscribedPages.Remove(page);
        }

        foreach (ProjectPage page in project.pages) {
            if (subscribedPages.Add(page)) {
                page.contentChanged += Recalculate;
            }
        }
    }

    private void UnsubscribeFromAllPages() {
        foreach (ProjectPage page in subscribedPages) {
            page.contentChanged -= Recalculate;
        }

        subscribedPages.Clear();
    }

    protected override void BuildPageTooltip(ImGui gui, Summary contents) {
    }

    protected override void BuildHeader(ImGui gui) {
        base.BuildHeader(gui);

        gui.allocator = RectAllocator.Center;
        gui.BuildText(LSs.SummaryHeader, new TextBlockDisplayStyle(Font.header, Alignment: RectAlignment.Middle));
        gui.allocator = RectAllocator.LeftAlign;
    }

    private float CalculateFirstColumWidth(ImGui gui) {
        // At the least the icons should fit
        float width = FirstColumnIconSize;

        foreach (Guid displayPage in project.displayPages) {
            ProjectPage? page = project.FindPage(displayPage);

            if (page?.contentType != typeof(ProductionTable)) {
                continue;
            }

            Vector2 textSize = gui.GetTextDimensions(out _, page.name);
            width = MathF.Max(width, textSize.X);
        }

        foreach (var group in project.pageGroups) {
            width = MathF.Max(width, gui.GetTextDimensions(out _, group.name).X + 1f); // The text input has a margin.
        }

        if (project.pageGroups.Count > 0) {
            width = MathF.Max(width, gui.GetTextDimensions(out _, LSs.SummaryPagesOutsideGroups, Font.subheader).X);
        }

        // Include padding to perfectly match
        return width + FirstColumnPadding.left + FirstColumnPadding.right;
    }

    protected override async void BuildContent(ImGui gui) {
        using (gui.EnterRow()) {
            _ = gui.AllocateRect(0, 2); // Increase row height to 2, for vertical centering.

            using (gui.EnterRowWithHelpIcon(LSs.SummaryAutoBalanceHint, false)) {
                if (gui.BuildButton(LSs.SummaryAutoBalance)) {
                    await AutoBalance();
                }
            }

            if (gui.BuildRadioGroup([(LSs.SummaryShowAll, null), (LSs.SummaryOnlyShowIssues, null), (LSs.SummaryOnlyShowGoals, LSs.SummaryOnlyShowGoalsHint)],
                (int)(model?.filter ?? SummaryFilter.All), out int newFilter)) {

                model!.filter = (SummaryFilter)newFilter; // null-forgiving: when model is null, the page is no longer being displayed, so no clicks can happen.
                Recalculate();
            }
        }
        gui.AllocateSpacing();

        if (gui.isBuilding) {
            firstColumnWidth = CalculateFirstColumWidth(gui);
            rowHeight = ButtonDisplayStyle.ProductionTableUnscaled.Size + gui.PixelsToUnits(gui.GetFontSize().lineSize);
        }

        // Lay out left (sticky) and right (horizontally scrollable) side-by-side. The left side's scrollbar is
        // hidden, so it doesn't reserve scrollbar width. DataGrid.BuildRow shifts the column by `innerPadding.left`
        // twice (once via the row's starting x, once via the manual-rect padding) before reserving `innerPadding.right`
        // at the right edge — so account for both inner-padding halves here.
        using (gui.EnterRow(spacing: 0, allocator: RectAllocator.LeftRow)) {
            // Compute availableHeight *inside* the row so EnterRow's implicit spacing is already accounted for in
            // gui.statePosition.Y. visibleSize.Y - headerHeight is the body's viewport; subtracting the current top
            // gives the exact remaining height. Fall back to DefaultScrollHeight on the first build, before
            // ProjectPageView.Build has populated visibleSize.
            float availableHeight = MathF.Max(DefaultScrollHeight, visibleSize.Y - headerHeight - gui.statePosition.Y);
            float leftWidth = firstColumnWidth + (2 * DataGrid<SummaryRow>.innerPadding.left) + DataGrid<SummaryRow>.innerPadding.right;
            using (gui.EnterFixedPositioning(leftWidth, 0, default)) {
                leftScrollArea.Build(gui, availableHeight);
            }
            using (gui.EnterFixedPositioning(gui.width, 0, default)) {
                rightScrollArea.Build(gui, availableHeight);
            }
        }
    }

    // SetProject can recalculate before SetModel attaches the persisted filter, which affects column width.
    protected override void ModelContentsChanged(bool visualOnly) => Recalculate(visualOnly);

    private async Task AutoBalance() {
        try {
            // The things we've already updated, and the error each had before their previous update.
            Queue<ProductionLink> updateOrder = [];
            Dictionary<ProductionLink, float> previousUpdates = [];
            int negativeFeedbackCount = 0;

            for (int i = 0; i < 1000; i++) { // No matter what else happens, give up after 1000 clicks.
                float? oldExcess = null;
                GoodDetails details;
                float excess;
                ProductionLink? link;

                while (true) {
                    // Look for a product that (a) has a mismatch, (b) has exactly one link in the displayed pages, and (c) hasn't been updated yet.
                    (details, excess, link) = GoodsToBalance()
                        // Find the link
                        .Select(x => (x.details, x.excess, link: DisplayTables.Where(t => ((ProjectPage)t.owner).group == null).Select(t => t.links.FirstOrDefault(l => l.goods.QualityName() == x.name && l.amount != 0)).WhereNotNull().SingleOrDefault(false)))
                        // Find an item with exactly one link that hasn't been updated yet. (Or has been removed to allow it to be updated again.)
                        .FirstOrDefault(x => x.link != null && !previousUpdates.ContainsKey(x.link));

                    if (link != null) { break; }

                    if (updateOrder.Count == 0) {
                        return;
                    }
                    // If nothing was found, allow the least-recently updated product to be updated again, but remember its previous state so we can tell if we're making progress.
                    ProductionLink removedLink = updateOrder.Dequeue();
                    oldExcess = previousUpdates[removedLink];
                    _ = previousUpdates.Remove(removedLink);
                }

                if (oldExcess - Math.Abs(excess) <= Epsilon) {
                    // TODO: The negative feedback detection sometimes gets triggered, but sometimes the `updateOrder.Count == 0` check gets triggered instead.
                    // This probably needs to be revisited when fixing https://github.com/Yafc-CE/yafc-ce/issues/169
                    // The previous positive difference for this product is less than the current (supposedly better) positive difference.
                    if (++negativeFeedbackCount > 3) {
                        return; // Too many negative feedbacks detected; give up.
                    }
                    else { // Skip this for now, in hopes of getting a better result later.
                        updateOrder.Enqueue(link);
                        previousUpdates[link] = Math.Abs(excess);
                        continue;
                    }
                }

                updateOrder.Enqueue(link);
                previousUpdates[link] = Math.Abs(excess);

                await SummaryDataColumn.SetProviderAmount(link, (ProjectPage)link.owner.owner, details.sum);
            }
            _ = model.filter;
        }
        finally {
            // HACK: Nothing left to change, but force a recalculate anyway, so the user doesn't have to view all the tabs before clicking Auto balance again.
            // Sometimes this will cause updates that require an additional button click.
            // This is probably related to https://github.com/Yafc-CE/yafc-ce/issues/169
            foreach (ProjectPage page in DisplayPages) {
                await page.RunSolveJob();
            }
        }
    }

    private IEnumerable<ProductionTable> DisplayTables => project.displayPages.Select(p => project.FindPage(p)?.content as ProductionTable).WhereNotNull();
    private IEnumerable<ProjectPage> DisplayPages => DisplayTables.Select(t => (ProjectPage)t.owner);

    /// <summary>
    /// Returns the rows of the displayed pages: each group above its pages, then the pages outside groups.
    /// </summary>
    private List<SummaryRow> GetRows() {
        List<ProjectPage> pages = [.. DisplayPages];
        List<SummaryRow> rows = [];

        foreach (var group in pages.Select(p => p.group).WhereNotNull().Distinct()) {
            rows.Add(new SummaryRow(null, group));
            rows.AddRange(pages.Where(p => p.group == group).Select(p => new SummaryRow(p, null)));
        }

        List<ProjectPage> pagesOutsideGroups = [.. pages.Where(p => p.group == null)];

        if (rows.Count > 0 && pagesOutsideGroups.Count > 0) {
            rows.Add(new SummaryRow(null, null));
        }

        rows.AddRange(pagesOutsideGroups.Select(p => new SummaryRow(p, null)));

        return rows;
    }

    private void BuildLeftScrollArea(ImGui gui) {
        foreach (SummaryRow row in GetRows()) {
            // The goods can be higher than a row (for example with their peaks), so each row is as high as its goods.
            _ = leftGrid.BuildRow(gui, row, minRowHeight: goodsRowHeights.GetValueOrDefault(row, rowHeight));
        }
        // Match the right side's reserved-for-H-scrollbar space so the synced vertical scroll positions align
        // perfectly between the two sides.
        _ = gui.AllocateRect(0, ScrollArea.ScrollbarSize);
    }

    private void BuildRightScrollArea(ImGui gui) {
        Dictionary<SummaryRow, float> heights = [];

        foreach (SummaryRow row in GetRows()) {
            Rect rect = rightGrid.BuildRow(gui, row, minRowHeight: rowHeight);
            heights[row] = rect.Height - DataGrid<SummaryRow>.innerPadding.top - DataGrid<SummaryRow>.innerPadding.bottom;
        }

        if (gui.isBuilding && (heights.Count != goodsRowHeights.Count
            || heights.Any(h => !goodsRowHeights.TryGetValue(h.Key, out float old) || old != h.Value))) {

            goodsRowHeights = heights;
            leftScrollArea.RebuildContents();
        }
        // Reserve space below the last row so it can be scrolled clear of the horizontal scrollbar that sits at
        // the bottom of this scroll area.
        _ = gui.AllocateRect(0, ScrollArea.ScrollbarSize);
    }

    private void Recalculate() => Recalculate(false);

    private void Recalculate(bool visualOnly) {
        Dictionary<string, GoodDetails> newGoods = [];

        foreach (Guid displayPage in project.displayPages) {
            ProjectPage? page = project.FindPage(displayPage);
            ProductionTable? content = page?.content as ProductionTable;

            if (content == null) {
                continue;
            }

            foreach (IProductionLink link in content.allLinks) {
                if (link.amount != 0f) {
                    GoodDetails value = newGoods.GetValueOrDefault(link.goods.QualityName());
                    // In a chest scenario, a full chest gets its minimum, as on the sheet.
                    value.totalProvided += YafcRounding(content.ShownAmount(link)); ;
                    value.goal = true;
                    newGoods[link.goods.QualityName()] = value;
                }
            }

            if (page!.group is PageGroup group) { // null-forgiving: content is not null.
                foreach (GroupLink link in group.links) {
                    GoodDetails value = newGoods.GetValueOrDefault(link.goods.QualityName());
                    value.groupIssue |= link.LinkWarnings.Any();
                    value.goal |= group.GetGoods(link.goods)?.amount is not (null or 0);
                    newGoods[link.goods.QualityName()] = value;
                }
            }

            foreach (ProductionTableFlow flow in content.flow) {
                // In the output chest mode, the goods that the page uses only in other scenarios have a column too, for their peak.
                if (Math.Abs(flow.amount) <= Epsilon && SummaryDataColumn.FlowMaximum(content, flow) != null) {
                    _ = newGoods.TryAdd(flow.goods.QualityName(), default);
                }

                if (flow.link is GroupLink { isConstraint: true }) {
                    // The group balances these goods.
                    continue;
                }

                if (flow.amount < -Epsilon) {
                    GoodDetails value = newGoods.GetValueOrDefault(flow.goods.QualityName());
                    value.totalNeeded -= YafcRounding(flow.amount); ;
                    value.sum -= YafcRounding(flow.amount); ;
                    newGoods[flow.goods.QualityName()] = value;
                }
                else if (flow.amount > Epsilon) {
                    if (!content.allLinks.Any(x => x.goods == flow.goods)) {
                        // Only count extras if not linked
                        GoodDetails value = newGoods.GetValueOrDefault(flow.goods.QualityName());
                        value.extraProduced += YafcRounding(flow.amount);
                        value.sum -= YafcRounding(flow.amount);
                        newGoods[flow.goods.QualityName()] = value;
                    }
                }
            }
        }

        int count = newGoods.Values.Count(IsShown);

        // Width of the goods column: N cells of (ElementWidth + ElementSpacing), minus the trailing inter-cell
        // spacing after the last cell, which doesn't visually exist.
        goodsColumn.width = (count * (ElementWidth + ElementSpacing)) - ElementSpacing;

        allGoods = newGoods;

        Rebuild(visualOnly);
        leftScrollArea.RebuildContents();
        rightScrollArea.RebuildContents();
    }

    // Convert/truncate value as shown in UI to prevent slight mismatches
    private static float YafcRounding(float value) {
        _ = DataUtils.TryParseAmount(DataUtils.FormatAmount(value, UnitOfMeasure.PerSecond), out float result, UnitOfMeasure.PerSecond);
        return result;
    }

    public override void SetSearchQuery(SearchQuery query) {
        searchQuery = query;
        bodyContent.Rebuild();
        leftScrollArea.Rebuild();
        rightScrollArea.Rebuild();
    }
}
