using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using SDL2;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

/// <summary>
/// Shows the recipes that make and use the goods of a link: a link of a sheet, or a link of a page group, whose recipes are on the pages of the
/// group.
/// </summary>
public class ProductionLinkSummaryScreen : PseudoScreen, INavigationTarget, IComparer<(RecipeRow row, float flow)> {

    private IProductionLink link;
    private List<(RecipeRow row, float flow)> input;
    private List<(RecipeRow row, float flow)> output;
    private float totalInput, totalOutput;
    private readonly ScrollArea scrollArea;

    private readonly NavigationHelper<IProductionLink> localNavigationHelper;
    public INavigationHelper navigationHelper => localNavigationHelper;

    private UnitOfMeasure unit => link.goods.target.flowUnitOfMeasure;

    private ProductionLinkSummaryScreen(IProductionLink link) {
        localNavigationHelper = new NavigationHelper<IProductionLink>(CalculateFlow, link);
        scrollArea = new ScrollArea(30, BuildScrollArea);
        CalculateFlow(link);
    }

    private void BuildScrollArea(ImGui gui) {
        gui.BuildText(LSs.LinkSummaryProduction.L(DataUtils.FormatAmount(totalInput, unit)), Font.subheader);
        BuildFlow(gui, input, totalInput, false);
        if (link.capturedRecipes.Any(r => r.RecipeRow is null)) {
            // captured recipes that are not user-visible RecipeRows imply the existence of implicit links
            using (gui.EnterRow()) {
                gui.AllocateRect(0, ButtonDisplayStyle.Default.Size);
                gui.BuildText(LSs.LinkSummaryImplicitLinks);
            }
        }
        gui.spacing = 0.5f;
        gui.BuildText(LSs.LinkSummaryConsumption.L(DataUtils.FormatAmount(totalOutput, unit)), Font.subheader);
        BuildFlow(gui, output, totalOutput, true);
        if (link.amount != 0) {
            gui.spacing = 0.5f;
            gui.BuildText((link.amount > 0 ? LSs.LinkSummaryRequestedProduction : LSs.LinkSummaryRequestedConsumption).L(DataUtils.FormatAmount(MathF.Abs(link.amount),
                unit)), new TextBlockDisplayStyle(Font.subheader, Color: SchemeColor.GreenAlt));
        }
        if (link.flags.HasFlags(ProductionLink.Flags.LinkNotMatched) && link is not GroupLink { isImportOrExport: true } && totalInput != totalOutput + link.amount) {
            float amount = totalInput - totalOutput - link.amount;
            gui.spacing = 0.5f;
            gui.BuildText((amount > 0 ? LSs.LinkSummaryOverproduction : LSs.LinkSummaryOverconsumption).L(DataUtils.FormatAmount(MathF.Abs(amount), unit)),
                new TextBlockDisplayStyle(Font.subheader, Color: SchemeColor.Error));
        }
        ShowRelatedLinks(gui);
    }

    private void ShowRelatedLinks(ImGui gui) {
        Dictionary<IProductionLink, List<(RecipeRow row, float flow)>> childLinks = [], parentLinks = [], otherLinks = [];
        List<(RecipeRow row, float flow)> unlinked = [], table;
        IEnumerable<(RecipeRow row, Dictionary<IProductionLink, List<(RecipeRow row, float flow)>> relationLinks)> rows = [];

        if (link is GroupLink groupLink) {
            // The links of the pages of the group keep their goods out of the group, like the links of nested tables.
            rows = groupLink.group.pages.SelectMany(p => ((ProductionTable)p.content).GetAllRecipes()).Select(e => (e, childLinks));
        }
        else if (link is ProductionLink productionLink && FindProductionTable(productionLink, out List<ModelObject> parents) is ProductionTable prodTable) {
            rows = prodTable.GetAllRecipes(productionLink.owner)
                .Select(e => (e, IsLinkParent(e, parents) ? parentLinks : otherLinks))
                .Concat(productionLink.owner.GetAllRecipes().Select(e => (e, childLinks)));
        }

        foreach ((RecipeRow row, Dictionary<IProductionLink, List<(RecipeRow row, float flow)>> relationLinks) in rows) {
            if (isPartOfCurrentLink(row)
                || isNotRelatedToCurrentLink(row)) {
                continue;
            }
            float localFlow = row.DetermineFlow(link.goods);

            if ((row.FindLink(link.goods, out IProductionLink? otherLink) && otherLink != link)) {
                relationLinks.TryAdd(otherLink, []); // Guarantee that the entry will exist, but don't modify it if it already does.
                table = relationLinks[otherLink];
            }
            else {
                table = unlinked;
            }

            table.Add((row, localFlow));
        }
        int color = 1;
        gui.spacing = 0.75f;
        if (childLinks.Values.Any(e => e.Count != 0)) {
            gui.BuildText(LSs.LinkSummaryChildLinks, Font.productionTableHeader);
            foreach (var relTable in childLinks.Values) {
                BuildFlow(gui, relTable, relTable.Sum(e => Math.Abs(e.flow)), false, color++);
            }
        }
        if (parentLinks.Values.Any(e => e.Count != 0)) {
            gui.BuildText(LSs.LinkSummaryParentLinks, Font.productionTableHeader);
            foreach (var relTable in parentLinks.Values) {
                BuildFlow(gui, relTable, relTable.Sum(e => Math.Abs(e.flow)), false, color++);
            }
        }
        if (otherLinks.Values.Any(e => e.Count != 0)) {
            gui.BuildText(LSs.LinkSummaryUnrelatedLinks, Font.productionTableHeader);
            foreach (var relTable in otherLinks.Values) {
                BuildFlow(gui, relTable, relTable.Sum(e => Math.Abs(e.flow)), false, color++);
            }
        }
        if (unlinked.Count != 0) {
            gui.BuildText(LSs.LinkSummaryUnlinked, Font.subheader);
            BuildFlow(gui, unlinked, 0, false);
        }
    }

