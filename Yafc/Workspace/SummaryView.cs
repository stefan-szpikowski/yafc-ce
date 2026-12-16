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
    /// A row of the summary: a <paramref name="page"/>, a <paramref name="group"/> above its pages (or the <paramref name="banner"/> of its
    /// range analysis above it), or, if both are <see langword="null"/>, the title of the pages outside groups.
    /// </summary>
    private sealed record SummaryRow(ProjectPage? page, PageGroup? group, bool banner = false);

    private class SummaryTabColumn : TextDataColumn<SummaryRow> {
        public SummaryTabColumn() : base(LSs.Page, firstColumnWidth) {
        }

        public override void BuildElement(ImGui gui, SummaryRow row) {
            width = firstColumnWidth;

            if (row.banner) {
                return;
            }

            if (row.group is PageGroup group) {
                // The button of the range analysis mode of the group in the top left corner, as large as on the sheets, above its name.
                gui.allocator = RectAllocator.LeftAlign;

                if (PageGroupWidgets.ChestModeTable(group) is ProductionTable table) {
                    float size = ProductionTableView.RangeAnalysisButtonSize;
                    ProductionTableView.BuildRangeAnalysisButton(gui, table, gui.AllocateRect(size, size));
                }

                if (gui.BuildTextInput(group.name, out string newName, LSs.PageSettingsNewGroupHint, GroupNameInput, delayed: true) && newName != "") {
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

                if (gui.BuildLink(page.name)) {
                    MainScreen.Instance.SetActivePage(page);
                }
            }
        }
    }

    private sealed class SummaryDataColumn(SummaryView view) : TextDataColumn<SummaryRow>(LSs.SummaryColumnLinked, float.MaxValue) {
        private bool onlyIssues => view.model?.filter == SummaryFilter.Issues;

        public override void BuildElement(ImGui gui, SummaryRow row) {
            if (row.banner) {
                // The banner is a panel over the row (BuildBanners).
                return;
            }

            if (row.group is PageGroup group) {
                BuildGroup(gui, group);

                return;
            }

            if (row.page?.contentType != typeof(ProductionTable)) {
                return;
            }

            ProjectPage page = row.page;
            ProductionTable table = (ProductionTable)page.content;
            // The grid is built on each mouse move, so the links and flows are found by name once per row, and not once per goods.
            Dictionary<string, ProductionLink> links = ByName(table.links, l => l.goods);
            Dictionary<string, ProductionTableFlow> flows = ByName(table.flow, f => f.goods);
            using var grid = gui.EnterInlineGrid(ElementWidth, ElementSpacing);
            foreach ((string name, GoodDetails details, bool enoughProduced) in view.displayedGoods) {
                ProductionLink? link = links.GetValueOrDefault(name);
                grid.Next();
                bool isDrawn = false;

                if (link != null) {
                    if (link.amount != 0f) {
                        DrawProvideProduct(gui, link, page, details, enoughProduced);
                        isDrawn = true;
                    }
                }
                else if (flows.TryGetValue(name, out ProductionTableFlow flow)) {
                    isDrawn = DrawFlow(gui, flow, enoughProduced);
                }

                if (!isDrawn) {
                    // Reserve empty space to prevent 'compressing' empty rows
                    _ = gui.AllocateRect(0f, view.rowHeight);
                }
            }
        }

        /// <summary>
        /// Draws <paramref name="flow"/> of a page if it is not empty and is not hidden by the filter. The flows of a group link are drawn also
        /// when they are empty, so that each goods in the row of the group is also in the rows of the pages that make or use it.
        /// </summary>
        /// <returns><see langword="false"/> if nothing was drawn.</returns>
        private bool DrawFlow(ImGui gui, ProductionTableFlow flow, bool enoughProduced) {
            GroupLink? groupLink = flow.link as GroupLink;

            if (Math.Abs(flow.amount) <= Epsilon) {
                if (groupLink == null) {
                    return false;
                }

                flow.amount = 0; // 0 instead of the noise of the solution.
            }

            Click click;

            if (groupLink is { isConstraint: true }) {
                if (onlyIssues && !groupLink.LinkWarnings.Any()) {
                    return false;
                }

                click = DrawGroupExchange(gui, flow, groupLink);
            }
            else {
                click = DrawRequestProduct(gui, flow, enoughProduced);
            }

            if (click == Click.Left && groupLink != null) {
                gui.ShowDropDown(dropDown => dropDown.BuildGroupGoodsSettings(groupLink.group, groupLink.goods));
            }

            return true;
        }

        /// <summary>Returns <paramref name="items"/> by the quality names of their goods; the first one of each name, as a search would find.</summary>
        private static Dictionary<string, T> ByName<T>(IEnumerable<T> items, Func<T, IObjectWithQuality<Goods>> goods) {
            Dictionary<string, T> result = [];

            foreach (T item in items) {
                _ = result.TryAdd(goods(item).QualityName(), item);
            }

            return result;
        }

        private void BuildGroup(ImGui gui, PageGroup group) {
            // A group solves itself only while one of its pages is open, so the summary solves it after an edit of its goals here.
            _ = group.pages.FirstOrDefault()?.SolvePage();

            using ImGuiUtils.InlineGridBuilder grid = gui.EnterInlineGrid(ElementWidth, ElementSpacing);
            Dictionary<string, GroupLink> links = ByName(group.links, l => l.goods);

            foreach ((string name, _, _) in view.displayedGoods) {
                grid.Next();
                GroupLink? link = links.GetValueOrDefault(name);

                if (link != null && (!onlyIssues || link.LinkWarnings.Any())) {
                    DrawGroupGoods(gui, group, link);
                }
                else {
                    _ = gui.AllocateRect(0f, view.rowHeight);
                }
            }
        }

        /// <summary>
        /// Draws goods that a group links, with the goal of the group, which the player can edit. A click opens their settings.
        /// </summary>
        private static void DrawGroupGoods(ImGui gui, PageGroup group, GroupLink link) {
            GroupGoods? settings = group.GetSettings(link.goods);
            LinkAlgorithm algorithm = settings?.algorithm ?? LinkAlgorithm.Match;
            float goal = settings?.amount ?? 0;
            // A goal is blue like a desired product of a page, and the goods that the group makes and uses are orange like on the sheets.
            SchemeColor iconColor = link.LinkWarnings.Any() ? SchemeColor.Error : goal != 0 ? SchemeColor.Primary
                : link.isConstraint ? SchemeColor.Secondary : SchemeColor.None;
            ObjectTooltipOptions tooltipOptions = new() {
                DrawBelowHeader = gui => {
                    gui.BuildText(LSs.SummaryGroupLink.L(PageGroupWidgets.AlgorithmName(algorithm)), TextBlockDisplayStyle.WrappedText);
                    gui.BuildGroupLinkFlows(link);
                    gui.BuildText(LSs.SummaryGroupGoal, TextBlockDisplayStyle.WrappedText);

                    if (link.goalHasNoEffect) {
                        string lost = link.flags.HasFlags(ProductionLink.Flags.HasProduction) ? LSs.SummaryGroupLostConsumption : LSs.SummaryGroupLostProduction;
                        gui.BuildText(lost, TextBlockDisplayStyle.ErrorText);
                    }
                    else {
                        gui.BuildLinkWarnings(link);
                    }

                    gui.AllocateSpacing();
                }
            };

            gui.allocator = RectAllocator.Stretch;
            gui.spacing = 0f;
            // Without the mouse wheel, scrolling the summary does not change the goals.
            if (gui.BuildGroupGoal(group, link.goods, iconColor, tooltipOptions, allowScroll: false) == GoodsWithAmountEvent.LeftButtonClick) {
                gui.ShowDropDown(dropDown => dropDown.BuildGroupGoodsSettings(group, link.goods));
            }

            // A link that allows an excess always shows it, so that the player sees the setting also without an excess. A matched link has
            // an excess only when it is not balanced. A chest shows its range instead.
            bool isChest = settings != null && PageGroupWidgets.ChestTable(group, settings) != null;

            if (!isChest && link.isConstraint && (algorithm != LinkAlgorithm.Match || link.excess != 0)) {
                gui.BuildExcess(link.excess, link.goods.target.flowUnitOfMeasure, PageGroupWidgets.ExcessHint(link));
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
                    gui.BuildLinkWarnings(link);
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

            if (flow.amount > Epsilon) {
                (string explanation, TextBlockDisplayStyle style) = enoughExtraProduced ? (LSs.SummaryExtraEnough, TextBlockDisplayStyle.WrappedText)
                    : (LSs.SummaryExtraNotEnough, TextBlockDisplayStyle.ErrorText);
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
    /// <summary>The input of the name of a group: lower than usual, so that it fits below the button of the range analysis mode.</summary>
    private static readonly TextBoxDisplayStyle GroupNameInput = TextBoxDisplayStyle.DefaultTextInput with { Padding = new Padding(0.5f, 0.2f) };

    private struct GoodDetails {
        public float totalProvided;
        public float totalNeeded;
        public float extraProduced;
        public float sum;
        /// <summary><see langword="true"/> if the link of a group for these goods has a problem, such as a goal that the group cannot meet.</summary>
        public bool groupIssue;
        /// <summary><see langword="true"/> if these goods are a goal of a page (a desired product) or of a group.</summary>
        public bool goal;

        public readonly float amountAvailable => YafcRounding((totalProvided > 0 ? totalProvided : 0) + extraProduced);
        public readonly float amountNeeded => YafcRounding((totalProvided < 0 ? -totalProvided : 0) + totalNeeded);
        public readonly bool unbalanced => Math.Abs(amountAvailable - amountNeeded) >= Epsilon && amountNeeded != 0;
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
    /// <summary>The goods with a column, from <see cref="GoodsToDisplay"/>. Kept between builds, since the grid is built on each mouse move.</summary>
    private List<(string name, GoodDetails details, bool enoughProduced)> displayedGoods = [];
    /// <summary>The height of each row on the right from its last build, which the same row on the left takes too.</summary>
    private Dictionary<SummaryRow, float> goodsRowHeights = [];
    /// <summary>
    /// The banner of each group in the range analysis mode: a panel over the empty rows of the banner in both scroll areas, as wide as the
    /// view, so that it scrolls only vertically, with its group.
    /// </summary>
    private readonly Dictionary<PageGroup, ImGui> banners = [];
    /// <summary>The height of each banner, which its rows take.</summary>
    private Dictionary<PageGroup, float> bannerHeights = [];
    /// <summary>The top of each banner in the right scroll area, from its last build.</summary>
    private readonly Dictionary<PageGroup, float> bannerTops = [];

    private IEnumerable<(string name, GoodDetails details, bool enoughProduced)> GoodsToDisplay() {
        foreach (KeyValuePair<string, GoodDetails> goodInfo in allGoods) {
            if (!searchQuery.Match(goodInfo.Key)) {
                continue;
            }

            if (!IsShown(goodInfo.Value)) {
                continue;
            }

            bool enoughProduced = goodInfo.Value.amountAvailable >= goodInfo.Value.amountNeeded;

            yield return (goodInfo.Key, goodInfo.Value, enoughProduced);
        }
    }

    /// <summary>Returns <see langword="true"/> if the goods have a column with the <see cref="Summary.filter"/> of the page.</summary>
    private bool IsShown(GoodDetails details) => model?.filter switch {
        null => false,
        SummaryFilter.Issues => details.groupIssue || details.unbalanced,
        SummaryFilter.Goals => details.goal,
        _ => true,
    };

    private IEnumerable<(string name, GoodDetails details, float excess)> GoodsToBalance() {
        foreach (KeyValuePair<string, GoodDetails> goodInfo in allGoods) {
            if (goodInfo.Value.unbalanced) {
                yield return (goodInfo.Key, goodInfo.Value, goodInfo.Value.amountAvailable - goodInfo.Value.amountNeeded);
            }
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

        foreach (SummaryRow row in GetRows()) {
            float rowWidth = row switch {
                { banner: true } => 0,
                { group: PageGroup group } => gui.GetTextDimensions(out _, group.name).X + GroupNameInput.Padding.left + GroupNameInput.Padding.right,
                { page: ProjectPage page } => gui.GetTextDimensions(out _, page.name).X,
                _ => gui.GetTextDimensions(out _, LSs.SummaryPagesOutsideGroups, Font.subheader).X,
            };
            width = MathF.Max(width, rowWidth);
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
            UpdateBanners(gui.width - ScrollArea.ScrollbarSize);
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
            // The view of both scroll areas, without the scrollbars.
            Rect view = new(gui.statePosition.X, gui.statePosition.Y, gui.width - ScrollArea.ScrollbarSize, availableHeight - ScrollArea.ScrollbarSize);
            using (gui.EnterFixedPositioning(leftWidth, 0, default)) {
                leftScrollArea.Build(gui, availableHeight);
            }
            using (gui.EnterFixedPositioning(gui.width, 0, default)) {
                rightScrollArea.Build(gui, availableHeight);
            }

            BuildBanners(gui, view);
        }
    }

    /// <summary>Builds the banners of the groups in the range analysis mode, and measures their heights for their rows.</summary>
    private void UpdateBanners(float width) {
        HashSet<PageGroup> groups = [.. GetRows().Where(r => r.banner).Select(r => r.group!)]; // null-forgiving: a banner is of a group.

        foreach (PageGroup group in banners.Keys.Where(g => !groups.Contains(g)).ToList()) {
            banners[group].Dispose();
            _ = banners.Remove(group);
        }

        Dictionary<PageGroup, float> heights = [];

        foreach (PageGroup group in groups) {
            if (!banners.TryGetValue(group, out ImGui? banner)) {
                banner = new ImGui(gui => ProductionTableView.BuildRangeAnalysisHeader(gui, PageGroupWidgets.ChestModeTable(group)), default, clip: true);
                banners[group] = banner;
            }

            // The state of the analysis may have changed since the last build.
            banner.Rebuild();
            heights[group] = banner.CalculateState(width).Y;
        }

        if (!SameHeights(heights, bannerHeights)) {
            bannerHeights = heights;
            leftScrollArea.RebuildContents();
            rightScrollArea.RebuildContents();
        }
    }

    /// <summary>Draws each banner over its rows, at the vertical scroll position of the scroll areas, in the part of <paramref name="view"/> that shows them.</summary>
    private void BuildBanners(ImGui gui, Rect view) {
        if (!gui.isBuilding) {
            return;
        }

        foreach ((PageGroup group, ImGui banner) in banners) {
            if (!bannerTops.TryGetValue(group, out float top)) {
                continue;
            }

            Rect rect = new(view.X, view.Y + top - rightScrollArea.scrollY, view.Width, bannerHeights[group]);
            Rect visible = Rect.Intersect(rect, view);

            if (visible == default) {
                continue;
            }

            banner.offset = new Vector2(0, rect.Y - visible.Y);
            gui.DrawPanel(visible, banner);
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
                        // Find the link. The pages of groups are left out: their groups link their goods.
                        .Select(x => (x.details, x.excess, link: DisplayTables.Where(t => ((ProjectPage)t.owner).group == null)
                            .Select(t => t.links.FirstOrDefault(l => l.goods.QualityName() == x.name && l.amount != 0)).WhereNotNull().SingleOrDefault(false)))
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

    /// <summary>Returns the rows of the displayed pages: each group above its pages, then the pages outside groups.</summary>
    private List<SummaryRow> GetRows() {
        List<ProjectPage> pages = [.. DisplayPages];
        List<SummaryRow> rows = [];

        foreach (PageGroup group in pages.Select(p => p.group).WhereNotNull().Distinct()) {
            if (PageGroupWidgets.ChestModeTable(group) is { rangeAnalysisEnabled: true }) {
                rows.Add(new SummaryRow(null, group, banner: true));
            }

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
            // The goods can be higher than a row (for example with the lines below them), so each row is as high as its goods.
            _ = leftGrid.BuildRow(gui, row, minRowHeight: goodsRowHeights.GetValueOrDefault(row, rowHeight));
        }
        // Match the right side's reserved-for-H-scrollbar space so the synced vertical scroll positions align
        // perfectly between the two sides.
        _ = gui.AllocateRect(0, ScrollArea.ScrollbarSize);
    }

    private void BuildRightScrollArea(ImGui gui) {
        Dictionary<SummaryRow, float> heights = [];
        bannerTops.Clear();

        foreach (SummaryRow row in GetRows()) {
            // null-forgiving: a banner is of a group.
            Rect rect = rightGrid.BuildRow(gui, row, minRowHeight: row.banner ? bannerHeights.GetValueOrDefault(row.group!) : rowHeight);
            heights[row] = rect.Height - DataGrid<SummaryRow>.innerPadding.top - DataGrid<SummaryRow>.innerPadding.bottom;

            if (row.banner) {
                bannerTops[row.group!] = rect.Y + DataGrid<SummaryRow>.innerPadding.top;
            }
        }

        if (gui.isBuilding && !SameHeights(heights, goodsRowHeights)) {
            goodsRowHeights = heights;
            leftScrollArea.RebuildContents();
        }
        // Reserve space below the last row so it can be scrolled clear of the horizontal scrollbar that sits at
        // the bottom of this scroll area.
        _ = gui.AllocateRect(0, ScrollArea.ScrollbarSize);
    }

    private static bool SameHeights<T>(Dictionary<T, float> a, Dictionary<T, float> b) where T : notnull
        => a.Count == b.Count && a.All(h => b.TryGetValue(h.Key, out float height) && height == h.Value);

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
                    value.totalProvided += YafcRounding(content.ShownAmount(link));
                    value.goal = true;
                    newGoods[link.goods.QualityName()] = value;
                }
            }

            if (page!.group is PageGroup group) { // null-forgiving: content is not null.
                foreach (GroupLink link in group.links) {
                    GoodDetails value = newGoods.GetValueOrDefault(link.goods.QualityName());
                    value.groupIssue |= link.LinkWarnings.Any();
                    value.goal |= group.GetSettings(link.goods)?.amount is not (null or 0);
                    newGoods[link.goods.QualityName()] = value;
                }
            }

            foreach (ProductionTableFlow flow in content.flow) {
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
        displayedGoods = [.. GoodsToDisplay()];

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
        displayedGoods = [.. GoodsToDisplay()];
        bodyContent.Rebuild();
        leftScrollArea.Rebuild();
        rightScrollArea.Rebuild();
    }
}