    public static ProductionTable? FindProductionTable(ModelObject link, out List<ModelObject> parents) {
        ModelObject table = link;
        parents = [];
        while (table.ownerObject is not ProjectPage) {
            var t = table.ownerObject;
            if (t is null) {
                break;
            }
            table = t;
            if (t == table.ownerObject) {
                continue;
            }
            parents.Add(t);
        }
        return table as ProductionTable;
    }

    private bool isNotRelatedToCurrentLink(RecipeRow row) => (!row.Ingredients.Any(e => e.Goods == link.goods)
                        && !row.Products.Any(e => e.Goods == link.goods)
                        && !row.fuels.Contains(link.goods));
    private bool isPartOfCurrentLink(RecipeRow row) => link.capturedRecipes.Any(e => e.RecipeRow == row);

    private static bool CanShow(IProductionLink? link) => link is ProductionLink or GroupLink;

    private bool IsLinkParent(RecipeRow row, List<ModelObject> parents) => row.Ingredients.Select(e => e.Link)
        .Concat(row.Products.Select(e => e.Link))
        .Concat(row.FuelsInformation.Select(e => e.Link))
        .WhereNotNull()
        .Where(e => e.goods == link.goods)
        .Any(e => e.owner != null && parents.Contains(e.owner));

    public override void Build(ImGui gui) {
        BuildHeader(gui, LSs.LinkSummary);
        using (gui.EnterRow()) {
            gui.BuildText(LSs.LinkSummaryHeader, topOffset: 0.5f);
            _ = gui.BuildFactorioObjectButtonWithText(link.goods, tooltipOptions: DrawParentRecipes(link.owner, LSs.LinkSummaryLinkNestedUnder));
        }
        if (link is GroupLink groupLink) {
            gui.BuildGroupName(groupLink.group);
        }

        scrollArea.Build(gui);
        // The links of a group come from the recipes of its pages, so they cannot be removed.
        if (link is ProductionLink productionLink
            && gui.BuildButton(LSs.RemoveLink, productionLink.owner.allLinks.Contains(productionLink) ? SchemeColor.Primary : SchemeColor.Grey)) {

            DestroyLink(productionLink);
            Close();
        }
        if (gui.BuildButton(LSs.Done)) {
            Close();
        }
    }

    private void DestroyLink(ProductionLink link) {
        _ = link.owner.RecordUndo().links.Remove(link);
        link.owner.RebuildLinkMap();
        Rebuild();
    }

    protected override void ReturnPressed() => Close();

    private void BuildFlow(ImGui gui, List<(RecipeRow row, float flow)> list, float total, bool isLinkOutput, int colorIndex = 0) {
        gui.spacing = 0f;
        foreach (var (row, flow) in list) {
            string amount = DataUtils.FormatAmount(flow, unit);
            DrawBelowHeader tooltip = DrawParentRecipes(row.owner, LSs.LinkSummaryRecipeNestedUnder, link is GroupLink);
            if (gui.BuildFactorioObjectButtonWithText(row.recipe, amount, tooltipOptions: tooltip) == Click.Left) {
                // Find the corresponding links associated with the clicked recipe,
                IEnumerable<IObjectWithQuality<Goods>> goods = (isLinkOutput ? row.Products.Select(p => p.Goods) : row.Ingredients.Select(i => i.Goods))!;
                Dictionary<IObjectWithQuality<Goods>, IProductionLink> links = goods
                    .Select(goods => { row.FindLink(goods, out IProductionLink? link); return CanShow(link) ? link : null; })
                    .WhereNotNull()
                    .ToDictionary(x => x.goods);
                links.Remove(link.goods); // except the current one, only applicable for recipes like kovarex that have catalysts.

                // Jump to the only link, or offer a selection of links to inspect next.
                if (row.FindLink(link.goods, out IProductionLink? otherLink) && otherLink != link && CanShow(otherLink)) {
                    localNavigationHelper.NavigateTo(otherLink);
                }
                else if (links.Count == 1) {
                    localNavigationHelper.NavigateTo(links.First().Value);
                }
                else {
                    gui.ShowDropDown(drawLinks);
                }

                void drawLinks(ImGui gui) {
                    if (links.Count == 0) {
                        string text = isLinkOutput ? LSs.LinkSummaryNoProducts : LSs.LinkSummaryNoIngredients;
                        gui.BuildText(text, TextBlockDisplayStyle.ErrorText);
                    }
                    else {
                        IComparer<IObjectWithQuality<Goods>> comparer = DataUtils.DefaultOrdering;
                        if (isLinkOutput && row.recipe.mainProduct() is IObjectWithQuality<Goods> mainProduct) {
                            comparer = DataUtils.CustomFirstItemComparer(mainProduct, comparer);
                        }

                        string header = isLinkOutput ? LSs.LinkSummarySelectProduct : LSs.LinkSummarySelectIngredient;
                        ObjectSelectOptions<IObjectWithQuality<Goods>> options = new(header, comparer, int.MaxValue);
                        if (gui.BuildInlineObjectList(links.Keys, out IObjectWithQuality<Goods>? selected, options) && gui.CloseDropdown()) {
                            localNavigationHelper.NavigateTo(links[selected]);
                        }
                    }
                }
            }

            if (gui.isBuilding) {
                var lastRect = gui.lastRect;
                lastRect.Width *= Math.Abs(flow / total);
                gui.DrawRectangle(lastRect, GetFlowColor(colorIndex));
            }
        }
    }

    private static SchemeColor GetFlowColor(int colorIndex) {
        ArgumentOutOfRangeException.ThrowIfNegative(colorIndex);
        return (colorIndex % 7) switch {
            0 => SchemeColor.Primary,
            1 => SchemeColor.Secondary,
            2 => SchemeColor.Green,
            3 => SchemeColor.Magenta,
            4 => SchemeColor.Grey,
            5 => SchemeColor.TagColorRed,
            6 => SchemeColor.TagColorYellow,
            _ => throw new UnreachableException(),
        };
    }

    /// <summary>
    /// Returns a delegate that will be called when drawing <see cref="ObjectTooltip"/>, to provide nesting information when hovering recipes and links.
    /// </summary>
    /// <param name="table">The first table to consider when determining what recipe rows to report.</param>
    /// <param name="type">"link" or "recipe", for the text "This X is nested under:"</param>
    /// <param name="showPage">If <see langword="true"/>, also shows the page of <paramref name="table"/>, for a recipe of a group link.</param>
    /// <returns>A <see cref="DrawBelowHeader"/> that will draw the appropriate information when called.</returns>
    private static DrawBelowHeader DrawParentRecipes(ProductionTable? table, LocalizableString0 type, bool showPage = false) => gui => {
        // Collect the parent recipes (equivalently, the table headers of all tables that contain table)
        Stack<RecipeRow> parents = new();
        while (table?.owner is RecipeRow row) {
            parents.Push(row);
            table = row.owner;
        }

        if (showPage && table?.owner is ProjectPage page) {
            gui.BuildTextWithName(LSs.LinkSummaryRecipeOnPage, page.name);
        }

        if (parents.Count > 0) {
            gui.BuildText(type, TextBlockDisplayStyle.WrappedText);

            // Draw the parents with nesting
            float padding = 0.5f;
            while (parents.Count > 0) {
                IconDisplayStyle style = IconDisplayStyle.Default with { MilestoneDisplay = MilestoneDisplay.None };
                gui.BuildFactorioObjectButtonWithText(parents.Pop().recipe, iconDisplayStyle: style, indent: padding);
                padding += 0.5f;
            }
        }
    };

    /// <summary>
    /// Handle KeyDown event. 
    /// Forward to the NavigationHelper for navigation key handling.
    /// </summary>
    public override bool KeyDown(SDL.SDL_Keysym key) {
        if (localNavigationHelper.HandleKeyDownNavigation(key)) {
            return true;
        }
        return base.KeyDown(key);
    }

    [MemberNotNull(nameof(link), nameof(input), nameof(output))]
    private void CalculateFlow(IProductionLink link) {
        // BuildFlow calls this via localNavigationHelper.NavigateTo while iterating over one of these lists. We must create new lists rather than editing the existing ones.
        List<(RecipeRow row, float flow)> input = [], output = [];
        totalInput = totalOutput = 0;
        // A row with several fuels has a solver row for each fuel, so it can be captured more than once.
        foreach (RecipeRow recipe in link.capturedRecipes.Select(r => r.RecipeRow).WhereNotNull().Distinct()) {
            float localFlow = recipe.DetermineFlow(link.goods);
            if (localFlow > 0) {
                input.Add((recipe, localFlow));
                totalInput += localFlow;
            }
            else if (localFlow < 0) {
                output.Add((recipe, -localFlow));
                totalOutput -= localFlow;
            }
        }
        input.Sort(this);
        output.Sort(this);

        this.input = input;
        this.output = output;
        this.link = link;

        Rebuild();
        scrollArea.RebuildContents();
    }


    /// <summary>Shows the summary of <paramref name="link"/>, a link of a sheet or of a page group.</summary>
    public static void Show(IProductionLink link) => MainScreen.Instance.ShowPseudoScreen(new ProductionLinkSummaryScreen(link));

    public int Compare((RecipeRow row, float flow) x, (RecipeRow row, float flow) y) => y.flow.CompareTo(x.flow);
}
