using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using SDL2;
using Yafc.Blueprints;
using Yafc.Core;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;
using Yafc.Windows;

namespace Yafc;

public class ProductionTableView : ProjectPageView<ProductionTable> {
    private readonly FlatHierarchy<RecipeRow, ProductionTable> flatHierarchyBuilder;
    private readonly RecipeRowFocusManager _focusManager = new();
    /// <summary>The desired product whose overproduction limit gets the keyboard focus when it is drawn next (after "Set overproduction limit").</summary>
    private ProductionLink? overproductionLimitFocus;

    public override void SetModel(ProjectPage? page) {
        _focusManager.Clear();
        overproductionLimitFocus = null;
        base.SetModel(page);
    }

    public ProductionTableView() {
        DataGrid<RecipeRow> grid = new DataGrid<RecipeRow>(new RecipePadColumn(this), new RecipeColumn(this), new EntityColumn(this),
            new IngredientsColumn(this), new ProductsColumn(this), new ModulesColumn(this));

        flatHierarchyBuilder = new FlatHierarchy<RecipeRow, ProductionTable>(grid, BuildSummary,
            LSs.ProductionTableNestedGroup);
    }

    /// <param name="widthStorage">If not <see langword="null"/>, names an instance property in <see cref="Preferences"/> that will be used to store the width of this column.
    /// If the current value of the property is out of range, the initial width will be <paramref name="initialWidth"/>.</param>
    private abstract class ProductionTableDataColumn(ProductionTableView view, string header, float initialWidth, float minWidth = 0, float maxWidth = 0, bool hasMenu = true, string? widthStorage = null)
        : TextDataColumn<RecipeRow>(header, initialWidth, minWidth, maxWidth, hasMenu, widthStorage) {

        protected readonly ProductionTableView view = view;
    }

    private class RecipePadColumn(ProductionTableView view) : ProductionTableDataColumn(view, "", 3f, hasMenu: false) {
        public override void BuildHeader(ImGui gui) => view.BuildRangeAnalysisButton(gui);

        public override void BuildElement(ImGui gui, RecipeRow row) {
            gui.allocator = RectAllocator.Center;
            gui.spacing = 0f;

            if (row.subgroup != null) {
                if (gui.BuildButton(row.subgroup.expanded ? Icon.ChevronDown : Icon.ChevronRight)) {
                    if (InputSystem.Instance.control) {
                        toggleAll(!row.subgroup.expanded, view.model);
                    }
                    else {
                        row.subgroup.RecordChange().expanded = !row.subgroup.expanded;
                    }

                    view.flatHierarchyBuilder.SetData(view.model);
                }
            }

            if (row.warningFlags != 0) {
                bool isWarning = row.warningFlags > WarningFlags.MaximumForMessage;
                bool isError = row.warningFlags > WarningFlags.MaximumForWarning;
                ButtonEvent evt;

                if (isError) {
                    evt = gui.BuildIconButton(Icon.Error, SchemeColor.Background, SchemeColor.Error);
                }
                else if (isWarning) {
                    evt = gui.BuildIconButton(Icon.Warning, SchemeColor.Background, SchemeColor.WarningAlt);
                }
                else {
                    using (gui.EnterGroup(ImGuiUtils.DefaultIconPadding)) {
                        gui.BuildIcon(Icon.Help);
                    }

                    evt = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.Grey);
                }

                if (evt == ButtonEvent.MouseOver) {
                    gui.ShowTooltip(g => {
                        if (isError) {
                            g.boxColor = SchemeColor.Error;
                            g.textColor = SchemeColor.ErrorText;
                        }
                        else if (isWarning) {
                            g.boxColor = SchemeColor.WarningAlt;
                            g.textColor = SchemeColor.WarningText;
                        }
                        foreach (var (flag, key) in WarningsMeaning) {
                            if ((row.warningFlags & flag) != 0) {
                                g.BuildText(key, TextBlockDisplayStyle.WrappedText);
                            }
                        }
                    });
                }
                else if (evt == ButtonEvent.Click) {
                    if (row.warningFlags.HasFlag(WarningFlags.ReactorsNeighborsFromPrefs)) {
                        PreferencesScreen.ShowGeneral();
                    }
                    else if (row.warningFlags.HasFlag(WarningFlags.UselessQuality)) {
                        MainScreen.Instance.ShowPseudoScreen(new MilestonesPanel());
                    }
                    else if (row.warningFlags.HasFlag(WarningFlags.ExcessProductivity)) {
                        PreferencesScreen.ShowProgression();
                    }
                }
            }
            else {
                if (row.tag != 0) {
                    BuildRowMarker(gui, row);
                }
            }

            static void toggleAll(bool state, ProductionTable table) {
                foreach (var subgroup in table.recipes.Select(r => r.subgroup).WhereNotNull()) {
                    subgroup.RecordChange().expanded = state;
                    toggleAll(state, subgroup);
                }
            }
        }

        private static void BuildRowMarker(ImGui gui, RecipeRow row) {
            int markerId = row.tag;

            if (markerId < 0 || markerId >= tagIcons.Length) {
                markerId = 0;
            }

            var (icon, color) = tagIcons[markerId];
            gui.BuildIcon(icon, color: color);

            if (gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.BackgroundAlt)) {
                gui.ShowDropDown(imGui => DrawRecipeTagSelect(imGui, row));
            }
        }
    }

    private class RecipeColumn(ProductionTableView view) : ProductionTableDataColumn(view, LSs.ProductionTableHeaderRecipe, 13f, 13f, 30f, widthStorage: nameof(Preferences.recipeColumnWidth)) {
        private bool canPasteFromMenu;

        public override void BuildElement(ImGui gui, RecipeRow recipe) {
            gui.spacing = 0.5f;
            IFactorioObjectWrapper? display = (IFactorioObjectWrapper?)recipe.recipe ?? recipe.icon;
            ObjectTooltipOptions tooltip = new() { Hide = recipe.recipe == null };

            switch (gui.BuildFactorioObjectButton(display, ButtonDisplayStyle.ProductionTableUnscaled, tooltip)) {
                case Click.Left:
                    bool canPaste = recipe.subgroup != null && RecipeRowClipboard.CanPaste();

                    gui.ShowDropDown(delegate (ImGui imgui) {
                        DrawRecipeTagSelect(imgui, recipe);

                        if (recipe.subgroup != null && imgui.BuildSurfaceButton(recipe.subgroup.effectiveSurface, LSs.ProductionTableCraftHeader)
                            && imgui.CloseDropdown()) {

                            SelectSurfaceScreen.Show(recipe.subgroup.effectiveSurface, LSs.ClearChildSurfaceSelection,
                                result => recipe.subgroup.RecordUndo().selectedSurface = result);
                        }

                        if (recipe.recipe == null && imgui.BuildButton(LSs.EditPageProperties) && imgui.CloseDropdown()) {
                            HeaderRowSettingsPanel.Show(recipe);
                        }

                        if (recipe.subgroup == null && imgui.BuildButton(LSs.ProductionTableCreateNested) && imgui.CloseDropdown()) {
                            recipe.RecordUndo().subgroup = new ProductionTable(recipe);
                        }

                        if (recipe.subgroup != null && imgui.BuildButton(LSs.ProductionTableAddNestedProduct) && imgui.CloseDropdown()) {
                            AddDesiredProductAtLevel(recipe.subgroup);
                        }

                        if (recipe.subgroup != null) {
                            BuildRecipeButtons(imgui, recipe.subgroup);
                        }

                        if (recipe.subgroup != null && imgui.BuildButton(LSs.ProductionTableUnpackNested).WithTooltip(imgui, recipe.subgroup.expanded ? LSs.ProductionTableShortcutRightClick : LSs.ProductionTableShortcutExpandAndRightClick) && imgui.CloseDropdown()) {
                            unpackNestedTable();
                        }

                        if (recipe.subgroup != null && imgui.BuildButton(LSs.ShoppingList) && imgui.CloseDropdown()) {
                            view.BuildShoppingList(recipe);
                        }

                        if (imgui.BuildButton(LSs.ProductionTableCopyRow)
                            .WithTooltip(imgui, LSs.ProductionTableCopyRowHint.L(ImGuiUtils.ScanToString(SDL.SDL_Scancode.SDL_SCANCODE_C)))
                            && imgui.CloseDropdown()) {

                            view.CopyRecipe(recipe);
                        }

                        if (imgui.BuildButton(LSs.ProductionTableCutRow)
                            .WithTooltip(imgui, LSs.ProductionTableCutRowHint.L(ImGuiUtils.ScanToString(SDL.SDL_Scancode.SDL_SCANCODE_X)))
                            && imgui.CloseDropdown()) {

                            view.CutRecipe(recipe);
                        }

                        if (recipe.subgroup != null) {
                            BuildPasteButton(imgui, recipe.subgroup, canPaste);
                        }

                        if (recipe.recipe != null && imgui.BuildCheckBox(LSs.ProductionTableShowTotalIo, recipe.showTotalIO, out bool newShowTotalIO)) {
                            recipe.RecordUndo().showTotalIO = newShowTotalIO;
                        }

                        if (imgui.BuildCheckBox(LSs.Enabled, recipe.enabled, out bool newEnabled)) {
                            recipe.RecordUndo().enabled = newEnabled;
                        }

                        if (recipe.recipe != null) {
                            BuildFavorites(imgui, recipe.recipe.target, LSs.AddRecipeToFavorites);
                        }

                        if (recipe.subgroup != null && imgui.BuildRedButton(LSs.ProductionTableDeleteNested).WithTooltip(imgui, recipe.subgroup.expanded ? LSs.ProductionTableShortcutCollapseAndRightClick : LSs.ProductionTableShortcutRightClick) && imgui.CloseDropdown()) {
                            view.RemoveRecipe(recipe);
                        }

                        if (recipe.subgroup == null && imgui.BuildRedButton(LSs.ProductionTableDeleteRecipe).WithTooltip(imgui, LSs.ProductionTableShortcutRightClick) && imgui.CloseDropdown()) {
                            view.RemoveRecipe(recipe);
                        }
                    }, 25);
                    break;
                case Click.Right when recipe.subgroup?.expanded ?? false: // With expanded subgroup
                    unpackNestedTable();
                    break;
                case Click.Right: // With collapsed or no subgroup
                    view.RemoveRecipe(recipe);
                    break;
            }

            if (!recipe.enabled) {
                gui.textColor = SchemeColor.BackgroundTextFaint;
            }
            else if (view.flatHierarchyBuilder.nextRowIsHighlighted) {
                gui.textColor = view.flatHierarchyBuilder.nextRowTextColor;
            }
            else {
                gui.textColor = recipe.hierarchyEnabled ? SchemeColor.BackgroundText : SchemeColor.BackgroundTextFaint;
            }

            gui.BuildText(recipe.recipe?.target.locName ?? recipe.description, recipe.recipe != null || recipe.isOverviewMode ? TextBlockDisplayStyle.WrappedText : TextBlockDisplayStyle.Default());

            void unpackNestedTable() {
                var evacuate = recipe.subgroup.recipes;
                _ = recipe.subgroup.RecordUndo();
                recipe.RecordUndo().subgroup = null;
                int index = recipe.owner.recipes.IndexOf(recipe);

                foreach (var evacRecipe in evacuate) {
                    evacRecipe.SetOwner(recipe.owner);
                }

                recipe.owner.RecordUndo().recipes.InsertRange(index + 1, evacuate);
            }
        }

        private static void RemoveZeroRecipes(ProductionTable productionTable) {
            _ = productionTable.RecordUndo().recipes.RemoveAll(x => x.subgroup == null && x.recipesPerSecond == 0);

            foreach (var recipe in productionTable.recipes) {
                if (recipe.subgroup != null) {
                    RemoveZeroRecipes(recipe.subgroup);
                }
            }
        }

        protected override void MenuOpening() => canPasteFromMenu = RecipeRowClipboard.CanPaste();

        public override void BuildMenu(ImGui gui) {
            var model = view.model;

            BuildRecipeButtons(gui, model);

            if (gui.BuildButton(LSs.ProductionTableRemoveZeroBuildingRecipes) && gui.CloseDropdown()) {
                RemoveZeroRecipes(model);
            }

            BuildPasteButton(gui, model, canPasteFromMenu);
            gui.BuildText(LSs.ProductionTableExportToBlueprint, TextBlockDisplayStyle.WrappedText);
            using (gui.EnterRow()) {
                gui.BuildText(LSs.ExportBlueprintAmountPer);

                if (gui.BuildLink(LSs.ExportBlueprintAmountPerSecond) && gui.CloseDropdown()) {
                    ExportIo(1f);
                }

                if (gui.BuildLink(LSs.ExportBlueprintAmountPerMinute) && gui.CloseDropdown()) {
                    ExportIo(60f);
                }

                if (gui.BuildLink(LSs.ExportBlueprintAmountPerHour) && gui.CloseDropdown()) {
                    ExportIo(3600f);
                }
            }

            if (gui.BuildRedButton(LSs.ProductionTableClearRecipes) && gui.CloseDropdown()) {
                view._focusManager.Clear();
                model.RecordUndo().recipes.Clear();
            }

            if (InputSystem.Instance.control && gui.BuildButton(LSs.ProductionTableAddAllRecipes) && gui.CloseDropdown()) {
                foreach (var recipe in Database.recipes.all) {
                    if (!recipe.IsAccessible()) {
                        continue;
                    }

                    foreach (var ingredient in recipe.ingredients) {
                        if (ingredient.goods.production.Length == 0) {
                            // 'goto' is a readable way to break out of a nested loop.
                            // See https://stackoverflow.com/questions/324831/breaking-out-of-a-nested-loop
                            goto goodsHaveNoProduction;
                        }
                    }

                    foreach (var quality in Database.qualities.all) {
                        foreach (var product in recipe.products) {
                            view.RebuildIf(model.CreateLink(product.goods.With(quality)));
                        }

                        model.AddRecipe(recipe.With(quality), DefaultVariantOrdering);
                    }
goodsHaveNoProduction:;
                }
            }
        }

        /// <summary>
        /// Build the "Add raw recipe" and "Add table header" buttons and handle their clicks.
        /// </summary>
        /// <param name="table">The table that will receive the new recipes or technologies, if any are selected</param>
        private static void BuildRecipeButtons(ImGui gui, ProductionTable table) {
            if (gui.BuildButton(LSs.ProductionTableAddRawRecipe).WithTooltip(gui, LSs.ProductionTableAddTechnologyHint) && gui.CloseDropdown()) {
                if (InputSystem.Instance.control) {
                    SelectMultiObjectPanel.Select(Database.technologies.all, new(LSs.ProductionTableAddTechnology, Multiple: true,
                        Checkmark: table.Contains, YellowMark: table.ContainsAnywhere),
                        r => table.AddRecipe(r.With(Quality.Normal), DefaultVariantOrdering));
                }
                else {
                    SelectMultiObjectPanel.SelectWithQuality(Database.recipes.explorable, new(LSs.ProductionTableAddRawRecipe, Multiple: true,
                        Checkmark: table.Contains, YellowMark: table.ContainsAnywhere, SelectedQuality: Quality.Normal),
                        r => table.AddRecipe(r, DefaultVariantOrdering));
                }
            }

            if (gui.BuildButton(LSs.ProductionTableAddTableHeader) && gui.CloseDropdown()) {
                HeaderRowSettingsPanel.Show(null, (description, icon) => {
                    RecipeRow newRow = new(table, null) {
                        description = description,
                        icon = icon,
                    };
                    newRow.subgroup = new(newRow);
                    table.RecordUndo().recipes.Add(newRow);
                });
            }
        }

        /// <summary>
        /// Build the "Paste" button and handle its click.
        /// </summary>
        /// <param name="table">The table that will receive the pasted row</param>
        /// <param name="canPaste">If <see langword="true"/>, there was a recipe row on the clipboard when the menu was opened, so the button is active</param>
        private void BuildPasteButton(ImGui gui, ProductionTable table, bool canPaste) {
            if (gui.BuildButton(LSs.ProductionTablePasteRow, active: canPaste)
                .WithTooltip(gui, LSs.ProductionTablePasteRowHint.L(ImGuiUtils.ScanToString(SDL.SDL_Scancode.SDL_SCANCODE_V)))
                && gui.CloseDropdown()) {

                view.PasteRecipe(table);
            }
        }

        private void ExportIo(float multiplier) {
            List<(IObjectWithQuality<Goods>, int)> goods = [];
            foreach (var link in view.model.allLinks) {
                int rounded = MathUtils.Round(link.amount * multiplier);

                if (rounded == 0) {
                    continue;
                }

                goods.Add((link.goods, rounded));
            }

            foreach (var flow in view.model.flow) {
                int rounded = MathUtils.Round(flow.amount * multiplier);

                if (rounded == 0) {
                    continue;
                }

                goods.Add((flow.goods, rounded));
            }
            _ = SDL.SDL_SetClipboardText(BlueprintUtilities.ExportConstantCombinators(
                view.projectPage!.name, // null-forgiving: An active view always has an active page.
                goods,
                format: BlueprintClipboardContext.RequestedFormat));
        }
    }

    private class EntityColumn(ProductionTableView view) : ProductionTableDataColumn(view, LSs.ProductionTableHeaderEntity, 8f) {
        public override void BuildElement(ImGui gui, RecipeRow recipe) {
            if (recipe.isOverviewMode || recipe.recipe is null) {
                return;
            }

            Click click;
            var rowMaximum = view.RowMaximum(recipe);
            float? designCount = rowMaximum?.maximum.design is double designRate ? recipe.BuildingCountAt(designRate) : null;

            using (var group = gui.EnterGroup(default, RectAllocator.Stretch, spacing: 0f)) {
                group.SetWidth(3f);
                if (recipe is { fixedBuildings: > 0, fixedFuel: false, fixedIngredient: null, fixedProduct: null, hierarchyEnabled: true }) {
                    DisplayAmount amount = recipe.fixedBuildings;
                    GoodsWithAmountEvent evt = gui.BuildFactorioObjectWithEditableAmount(recipe.entity, amount, ButtonDisplayStyle.ProductionTableUnscaled,
                        setKeyboardFocus: view._focusManager.ConsumeFocus(recipe, RecipeRowFocusTarget.FixedCount));

                    if (evt == GoodsWithAmountEvent.TextEditing && amount.Value >= 0) {
                        recipe.RecordUndo().fixedBuildings = amount.Value;
                    }

                    click = (Click)evt;
                }
                else {
                    click = gui.BuildFactorioObjectWithAmount(recipe.entity, view.MainAmount(recipe.buildingCount, designCount),
                        ButtonDisplayStyle.ProductionTableUnscaled, prefix: view.AmountPrefix(designCount));
                }

                if (rowMaximum is (RangeSizing sizing, RangeMaximum maximum)) {
                    view.BuildRangeMaximum(gui, recipe, sizing, recipe.buildingCount, designCount, recipe.BuildingCountAt(maximum.value), maximum,
                        UnitOfMeasure.None, false);
                }

                if (recipe.builtBuildings != null) {
                    DisplayAmount amount = recipe.builtBuildings.Value;

                    if (gui.BuildFloatInput(amount, TextBoxDisplayStyle.FactorioObjectInput with { ColorGroup = SchemeColorGroup.Grey }, view._focusManager.ConsumeFocus(recipe, RecipeRowFocusTarget.BuiltCount))
                        && amount.Value >= 0) {

                        recipe.RecordUndo().builtBuildings = (int)amount.Value;
                    }
                }
            }

            if (recipe.recipe?.target.crafters.Length is null or 0) {
                // ignore all clicks
            }
            else if (click == Click.Left) {
                ShowEntityDropdown(gui, recipe, view._focusManager);
            }
            else if (click == Click.Right) {
                // null-forgiving: We know recipe.recipe.crafters is not empty, so AutoSelect can't return null.
                EntityCrafter favoriteCrafter = recipe.recipe.target.crafters.AutoSelect(DataUtils.FavoriteCrafter)!;

                if (favoriteCrafter != null && recipe.entity?.target != favoriteCrafter) {
                    _ = recipe.RecordUndo();
                    recipe.entity = favoriteCrafter.With(recipe.entity?.quality ?? Quality.MaxAccessible);

                    if (!recipe.entity.target.energy.fuels.Contains(recipe.fuel?.target)) {
                        recipe.fuel = recipe.entity.target.energy.fuels.AutoSelect(DataUtils.FavoriteFuel).With(Quality.Normal);
                    }
                }
                else if (recipe.fixedBuildings > 0) {
                    recipe.RecordUndo().fixedBuildings = 0;
                    // Clear the keyboard focus: If we hide and then recreate the edit box without removing the focus, the UI system will restore the old value.
                    // (If the focus was on a text box we aren't hiding, other code also removes the focus.)
                    // To observe (prior to this fix), add a fixed or built count with a non-default value, clear it with right-click, and then click the "Set ... building count" button again.
                    // The old behavior is that the non-default value is restored.
                    InputSystem.Instance.currentKeyboardFocus?.FocusChanged(false);
                }
                else if (recipe.builtBuildings != null) {
                    recipe.RecordUndo().builtBuildings = null;
                    // Clear the keyboard focus: as above
                    InputSystem.Instance.currentKeyboardFocus?.FocusChanged(false);
                }
            }

            gui.AllocateSpacing(0.5f);
            if (recipe.fuel != Database.voidEnergy || recipe.entity == null || recipe.entity.target.energy.type != EntityEnergyType.Void) {
                var (fuel, fuelAmount, fuelLink, _) = recipe.FuelInformation;
                float? designFuel = rowMaximum?.maximum.design is double fuelRate ? recipe.FuelInformationAt(fuelRate).Amount : null;

                using (var group = gui.EnterGroup(default, RectAllocator.Stretch, spacing: 0f)) {
                    group.SetWidth(3f);
                    view.BuildGoodsIcon(gui, fuel, fuelLink, view.MainAmount(fuelAmount, designFuel), ProductDropdownType.Fuel, recipe, recipe.linkRoot,
                        HintLocations.OnProducingRecipes, amountPrefix: view.AmountPrefix(designFuel));

                    if (rowMaximum is (_, var maximum)) {
                        view.BuildRowGoodsMaximum(gui, recipe, rowMaximum, fuel, fuelAmount, designFuel, recipe.FuelInformationAt(maximum.value).Amount);
                    }
                }
            }
            else {
                if (recipe.recipe == Database.electricityGeneration && recipe.entity.target.factorioType is "solar-panel" or "lightning-attractor") {
                    BuildAccumulatorView(gui, recipe);
                }
            }
        }

        private void BuildAccumulatorView(ImGui gui, RecipeRow recipe) {
            var accumulator = recipe.GetVariant(Database.allAccumulators);
            Quality accumulatorQuality = recipe.GetVariant(Database.qualities.all.OrderBy(q => q.level).ToArray());
            float requiredAccumulators = RequiredAccumulators(recipe, recipe.buildingCount, accumulator, accumulatorQuality);
            IObjectWithQuality<Entity> accumulatorWithQuality = accumulator.With(accumulatorQuality);
            var rowMaximum = view.RowMaximum(recipe);
            float? designAccumulators = rowMaximum?.maximum.design is double designRate
                ? RequiredAccumulators(recipe, recipe.BuildingCountAt(designRate), accumulator, accumulatorQuality) : null;

            using (var group = gui.EnterGroup(default, RectAllocator.Stretch, spacing: 0f)) {
                group.SetWidth(3f);

                if (gui.BuildFactorioObjectWithAmount(accumulatorWithQuality, view.MainAmount(requiredAccumulators, designAccumulators),
                    ButtonDisplayStyle.ProductionTableUnscaled, prefix: view.AmountPrefix(designAccumulators)) == Click.Left) {

                    ShowAccumulatorDropdown(gui, recipe, accumulator, accumulatorQuality);
                }

                // The accumulators of the row depend only on its building count, so the worst case is the count at its worst building count.
                if (rowMaximum is (RangeSizing sizing, RangeMaximum maximum)) {
                    float worst = RequiredAccumulators(recipe, recipe.BuildingCountAt(maximum.value), accumulator, accumulatorQuality);
                    view.BuildRangeMaximum(gui, recipe, sizing, requiredAccumulators, designAccumulators, worst, maximum, UnitOfMeasure.None, false,
                        LSs.RangeAnalysisMaximumAccumulatorsHint);
                }
            }
        }

        /// <summary>
        /// Returns the number of accumulators that a row of solar panels or lightning attractors needs with the given number of buildings.
        /// </summary>
        private static float RequiredAccumulators(RecipeRow recipe, float buildingCount, EntityAccumulator accumulator, Quality accumulatorQuality) {
            float requiredAccumulators = 0;
            if (recipe.entity?.target.factorioType == "solar-panel") {
                float requiredMj = recipe.entity?.GetCraftingSpeed() * buildingCount * (70 / 0.7f) ?? 0; // 70 seconds of charge time to last through the night
                requiredAccumulators = requiredMj / accumulator.AccumulatorCapacity(accumulatorQuality);
            }
            else if (recipe.entity is IObjectWithQuality<EntityAttractor> attractor) {
                // Model the storm as rising from 0% to 100% over 30 seconds, staying at 100% for 24 seconds, and decaying over 30 seconds.
                // I adjusted these until the right answers came out of my Excel model.
                // TODO(multi-planet): Adjust these numbers based on day length.
                const int stormRiseTicks = 30 * 60, stormPlateauTicks = 24 * 60, stormFallTicks = 30 * 60;
                const int stormTotalTicks = stormRiseTicks + stormPlateauTicks + stormFallTicks;

                // Don't try to model the storm with less than 1 attractor (6 lightning strikes for a normal rod)
                float stormMjPerTick = attractor.StormPotentialPerTick() * (buildingCount < 1 ? 1 : buildingCount);
                // TODO(multi-planet): Use the appropriate LightningPrototype::energy instead of hardcoding the 1000 of Fulgoran lightning.
                // Tick numbers will be wrong if the first and last strike don't happen in the rise and fall periods. This is okay because
                // a single normal rod has the first strike at 23 seconds, and the _second_ at 32.
                float totalStormEnergy = stormMjPerTick * 3 * 60 * 60 /*TODO(multi-planet): ticks per day*/ * 0.3f;
                float lostStormEnergy = totalStormEnergy % 1000;
                float firstStrikeTick = (MathF.Sqrt(1 + 8 * 1000 * stormRiseTicks / stormMjPerTick) + 1) / 2;
                float lastStrikeTick = stormTotalTicks - (MathF.Sqrt(1 + 8 * lostStormEnergy * stormFallTicks / stormMjPerTick) + 1) / 2;
                int strikeCount = (int)(totalStormEnergy / 1000);

                float requiredPower = attractor.GetCraftingSpeed() * buildingCount;

                // Two different conditions need to be tested here. The first test is for capacity when discharging: the accumulators must have
                // a capacity of requiredPower * timeBetween(lastStrikeDischarged, firstStrike + 1 day)
                // As simplifying assumptions for this calculation, (1) the accumulators are fully charged when the last strike hits, and
                // (2) the attractor's internal buffer is empty when the last strike hits.
                // If incorrect, these cause errors in opposite directions.
                float lastStrikeDrainedTick = lastStrikeTick + 1000 * attractor.GetAttractorEfficiency() / (requiredPower + attractor.target.drain) * 60;
                float requiredTicks = 3 * 60 * 60 /*TODO(multi-planet): ticks per day*/ - lastStrikeDrainedTick + firstStrikeTick;
                float requiredMj = requiredPower * requiredTicks / 60;

                // The second test is for capacity when charging: The accumulators must draw at least requiredMj out of the attractors.
                // Solve: chargeTimePerStrike = 1000MJ * effectiveness / (150MW + chargePower + requiredPower)
                // And: chargePower * chargeTimePerStrike * #strikes - requiredPower * nonStrikeStormTime = requiredMj
                // Not fun (see Fulgora lightning model.md), but the result is:
                float stormLengthSeconds = (lastStrikeDrainedTick - firstStrikeTick) / 60;
                float stormEnergy = 1000 * attractor.GetAttractorEfficiency() * strikeCount;
                float numerator = requiredMj * attractor.target.drain + requiredPower * (requiredMj + stormLengthSeconds * (attractor.target.drain + requiredPower) - stormEnergy);
                float denominator = stormEnergy - requiredPower * stormLengthSeconds - requiredMj;
                float requiredChargeMw = numerator / denominator;

                requiredAccumulators = Math.Max(requiredMj / accumulator.AccumulatorCapacity(accumulatorQuality),
                    requiredChargeMw / accumulator.Power(accumulatorQuality));
            }

            return requiredAccumulators;
        }

        private static void ShowAccumulatorDropdown(ImGui gui, RecipeRow recipe, Entity currentAccumulator, Quality accumulatorQuality) {
            QualitySelectOptions<EntityAccumulator> options = new(LSs.ProductionTableSelectAccumulator, ExtraText: extraText) { SelectedQuality = accumulatorQuality };
            options.SelectedQualitiesChanged += gui => {
                gui.CloseDropdown();
                recipe.RecordUndo().ChangeVariant(accumulatorQuality, options.SelectedQuality);
            };
            gui.BuildObjectQualitySelectDropDown(Database.allAccumulators,
                newAccumulator => recipe.RecordUndo().ChangeVariant(currentAccumulator, newAccumulator.target),
                options);

            string extraText(EntityAccumulator x) => DataUtils.FormatAmount(x.AccumulatorCapacity(accumulatorQuality), UnitOfMeasure.Megajoule);
        }

        private static void ShowEntityDropdown(ImGui gui, RecipeRow recipe, RecipeRowFocusManager focusManager) {
            Quality quality = recipe.entity?.quality ?? Quality.Normal;

            QualitySelectOptions<EntityCrafter> options = null!;
            options = new(LSs.ProductionTableSelectCraftingEntity, DataUtils.FavoriteCrafter, ExtraText: extraText) { SelectedQuality = quality };
            string extraText(EntityCrafter x) => DataUtils.FormatAmount(x.CraftingSpeed(options.SelectedQuality!), UnitOfMeasure.Percent);

            if (recipe.entity != null) {
                options.SelectedQualitiesChanged += gui => {
                    _ = gui.CloseDropdown();
                    recipe.RecordUndo().entity = recipe.entity.With(options.SelectedQuality);
                };
            }

            gui.ShowDropDown(gui => {
                EntityCrafter? favoriteCrafter = recipe.recipe!.target.crafters.AutoSelect(DataUtils.FavoriteCrafter);
                if (favoriteCrafter == recipe.entity?.target) { favoriteCrafter = null; }
                bool willResetFixed = favoriteCrafter == null, willResetBuilt = willResetFixed && recipe.fixedBuildings == 0;

                gui.BuildInlineObjectListAndButton(recipe.recipe.target.crafters, sel => {
                    if (recipe.entity?.target == sel) {
                        return;
                    }

                    _ = recipe.RecordUndo();
                    recipe.entity = sel.With(options.SelectedQuality);
                    if (!sel.energy.fuels.Contains(recipe.fuel?.target)) {
                        recipe.fuel = recipe.entity.target.energy.fuels.AutoSelect(DataUtils.FavoriteFuel).With(Quality.Normal);
                    }
                }, options);

                gui.AllocateSpacing(0.5f);

                if (recipe.fixedBuildings > 0f && (recipe.fixedFuel || recipe.fixedIngredient != null || recipe.fixedProduct != null || !recipe.hierarchyEnabled)) {
                    ButtonEvent evt = gui.BuildButton(LSs.ProductionTableClearFixedMultiplier);
                    if (willResetFixed) {
                        _ = evt.WithTooltip(gui, LSs.ProductionTableShortcutRightClick);
                    }
                    if (evt && gui.CloseDropdown()) {
                        recipe.RecordUndo().fixedBuildings = 0f;
                    }
                }

                if (recipe.hierarchyEnabled) {
                    using (gui.EnterRowWithHelpIcon(LSs.ProductionTableFixedBuildingsHint)) {
                        gui.allocator = RectAllocator.RemainingRow;
                        if (recipe.fixedBuildings > 0f && !recipe.fixedFuel && recipe.fixedIngredient == null && recipe.fixedProduct == null) {
                            ButtonEvent evt = gui.BuildButton(LSs.ProductionTableClearFixedBuildingCount);

                            if (willResetFixed) {
                                _ = evt.WithTooltip(gui, LSs.ProductionTableShortcutRightClick);
                            }

                            if (evt && gui.CloseDropdown()) {
                                recipe.RecordUndo().fixedBuildings = 0f;
                            }
                        }
                        else if (gui.BuildButton(LSs.ProductionTableSetFixedBuildingCount) && gui.CloseDropdown()) {
                            recipe.RecordUndo().fixedBuildings = recipe.buildingCount <= 0f ? 1f : recipe.buildingCount;
                            recipe.fixedFuel = false;
                            recipe.fixedIngredient = null;
                            recipe.fixedProduct = null;
                            focusManager.RequestFocus(recipe, RecipeRowFocusTarget.FixedCount);
                        }
                    }
                }

                using (gui.EnterRowWithHelpIcon(LSs.ProductionTableBuiltBuildingCountHint)) {
                    gui.allocator = RectAllocator.RemainingRow;

                    if (recipe.builtBuildings != null) {
                        ButtonEvent evt = gui.BuildButton(LSs.ProductionTableClearBuiltBuildingCount);

                        if (willResetBuilt) {
                            _ = evt.WithTooltip(gui, LSs.ProductionTableShortcutRightClick);
                        }

                        if (evt && gui.CloseDropdown()) {
                            recipe.RecordUndo().builtBuildings = null;
                        }
                    }
                    else if (gui.BuildButton(LSs.ProductionTableSetBuiltBuildingCount) && gui.CloseDropdown()) {
                        recipe.RecordUndo().builtBuildings = Math.Max(0, Convert.ToInt32(Math.Ceiling(recipe.buildingCount)));
                        focusManager.RequestFocus(recipe, RecipeRowFocusTarget.BuiltCount);
                    }
                }

                if (recipe.entity != null) {
                    using (gui.EnterRowWithHelpIcon(LSs.ProductionTableGenerateBuildingBlueprintHint)) {
                        gui.allocator = RectAllocator.RemainingRow;

                        if (gui.BuildButton(LSs.ProductionTableGenerateBuildingBlueprint) && gui.CloseDropdown()) {
                            BlueprintEntity entity = new BlueprintEntity { index = 1, name = recipe.entity.target.name };

                            if (!recipe.recipe.Is<Mechanics>()) {
                                entity.recipe = recipe.recipe.target.name;
                                entity.recipe_quality = recipe.recipe.quality.name;
                            }

                            var modules = recipe.usedModules.modules;

                            int idx = 0;
                            foreach (var (module, count, beacon) in modules) {
                                if (!beacon) {
                                    BlueprintItem item = new BlueprintItem {
                                        item = module.target.name,
                                        count = count,
                                        id = { name = module.target.name, quality = module.quality.name }
                                    };
                                    item.items.inInventory.AddRange(Enumerable.Range(idx, count).Select(i => new BlueprintInventoryItem { inventory = recipe.entity.target.BlueprintModuleInventory, stack = i }));
                                    entity.items.Add(item);
                                    idx += count;
                                }
                            }

                            if (Preferences.Instance.exportEntitiesWithFuelFilter && recipe.fuel is not null && !recipe.fuel.target.isPower) {
                                entity.SetFuel(recipe.fuel.target.name, recipe.fuel.quality.name);
                            }

                            BlueprintString bp = new BlueprintString(recipe.recipe.target.locName) { blueprint = { entities = { entity } } };
                            BlueprintFormat bpFormat = BlueprintClipboardContext.RequestedFormat;
                            _ = SDL.SDL_SetClipboardText(bp.ToBpString(bpFormat));
                        }
                    }

                    if (recipe.recipe.target.crafters.Length > 1) {
                        BuildFavorites(gui, recipe.entity.target, LSs.ProductionTableAddBuildingToFavorites);
                    }
                }
            });
        }

        public override void BuildMenu(ImGui gui) {
            if (gui.BuildButton(LSs.ProductionTableMassSetAssembler) && gui.CloseDropdown()) {
                SelectSingleObjectPanel.Select(Database.allCrafters, new(LSs.ProductionTableMassSetAssembler, DataUtils.FavoriteCrafter), set => {
                    DataUtils.FavoriteCrafter.AddToFavorite(set, 10);

                    foreach (var recipe in view.GetRecipesRecursive()) {
                        if (recipe.recipe?.target.crafters.Contains(set) ?? false) {
                            _ = recipe.RecordUndo();
                            recipe.entity = set.With(recipe.entity?.quality ?? Quality.Normal);

                            if (!set.energy.fuels.Contains(recipe.fuel?.target)) {
                                recipe.fuel = recipe.entity.target.energy.fuels.AutoSelect(DataUtils.FavoriteFuel).With(Quality.Normal);
                            }
                        }
                    }
                });
            }

            QualitySelectOptions<FactorioObject> options = new(null) { QualityHeader = LSs.ProductionTableMassSetQuality, SelectedQuality = null };
            if (gui.BuildQualityList(options) && gui.CloseDropdown()) {
                foreach (RecipeRow recipe in view.GetRecipesRecursive()) {
                    // null-forgiving: When options.Multiple is false and BuildQualityList returns true, SelectedQuality is not null.
                    recipe.RecordUndo().entity = recipe.entity?.With(options.SelectedQuality!);
                }
            }

            if (gui.BuildButton(LSs.ProductionTableMassSetFuel) && gui.CloseDropdown()) {
                SelectSingleObjectPanel.SelectWithQuality(Database.goods.all.Where(x => x.fuelValue > 0), new(LSs.ProductionTableMassSetFuel, DataUtils.FavoriteFuel), set => {
                    DataUtils.FavoriteFuel.AddToFavorite(set.target, 10);

                    foreach (var recipe in view.GetRecipesRecursive()) {
                        if (recipe.entity != null && recipe.entity.target.energy.fuels.Contains(set.target)) {
                            recipe.RecordUndo().fuel = set;
                        }
                    }
                });
            }

            if (gui.BuildButton(LSs.ShoppingList) && gui.CloseDropdown()) {
                view.BuildShoppingList(null);
            }

            if (gui.BuildButton(LSs.ProductionTableExportEntitiesToBlueprint) && gui.CloseDropdown()) {
                bool includeFuel = Preferences.Instance.exportEntitiesWithFuelFilter;
                var uniqueEntites = view
                    .GetRecipesRecursive()
                    .DistinctBy(row => (row.entity, row.recipe, includeFuel ? row.fuel : null));

                _ = SDL.SDL_SetClipboardText(BlueprintUtilities.ExportRecipiesAsBlueprint(
                    view.projectPage!.name, // null-forgiving: An active view always has an active page.
                    uniqueEntites,
                    includeFuel,
                    format: BlueprintClipboardContext.RequestedFormat));
            }
        }
    }

    private class IngredientsColumn(ProductionTableView view) : ProductionTableDataColumn(view, LSs.ProductionTableHeaderIngredients, 32f, 16f, 100f, hasMenu: false, nameof(Preferences.ingredientsColumWidth)) {
        public override void BuildElement(ImGui gui, RecipeRow recipe) {
            var grid = gui.EnterInlineGrid(3f, 1f);

            if (recipe.isOverviewMode) {
                view.BuildTableIngredients(gui, recipe.subgroup, recipe.owner, ref grid);
            }
            else if (recipe.recipe != null) {
                var rowMaximum = view.RowMaximum(recipe);
                using var maxima = rowMaximum is (_, var maximum) ? recipe.IngredientsAt(maximum.value).GetEnumerator() : null;
                using var designs = rowMaximum?.maximum.design is double designRate ? recipe.IngredientsAt(designRate).GetEnumerator() : null;

                foreach (var (goods, amount, link, variants) in recipe.Ingredients) {
                    grid.Next();
                    float? design = designs?.MoveNext() == true ? designs.Current.Amount : null;
                    view.BuildGoodsIcon(gui, goods, link, view.MainAmount(amount, design), ProductDropdownType.Ingredient, recipe, recipe.linkRoot,
                        HintLocations.OnProducingRecipes, variants, amountPrefix: view.AmountPrefix(design));

                    if (maxima?.MoveNext() == true) {
                        view.BuildRowGoodsMaximum(gui, recipe, rowMaximum, goods, amount, design, maxima.Current.Amount);
                    }
                }
            }
            grid.Dispose();
        }
    }

    private class ProductsColumn(ProductionTableView view) : ProductionTableDataColumn(view, LSs.ProductionTableHeaderProducts, 12f, 10f, 70f, hasMenu: false, nameof(Preferences.productsColumWidth)) {
        public override void BuildElement(ImGui gui, RecipeRow recipe) {
            var grid = gui.EnterInlineGrid(3f, 1f);
            if (recipe.isOverviewMode) {
                view.BuildTableProducts(gui, recipe.subgroup, recipe.owner, ref grid, false);
            }
            else if (recipe.recipe != null) {
                var rowMaximum = view.RowMaximum(recipe);
                using var maxima = rowMaximum is (_, var maximum) ? recipe.ProductsAt(maximum.value).GetEnumerator() : null;
                using var designs = rowMaximum?.maximum.design is double designRate ? recipe.ProductsAt(designRate).GetEnumerator() : null;

                foreach (var (goods, amount, link, percentSpoiled) in recipe.Products) {
                    grid.Next();
                    float? design = designs?.MoveNext() == true ? designs.Current.Amount : null;
                    float main = view.MainAmount(amount, design);
                    // Spoilage only makes sense for perishable products; non-spoilable items have no freshness to report.
                    if (goods?.target is not Item { spoilResult: not null }) {
                        view.BuildGoodsIcon(gui, goods, link, main, ProductDropdownType.Product, recipe, recipe.linkRoot, HintLocations.OnConsumingRecipes, amountPrefix: view.AmountPrefix(design));
                    }
                    else if (recipe.recipe.target is Recipe { preserveProducts: true }) {
                        view.BuildGoodsIcon(gui, goods, link, main, ProductDropdownType.Product, recipe, recipe.linkRoot, new() {
                            HintLocations = HintLocations.OnConsumingRecipes,
                            ExtraSpoilInformation = gui => gui.BuildText(LSs.ProductionTableOutputPreservedInMachine, TextBlockDisplayStyle.WrappedText)
                        }, amountPrefix: view.AmountPrefix(design));
                    }
                    else if (percentSpoiled == null) {
                        view.BuildGoodsIcon(gui, goods, link, main, ProductDropdownType.Product, recipe, recipe.linkRoot, HintLocations.OnConsumingRecipes, amountPrefix: view.AmountPrefix(design));
                    }
                    else if (percentSpoiled == 0) {
                        view.BuildGoodsIcon(gui, goods, link, main, ProductDropdownType.Product, recipe, recipe.linkRoot,
                            new() { HintLocations = HintLocations.OnConsumingRecipes, ExtraSpoilInformation = gui => gui.BuildText(LSs.ProductionTableOutputAlwaysFresh) }, amountPrefix: view.AmountPrefix(design));
                    }
                    else {
                        view.BuildGoodsIcon(gui, goods, link, main, ProductDropdownType.Product, recipe, recipe.linkRoot, new() {
                            HintLocations = HintLocations.OnConsumingRecipes,
                            ExtraSpoilInformation = gui => gui.BuildText(LSs.ProductionTableOutputFixedSpoilage.L(DataUtils.FormatAmount(percentSpoiled.Value, UnitOfMeasure.Percent)))
                        }, amountPrefix: view.AmountPrefix(design));
                    }

                    if (maxima?.MoveNext() == true) {
                        view.BuildRowGoodsMaximum(gui, recipe, rowMaximum, goods, amount, design, maxima.Current.Amount);
                    }
                }
            }
            grid.Dispose();
        }
    }

    private class ModulesColumn : ProductionTableDataColumn {
        private readonly VirtualScrollList<ProjectModuleTemplate> moduleTemplateList;
        private RecipeRow editingRecipeModules = null!; // null-forgiving: This is set as soon as we open a module dropdown.

        public ModulesColumn(ProductionTableView view) : base(view, LSs.ProductionTableHeaderModules, 10f, 7f, 16f, widthStorage: nameof(Preferences.modulesColumnWidth))
            => moduleTemplateList = new VirtualScrollList<ProjectModuleTemplate>(15f, new Vector2(20f, 2.5f), ModuleTemplateDrawer, collapsible: true);

        private void ModuleTemplateDrawer(ImGui gui, ProjectModuleTemplate element, int index) {
            var evt = gui.BuildContextMenuButton(element.name, icon: element.icon?.GetIcon() ?? default, disabled: !element.template.IsCompatibleWith(editingRecipeModules));

            if (evt == ButtonEvent.Click && gui.CloseDropdown()) {
                var copied = JsonUtils.Copy(element.template, editingRecipeModules, null);
                editingRecipeModules.RecordUndo().modules = copied;
                view.Rebuild();
            }
            else if (evt == ButtonEvent.MouseOver) {
                ShowModuleTemplateTooltip(gui, element.template);
            }
        }

        public override void BuildElement(ImGui gui, RecipeRow recipe) {
            if (recipe.isOverviewMode || recipe.recipe is null) {
                return;
            }

            if (recipe.entity == null || recipe.entity.target.allowedEffects == AllowedEffects.None || recipe.entity.target.allowedModuleCategories is []) {
                return;
            }

            using var grid = gui.EnterInlineGrid(3f);
            if (recipe.usedModules.modules is []) {
                drawItem(gui, null, 0);
            }
            else {
                bool wasBeacon = false;

                foreach (var (module, count, beacon) in recipe.usedModules.modules) {
                    if (beacon && !wasBeacon) {
                        wasBeacon = true;

                        if (recipe.usedModules.beacon != null) {
                            drawItem(gui, recipe.usedModules.beacon, recipe.usedModules.beaconCount);
                        }
                    }
                    drawItem(gui, module, count);
                }
            }

            void drawItem(ImGui gui, IObjectWithQuality<FactorioObject>? item, int count) {
                grid.Next();
                switch (gui.BuildFactorioObjectWithAmount(item, count, ButtonDisplayStyle.ProductionTableUnscaled)) {
                    case Click.Left:
                        ShowModuleDropDown(gui, recipe);
                        break;
                    case Click.Right when recipe.modules != null:
                        recipe.RecordUndo().RemoveFixedModules();
                        break;
                }
            }
        }

        private void ShowModuleTemplateTooltip(ImGui gui, ModuleTemplate template) => gui.ShowTooltip(imGui => {
            if (!template.IsCompatibleWith(editingRecipeModules)) {
                imGui.BuildText(LSs.ProductionTableModuleTemplateIncompatible, TextBlockDisplayStyle.WrappedText);
            }

            using var grid = imGui.EnterInlineGrid(3f, 1f);
            foreach (var module in template.list) {
                grid.Next();
                _ = imGui.BuildFactorioObjectWithAmount(module.module, module.fixedCount, ButtonDisplayStyle.ProductionTableUnscaled);
            }

            if (template.beacon != null) {
                grid.Next();
                _ = imGui.BuildFactorioObjectWithAmount(template.beacon, template.CalculateBeaconCount(), ButtonDisplayStyle.ProductionTableUnscaled);
                foreach (var module in template.beaconList) {
                    grid.Next();
                    _ = imGui.BuildFactorioObjectWithAmount(module.module, module.fixedCount, ButtonDisplayStyle.ProductionTableUnscaled);
                }
            }
        });

        private void ShowModuleDropDown(ImGui gui, RecipeRow recipe) {
            Module[] modules = [.. Database.allModules.Where(x => recipe.recipe.CanAcceptModule(x) && (recipe.entity?.target.CanAcceptModule(x.moduleSpecification) ?? false))];
            editingRecipeModules = recipe;
            moduleTemplateList.data = [.. Project.current.sharedModuleTemplates
                // null-forgiving: non-nullable collections are happy to report they don't contain null values.
                .Where(x => x.filterEntities.Count == 0 || x.filterEntities.Contains(recipe.entity?.target!))
                .OrderByDescending(x => x.template.IsCompatibleWith(recipe))];

            QualitySelectOptions<Module> options = new(LSs.ProductionTableSelectModules, DataUtils.FavoriteModule) { SelectedQuality = Quality.Normal };

            if (recipe.modules?.list.Count > 0) {
                options.SelectedQuality = recipe.modules.list[0].module.quality;
                options.SelectedQualitiesChanged += gui => {
                    _ = gui.CloseDropdown();
                    ModuleTemplateBuilder builder = recipe.modules.GetBuilder();
                    builder.list[0] = builder.list[0] with { module = builder.list[0].module.With(options.SelectedQuality) };
                    recipe.RecordUndo().modules = builder.Build(recipe);
                };
            }

            gui.ShowDropDown(dropGui => {
                if (recipe.modules != null && dropGui.BuildButton(LSs.ProductionTableUseDefaultModules).WithTooltip(dropGui, LSs.ProductionTableShortcutRightClick) && dropGui.CloseDropdown()) {
                    recipe.RemoveFixedModules();
                }

                if (recipe.entity?.target.moduleSlots > 0) {
                    dropGui.BuildInlineObjectListAndButton(modules, (Module m) => recipe.SetFixedModule(m.With(options.SelectedQuality)), options);
                }

                if (moduleTemplateList.data.Count > 0) {
                    dropGui.BuildText(LSs.ProductionTableUseModuleTemplate, Font.subheader);
                    moduleTemplateList.Build(dropGui);
                }
                if (dropGui.BuildButton(LSs.ProductionTableConfigureModuleTemplates) && dropGui.CloseDropdown()) {
                    ModuleTemplateConfiguration.Show();
                }

                if (dropGui.BuildButton(LSs.ProductionTableCustomizeModules) && dropGui.CloseDropdown()) {
                    ModuleCustomizationScreen.Show(recipe);
                }
            });
        }

        public override void BuildMenu(ImGui gui) {
            var model = view.model;

            gui.BuildText(LSs.ProductionTableAutoModules, Font.subheader);
            ModuleFillerParametersScreen.BuildSimple(gui, model.modules!); // null-forgiving: owner is a ProjectPage, so modules is not null.
            if (gui.BuildButton(LSs.ProductionTableModuleSettings) && gui.CloseDropdown()) {
                ModuleFillerParametersScreen.Show(model.modules!);
            }
        }
    }

    public static void BuildFavorites(ImGui imgui, FactorioObject? obj, LocalizableString0 prompt) {
        if (obj == null) {
            return;
        }

        bool isFavorite = Project.current.preferences.favorites.Contains(obj);
        using (imgui.EnterRow(0.5f, RectAllocator.LeftRow)) {
            imgui.BuildIcon(isFavorite ? Icon.StarFull : Icon.StarEmpty);
            imgui.RemainingRow().BuildText(isFavorite ? LSs.Favorite : prompt);
        }
        if (imgui.OnClick(imgui.lastRect)) {
            Project.current.preferences.ToggleFavorite(obj);
        }
    }

    public override float CalculateWidth() => flatHierarchyBuilder.width;

    public static void CreateProductionSheet() => ProjectPageSettingsPanel.ShowCreate(true, (name, icon, surface) => {
        var page = MainScreen.Instance.AddProjectPage(name, icon, typeof(ProductionTable), true, true);
        ((ProductionTable)(page.content)).selectedSurface = surface;
    });

    private static readonly IComparer<Goods> DefaultVariantOrdering =
        new DataUtils.FactorioObjectComparer<Goods>((x, y) => (y.ApproximateFlow() / MathF.Abs(y.Cost())).CompareTo(x.ApproximateFlow() / MathF.Abs(x.Cost())));

    private enum ProductDropdownType {
        DesiredProduct,
        Fuel,
        Ingredient,
        Product,
        DesiredIngredient,
    }

    private void RebuildIf(bool rebuild) {
        if (rebuild) {
            Rebuild();
        }
    }

    private static void CreateNewProductionTable(IObjectWithQuality<Goods> goods, float amount) {
        var page = MainScreen.Instance.AddProjectPage(goods.target.locName, goods.target, typeof(ProductionTable), true, false);
        ProductionTable content = (ProductionTable)page.content;
        ProductionLink link = new ProductionLink(content, goods) { amount = amount > 0 ? amount : 1 };
        content.links.Add(link);
        content.RebuildLinkMap();
    }

    /// <param name="recipe">If not <see langword="null"/>, the source icon for this dropdown is associated with this <see cref="RecipeRow"/>.
    /// If <see langword="null"/>, the icon is from a non-<see cref="RecipeRow"/> location, such as the desired products box or a collapsed
    /// sub-table.</param>
    /// <param name="variants">If not <see langword="null"/>, the fluid variants (temperatures) that are valid for this particular ingredient.
    /// This may exclude some fluid temperatures that aren't acceptable for the current <paramref name="recipe"/>. This is always
    /// <see cref="null"/> if the source icon is not directly owned by a <see cref="RecipeRow"/>.</param>
    private void OpenProductDropdown(ImGui targetGui, Rect rect, IObjectWithQuality<Goods> goods, float amount, IProductionLink? iLink,
        ProductDropdownType type, RecipeRow? recipe, ProductionTable context, Goods[]? variants = null) {

        if (InputSystem.Instance.control && InputSystem.Instance.shift) {
            var bestRecipe = goods.target.production
                // Only currently available recipes are considered.
                .Where(r => r.IsAccessible() && r.IsAutomatableWithCurrentMilestones())
                // Barreling recipes should be the last resort, so we sort them to the end. There's too many to weight them by cost.
                .OrderBy(r => r.name.Contains("barrel", StringComparison.OrdinalIgnoreCase))
                // Sort by recipe waste percentage, then cost at current milestones.
                .ThenBy(r => CostAnalysis.InstanceAtMilestones.recipeWastePercentage[r])
                .ThenBy(r => r.Cost(true))
                .FirstOrDefault();

            if (bestRecipe != null) {
                RebuildIf(context.CreateLink(goods));
                context.AddRecipe(bestRecipe.With(goods.quality), DefaultVariantOrdering);
            }
            return;
        }

        if (InputSystem.Instance.shift) {
            Project.current.preferences.SetSourceResource(goods.target, !goods.IsSourceResource());
            targetGui.Rebuild();
            return;
        }

        var comparer = DataUtils.GetRecipeComparerFor(goods.target);

        IObjectWithQuality<Goods>? selectedFuel = null;
        IObjectWithQuality<Goods>? spentFuel = null;

        async void addRecipe(RecipeOrTechnology rec) {
            IObjectWithQuality<RecipeOrTechnology> qualityRecipe = rec.With(goods.quality);
            RebuildIf(context.CreateLink(goods));

            if (!context.Contains(qualityRecipe) || (await MessageBox.Show(LSs.ProductionTableAlertRecipeExists,
                LSs.ProductionTableQueryAddCopy.L(rec.locName), LSs.ProductionTableAddCopy, LSs.Cancel)).GetValueOrDefault()) {

                context.AddRecipe(qualityRecipe, DefaultVariantOrdering, selectedFuel, spentFuel);
            }
        }

        if (InputSystem.Instance.control) {
            bool isInput = type <= ProductDropdownType.Ingredient;
            var recipeList = isInput ? goods.target.production : goods.target.usages;

            if (recipeList.SelectSingle(out _) is Recipe selected) {
                addRecipe(selected);
                return;
            }
        }

        Recipe[] fuelUseList = [.. goods.target.fuelFor.OfType<EntityCrafter>()
            .SelectMany(e => e.recipes).OfType<Recipe>()
            .Distinct().OrderBy(e => e, DataUtils.DefaultRecipeOrdering)];

        Recipe[] spentFuelRecipes = [.. goods   .target.miscSources.OfType<Item>()
            .SelectMany(e => e.fuelFor.OfType<EntityCrafter>())
            .SelectMany(e => e.recipes).OfType<Recipe>()
            .Distinct().OrderBy(e => e, DataUtils.DefaultRecipeOrdering)];

        targetGui.ShowDropDown(rect, dropDownContent, new Padding(1f), 25f);

        void dropDownContent(ImGui gui) {
            if (type == ProductDropdownType.Fuel && recipe?.entity != null) {
                EntityEnergy? energy = recipe.entity.target.energy;

                if (energy == null || energy.fuels.Length == 0) {
                    gui.BuildText(LSs.ProductionTableAlertNoKnownFuels);
                }
                else if (energy.fuels.Length > 1 || energy.fuels[0] != recipe.fuel?.target) {
                    Func<Goods, string> fuelDisplayFunc = energy.type == EntityEnergyType.FluidHeat
                         ? g => DataUtils.FormatAmount(g.fluid?.heatValue ?? 0, UnitOfMeasure.Megajoule)
                         : g => DataUtils.FormatAmount(g.fuelValue, UnitOfMeasure.Megajoule);

                    BuildFavorites(gui, recipe.fuel!.target, LSs.ProductionTableAddFuelToFavorites);
                    gui.BuildInlineObjectListAndButton(energy.fuels, fuel => recipe.RecordUndo().fuel = fuel.With(Quality.Normal),
                        new ObjectSelectOptions<Goods>(LSs.ProductionTableSelectFuel, DataUtils.FavoriteFuel, ExtraText: fuelDisplayFunc));
                }
            }

            if (variants != null) {
                gui.BuildText(LSs.ProductionTableAcceptedFluids);
                using (var grid = gui.EnterInlineGrid(3f)) {
                    foreach (var variant in variants) {
                        grid.Next();

                        if (gui.BuildFactorioObjectButton(variant, ButtonDisplayStyle.ProductionTableScaled(variant == goods.target ? SchemeColor.Primary : SchemeColor.None),
                            tooltipOptions: HintLocations.OnProducingRecipes) == Click.Left && variant != goods.target) {

                            // null-forgiving: If variants is not null, neither is recipe: Only the call from BuildGoodsIcon sets variants,
                            // and the only call to BuildGoodsIcon that sets variants also sets recipe.
                            recipe!.RecordUndo().ChangeVariant(goods.target, variant);

                            if (recipe!.fixedIngredient == goods) {
                                // variants are always fluids, so all recipes take normal quality.
                                recipe.fixedIngredient = variant.With(Quality.Normal);
                            }

                            goods = variant.With(Quality.Normal);
                            comparer = DataUtils.GetRecipeComparerFor(goods.target);
                            if (recipe.FindLink(goods, out iLink) && iLink.flags.HasFlag(ProductionLink.Flags.HasProduction)) {
                                _ = gui.CloseDropdown();
                            }
                        }
                    }
                }

                gui.allocator = RectAllocator.Stretch;
            }

            if (iLink != null) {
                foreach (string warning in iLink.LinkWarnings) {
                    gui.BuildText(warning, TextBlockDisplayStyle.ErrorText);
                }
            }

            #region Recipe selection
            int numberOfShownRecipes = 0;

            Recipe[] allProduction = goods.target.production;

            if (goods == Database.science) {
                if (gui.BuildButton(LSs.ProductionTableAddTechnology) && gui.CloseDropdown()) {
                    SelectMultiObjectPanel.Select(Database.technologies.all, new(LSs.ProductionTableAddTechnology, Multiple: true, Checkmark: context.Contains, YellowMark: context.ContainsAnywhere),
                        r => context.AddRecipe(r.With(Quality.Normal), DefaultVariantOrdering));
                }
            }
            else if (type <= ProductDropdownType.Ingredient && allProduction.Length > 0) {
                gui.BuildInlineObjectListAndButton(allProduction, addRecipe, new(LSs.ProductionTableAddProductionRecipe, comparer, 6, true, context.Contains, context.ContainsAnywhere));
                numberOfShownRecipes += allProduction.Length;

                if (iLink == null) {
                    Rect iconRect = new Rect(gui.lastRect.Right - 2f, gui.lastRect.Top, 2f, 2f);
                    gui.DrawIcon(iconRect.Expand(-0.2f), Icon.OpenNew, gui.textColor);
                    var evt = gui.BuildButton(iconRect, SchemeColor.None, SchemeColor.Grey);

                    if (evt == ButtonEvent.Click && gui.CloseDropdown()) {
                        CreateNewProductionTable(goods, amount);
                    }
                    else if (evt == ButtonEvent.MouseOver) {
                        gui.ShowTooltip(iconRect, LSs.ProductionTableCreateTableFor.L(goods.target.locName));
                    }
                }
            }

            if (type <= ProductDropdownType.Ingredient && spentFuelRecipes.Length > 0) {
                gui.BuildInlineObjectListAndButton(
                    spentFuelRecipes,
                    (x) => { spentFuel = goods; addRecipe(x); },
                    new(LSs.ProductionTableProduceAsSpentFuel,
                    DataUtils.AlreadySortedRecipe,
                    3,
                    true,
                    context.Contains,
                    context.ContainsAnywhere));
                numberOfShownRecipes += spentFuelRecipes.Length;
            }

            if (type >= ProductDropdownType.Product && goods.target.usages.Length > 0) {
                gui.BuildInlineObjectListAndButton(
                    goods.target.usages,
                    addRecipe,
                    new(LSs.ProductionTableAddConsumptionRecipe,
                    DataUtils.DefaultRecipeOrdering,
                    6,
                    true,
                    context.Contains,
                    context.ContainsAnywhere));
                numberOfShownRecipes += goods.target.usages.Length;
            }

            if (type >= ProductDropdownType.Product && fuelUseList.Length > 0) {
                gui.BuildInlineObjectListAndButton(
                    fuelUseList,
                    (x) => { selectedFuel = goods; addRecipe(x); },
                    new(LSs.ProductionTableAddFuelUsage,
                    DataUtils.AlreadySortedRecipe,
                    6,
                    true,
                    context.Contains,
                    context.ContainsAnywhere));
                numberOfShownRecipes += fuelUseList.Length;
            }

            if (type >= ProductDropdownType.Product && Database.allSciencePacks.Contains(goods.target)
                && gui.BuildButton(LSs.ProductionTableAddConsumptionTechnology) && gui.CloseDropdown()) {
                // Select from the technologies that consume this science pack.
                SelectMultiObjectPanel.Select(Database.technologies.all.Where(t => t.ingredients.Select(i => i.goods).Contains(goods.target)),
                    new(LSs.ProductionTableAddTechnology, Multiple: true, Checkmark: context.Contains, YellowMark: context.ContainsAnywhere), addRecipe);
            }

            if (type >= ProductDropdownType.Product && allProduction.Length > 0) {
                gui.BuildInlineObjectListAndButton(allProduction, addRecipe, new(LSs.ProductionTableAddProductionRecipe, comparer, 1, true, context.Contains, context.ContainsAnywhere));
                numberOfShownRecipes += allProduction.Length;
            }

            if (numberOfShownRecipes > 1) {
                gui.BuildText(LSs.ProductionTableAddMultipleHint, TextBlockDisplayStyle.HintText);
            }
            #endregion

            #region Link management
            ProductionLink? link = iLink as ProductionLink;

            if (link != null && gui.BuildCheckBox(LSs.ProductionTableAllowOverproduction, link.algorithm == LinkAlgorithm.AllowOverProduction, out bool newValue)) {
                link.RecordUndo().algorithm = newValue ? LinkAlgorithm.AllowOverProduction : LinkAlgorithm.Match;
            }

            // The limit is shown and edited under the amount of the desired product; the menu only adds or removes it.
            if (type == ProductDropdownType.DesiredProduct && link != null && link.amount > 0) {
                if (link.overproductionLimit == null) {
                    if (gui.BuildButton(LSs.ProductionTableSetOverproductionLimit).WithTooltip(gui, OverproductionLimitHint(link))
                        && gui.CloseDropdown()) {

                        link.RecordUndo().overproductionLimit = link.amount;
                        overproductionLimitFocus = link;
                    }
                }
                else if (gui.BuildButton(LSs.ProductionTableClearOverproductionLimit) && gui.CloseDropdown()) {
                    link.RecordUndo().overproductionLimit = null;
                }
            }

            if (type == ProductDropdownType.DesiredProduct && link != null && link.owner == model && model.rangeAnalysisEnabled && link.amount > 0) {
                using (gui.EnterRowWithHelpIcon(LSs.RangeAnalysisMinimumHint)) {
                    gui.BuildText(LSs.RangeAnalysisMinimum, topOffset: 0.5f);
                    DisplayAmount minimum = new(link.rangeMin, goods.target.flowUnitOfMeasure);

                    if (gui.BuildFloatInput(minimum, TextBoxDisplayStyle.DefaultTextInput) && minimum.Value >= 0) {
                        link.RecordUndo().amountMin = Math.Min(minimum.Value, link.amount);
                        // Show the new value (formatted) at once, in this field and in the amount under the chest, not after the analysis.
                        gui.Rebuild();
                        targetGui.Rebuild();
                    }
                }

                using (gui.EnterRowWithHelpIcon(LSs.RangeAnalysisChestFullLoadSpeedHint)) {
                    gui.BuildText(LSs.RangeAnalysisFullLoadSpeed, topOffset: 0.5f);
                    string own = link.fullLoadSpeed is float speed ? DataUtils.FormatAmount(speed, UnitOfMeasure.Percent) : "";
                    string sheet = LSs.RangeAnalysisSheetValue.L(DataUtils.FormatAmount(model.fullLoadSpeed, UnitOfMeasure.Percent));

                    // An empty field returns to the sheet's value.
                    if (gui.BuildTextInput(own, out string newText, sheet, TextBoxDisplayStyle.DefaultTextInput, true)) {
                        if (string.IsNullOrWhiteSpace(newText)) {
                            link.RecordUndo().fullLoadSpeed = null;
                        }
                        else if (DataUtils.TryParseAmount(newText, out float newSpeed, UnitOfMeasure.Percent) && float.IsFinite(newSpeed)) {
                            link.RecordUndo().fullLoadSpeed = Math.Clamp(newSpeed, 0, 1);
                        }

                        gui.Rebuild(); // Show the new value (formatted, or the sheet's value) at once, not after the next solve.
                    }
                }

                // A chest with a fixed target (minimum = amount) is the same when full, so it has no scenarios of its own.
                if (link.rangeMin < link.amount) {
                    bool full = model.scenario?.IsFull(link) == true;

                    if (gui.BuildButton(full ? LSs.RangeAnalysisShowChestRequesting : LSs.RangeAnalysisShowChestFull)
                        .WithTooltip(gui, LSs.RangeAnalysisShowChestToggledHint) && gui.CloseDropdown()) {

                        model.ShowChestToggled(link);
                    }

                    // This chest alone: it requests its maximum while all other chests are full. When its full-load amount is below its maximum,
                    // this is one of the scenarios of the design values, and the button says that the chest is at its maximum. With one
                    // chest at 100%, it is the base scenario.
                    bool aboveFullLoad = link.rangeFullLoad < link.amount;

                    if ((aboveFullLoad || model.VariableChests().Skip(1).Any())
                        && gui.BuildButton(aboveFullLoad ? LSs.RangeAnalysisShowAtMaximum : LSs.RangeAnalysisShowAlone)
                            .WithTooltip(gui, aboveFullLoad ? LSs.RangeAnalysisShowAtMaximumHint : LSs.RangeAnalysisShowAloneHint) && gui.CloseDropdown()) {

                        model.ShowChestAlone(link);
                    }
                }
            }

            if (iLink != null && gui.BuildButton(LSs.ProductionTableViewLinkSummary) && gui.CloseDropdown()) {
                ProductionLinkSummaryScreen.Show(iLink.DisplayLink);
            }

            // In a deadlocked scenario, the explanation can start from any link that can carry its imbalance.
            if (iLink != null && model?.scenario is { imbalances.Count: > 0 } deadlocked && model.rangeAnalysis is RangeAnalysis analysis
                && gui.BuildButton(LSs.RangeAnalysisExplainFromLink).WithTooltip(gui, LSs.RangeAnalysisExplainFromLinkHint) && gui.CloseDropdown()) {

                DeadlockExplanationScreen.Show(analysis, deadlocked, iLink);
            }

            if (link != null && link.owner == context) {
                if (link.amount != 0) {
                    gui.BuildText(LSs.ProductionTableCannotUnlink.L(goods.target.locName), TextBlockDisplayStyle.WrappedText);
                }
                else {
                    gui.BuildText(LSs.ProductionTableCurrentlyLinked.L(goods.target.locName), TextBlockDisplayStyle.WrappedText);
                }

                if (type is ProductDropdownType.DesiredIngredient or ProductDropdownType.DesiredProduct) {
                    if (gui.BuildButton(LSs.ProductionTableRemoveDesiredProduct) && gui.CloseDropdown()) {
                        link.RecordUndo().amount = 0;
                    }

                    if (gui.BuildButton(LSs.ProductionTableRemoveAndUnlinkDesiredProduct).WithTooltip(gui, LSs.ProductionTableShortcutRightClick) && gui.CloseDropdown()) {
                        RebuildIf(link.Destroy());
                    }
                }
                else if (link.amount == 0 && gui.BuildButton(LSs.ProductionTableUnlink).WithTooltip(gui, LSs.ProductionTableShortcutRightClick) && gui.CloseDropdown()) {
                    RebuildIf(link.Destroy());
                }
            }
            else if (goods != null) {
                if (link != null) {
                    gui.BuildText(LSs.ProductionTableLinkedInParent.L(goods.target.locName), TextBlockDisplayStyle.WrappedText);
                }
                else if (iLink != null) {
                    string implicitLink = LSs.ProductionTableImplicitlyLinked.L(goods.target.locName, goods.quality.locName);
                    gui.BuildText(implicitLink, TextBlockDisplayStyle.WrappedText);
                    if (gui.BuildButton(LSs.ProductionTableCreateLink).WithTooltip(gui, LSs.ProductionTableShortcutRightClick) && gui.CloseDropdown()) {
                        RebuildIf(context.CreateLink(goods));
                    }
                }
                else if (goods.target.isLinkable) {
                    gui.BuildText(LSs.ProductionTableNotLinked.L(goods.target.locName), TextBlockDisplayStyle.WrappedText);
                    if (gui.BuildButton(LSs.ProductionTableCreateLink).WithTooltip(gui, LSs.ProductionTableShortcutRightClick) && gui.CloseDropdown()) {
                        RebuildIf(context.CreateLink(goods));
                    }
                }
            }
            #endregion

            #region Fixed production/consumption
            if (goods != null && recipe != null && recipe.hierarchyEnabled) {
                if (recipe.fixedBuildings == 0
                    || (type == ProductDropdownType.Fuel && !recipe.fixedFuel)
                    || (type == ProductDropdownType.Ingredient && recipe.fixedIngredient != goods)
                    || (type == ProductDropdownType.Product && recipe.fixedProduct != goods)) {
                    string? prompt = type switch {
                        ProductDropdownType.Fuel => LSs.ProductionTableSetFixedFuel,
                        ProductDropdownType.Ingredient => LSs.ProductionTableSetFixedIngredient,
                        ProductDropdownType.Product => LSs.ProductionTableSetFixedProduct,
                        _ => null
                    };
                    if (prompt != null) {
                        ButtonEvent evt;
                        if (recipe.fixedBuildings == 0) {
                            evt = gui.BuildButton(prompt);
                        }
                        else {
                            using (gui.EnterRowWithHelpIcon(LSs.ProductionTableSetFixedWillReplace)) {
                                gui.allocator = RectAllocator.RemainingRow;
                                evt = gui.BuildButton(prompt);
                            }
                        }
                        if (evt && gui.CloseDropdown()) {
                            recipe.RecordUndo().fixedBuildings = recipe.buildingCount <= 0 ? 1 : recipe.buildingCount;
                            switch (type) {
                                case ProductDropdownType.Fuel:
                                    recipe.fixedFuel = true;
                                    recipe.fixedIngredient = null;
                                    recipe.fixedProduct = null;
                                    break;
                                case ProductDropdownType.Ingredient:
                                    recipe.fixedFuel = false;
                                    recipe.fixedIngredient = goods;
                                    recipe.fixedProduct = null;
                                    break;
                                case ProductDropdownType.Product:
                                    recipe.fixedFuel = false;
                                    recipe.fixedIngredient = null;
                                    recipe.fixedProduct = goods;
                                    break;
                                default:
                                    break;
                            }
                            _focusManager.RequestFocus(recipe, RecipeRowFocusTarget.FixedCount);
                            targetGui.Rebuild();
                        }
                    }
                }

                if (recipe.fixedBuildings != 0
                    && ((type == ProductDropdownType.Fuel && recipe.fixedFuel)
                    || (type == ProductDropdownType.Ingredient && recipe.fixedIngredient == goods)
                    || (type == ProductDropdownType.Product && recipe.fixedProduct == goods))) {
                    string? prompt = type switch {
                        ProductDropdownType.Fuel => LSs.ProductionTableClearFixedFuel,
                        ProductDropdownType.Ingredient => LSs.ProductionTableClearFixedIngredient,
                        ProductDropdownType.Product => LSs.ProductionTableClearFixedProduct,
                        _ => null
                    };
                    if (prompt != null && gui.BuildButton(prompt) && gui.CloseDropdown()) {
                        recipe.RecordUndo().fixedBuildings = 0;
                    }
                    targetGui.Rebuild();
                }
            }
            #endregion

            if (goods is { target: Item item }) {
                BuildBeltInserterInfo(gui, item, amount, recipe?.buildingCount ?? 0);
            }
        }
    }

    public override void SetSearchQuery(SearchQuery query) {
        _ = model.Search(query);
        bodyContent.Rebuild();
    }

    private void DrawDesiredProduct(ImGui gui, ProductionLink element) {
        gui.allocator = RectAllocator.Stretch;
        gui.spacing = 0f;
        SchemeColor iconColor = SchemeColor.Primary;

        if (element.flags.HasFlags(ProductionLink.Flags.LinkNotMatched)) {
            if (element.linkFlow > element.amount && CheckPossibleOverproducing(element)) {
                // Actual overproduction occurred for this product
                iconColor = SchemeColor.Magenta;
            }
            else {
                // There is not enough production (most likely none at all, otherwise the analyzer will have a deadlock)
                iconColor = SchemeColor.Error;
            }
        }
        else if (TakesLimitedSurplus(element)) {
            iconColor = SchemeColor.Magenta;
        }

        ObjectTooltipOptions tooltipOptions = element.amount < 0 ? HintLocations.OnConsumingRecipes : HintLocations.OnProducingRecipes;
        if (element.LinkWarnings is IEnumerable<string> warnings) {
            tooltipOptions.DrawBelowHeader = gui => {
                foreach (string warning in warnings) {
                    gui.BuildText(warning, TextBlockDisplayStyle.ErrorText);
                }
            };
        }

        bool isChest = element.owner == model && model.rangeAnalysisEnabled && element.amount > 0;

        // A chest tells its surplus in its own notes (DrawChest).
        if (!isChest && element.surplus > 0) {
            string surplusNote = LSs.ProductionTableOverproductionTaken.L(DataUtils.FormatAmount(element.amount + element.surplus,
                element.goods.target.flowUnitOfMeasure));
            tooltipOptions.DrawBelowHeader += gui => gui.BuildText(surplusNote, TextBlockDisplayStyle.WrappedText);
        }

        if (isChest) {
            DrawChest(gui, element, ChestColor(element), tooltipOptions);
        }
        else {
            DisplayAmount amount = new(element.amount, element.goods.target.flowUnitOfMeasure);
            switch (gui.BuildFactorioObjectWithEditableAmount(element.goods, amount, ButtonDisplayStyle.ProductionTableScaled(iconColor), tooltipOptions: tooltipOptions)) {
                case GoodsWithAmountEvent.LeftButtonClick:
                    OpenProductDropdown(gui, gui.lastRect, element.goods, element.amount, element,
                        element.amount < 0 ? ProductDropdownType.DesiredIngredient : ProductDropdownType.DesiredProduct, null, element.owner);
                    break;
                case GoodsWithAmountEvent.RightButtonClick:
                    RebuildIf(element.Destroy());
                    break;
                case GoodsWithAmountEvent.TextEditing when amount.Value != 0:
                    element.RecordUndo().amount = amount.Value;
                    break;
            }
        }

        BuildOverproductionLimit(gui, element);
    }

    /// <summary>
    /// Builds the line "≤limit" under a desired product with an overproduction limit: a field that edits the limit (empty removes it). When the
    /// link allows overproduction, the limit is kept but has no effect, so the line is faint text, and its tooltip says why.
    /// </summary>
    private void BuildOverproductionLimit(ImGui gui, ProductionLink element) {
        if (element.overproductionLimit is not float limit || element.amount <= 0) {
            return;
        }

        UnitOfMeasure unit = element.goods.target.flowUnitOfMeasure;
        // A limit below the amount allows no surplus: the amount is the limit in effect.
        string text = "≤" + DataUtils.FormatAmount(MathF.Max(limit, element.amount), unit);
        string hint;

        if (element.algorithm == LinkAlgorithm.AllowOverProduction) {
            gui.BuildText(text, TextBlockDisplayStyle.Centered with { Color = SchemeColor.BackgroundTextFaint });
            hint = LSs.ProductionTableOverproductionLimitIgnored;
        }
        else {
            SetKeyboardFocus focus = SetKeyboardFocus.No;

            if (overproductionLimitFocus == element) {
                overproductionLimitFocus = null;
                focus = SetKeyboardFocus.Always;
            }

            TextBoxDisplayStyle style = TextBoxDisplayStyle.FactorioObjectInput with { ColorGroup = SchemeColorGroup.Grey };

            if (gui.BuildTextInput(text, out string newText, null, style, true, focus)) {
                string value = newText.Trim().TrimStart('≤', '<').Trim();

                if (value.Length == 0) {
                    element.RecordUndo().overproductionLimit = null;
                }
                else if (DataUtils.TryParseAmount(value, out float newLimit, unit) && float.IsFinite(newLimit) && newLimit >= 0) {
                    element.RecordUndo().overproductionLimit = newLimit;
                }
            }

            hint = OverproductionLimitHint(element);
        }

        if (element.algorithm == LinkAlgorithm.AllowOverProduction) {
            if (gui.ConsumeMouseOver(gui.lastRect, RenderingUtils.cursorArrow)) {
                gui.ShowTooltip(gui.lastRect, hint);
            }
        }
        else if (gui.action == ImGuiAction.Consumed && gui.IsMouseOver(gui.lastRect)) {
            // The field took the mouse movement over it (it consumes the event itself), so the tooltip follows it.
            gui.ShowTooltip(gui.lastRect, hint);
        }
    }

    /// <summary>
    /// Returns the explanation of the overproduction limit of a desired product. A chest of the range analysis mode that can be full (its minimum
    /// is below its maximum) also takes a surplus that is much cheaper than usual.
    /// </summary>
    private string OverproductionLimitHint(ProductionLink link)
        => link.owner == model && model.rangeAnalysisEnabled && link.rangeMin < link.amount ? LSs.ProductionTableOverproductionLimitChestHint
        : LSs.ProductionTableOverproductionLimitHint;

    /// <summary>
    /// Returns the color of a chest in the range analysis mode. The flags of a link compare its production with the amount of the nominal state,
    /// and a "≥" row whose production equals its amount can still be flagged (a degenerate basis), so the color compares the production with
    /// the amount of the shown state instead: red for an imbalance of the banner or a shortage, magenta for an overproduction of a "≥" chest
    /// (only above its maximum while it is not full, like the extra products) or a surplus up to the overproduction limit.
    /// </summary>
    private SchemeColor ChestColor(ProductionLink element) {
        if (!element.flags.HasFlags(ProductionLink.Flags.LinkNotMatched)) {
            return TakesLimitedSurplus(element) ? SchemeColor.Magenta : SchemeColor.Primary;
        }

        float shown = model.ShownAmount(element);
        float tolerance = 1e-6f * MathF.Max(1, element.amount);

        if (element.notMatchedFlow != 0 || element.linkFlow < shown - tolerance) {
            return SchemeColor.Error;
        }

        return (element.linkFlow > model.SummaryAmount(element) + tolerance && CheckPossibleOverproducing(element)) || TakesLimitedSurplus(element) ? SchemeColor.Magenta
            : SchemeColor.Primary;
    }

    /// <summary>
    /// Draws a desired product of the root table in the range analysis mode: an output chest with the range "min–max". In a chest
    /// scenario, a full chest shows its minimum in grey, and the chest at its maximum is green. The tooltip tells the full-load
    /// amount, the actual full-load speed of the sized sheet, and a surplus that the chest takes.
    /// </summary>
    private void DrawChest(ImGui gui, ProductionLink element, SchemeColor iconColor, ObjectTooltipOptions tooltipOptions) {
        UnitOfMeasure unit = element.goods.target.flowUnitOfMeasure;
        string text = DataUtils.FormatAmountRange(element.rangeMin, element.amount, unit);
        // A full chest or the chest at its maximum is colored, unless its link is unbalanced: then the red of the deadlock is more important.
        bool unbalanced = iconColor == SchemeColor.Error;
        List<string> notes = [];

        if (model.scenario?.IsFull(element) == true) {
            iconColor = unbalanced ? iconColor : SchemeColor.Grey;
            notes.Add(LSs.RangeAnalysisFullChest.L(DataUtils.FormatAmount(element.rangeMin, unit), DataUtils.FormatAmount(element.amount, unit)));
        }
        else if (model.scenario?.IsAtMax(element) == true) {
            iconColor = unbalanced ? iconColor : SchemeColor.Green;
            notes.Add(LSs.RangeAnalysisChestAtMax.L(DataUtils.FormatAmount(element.amount, unit), DataUtils.FormatAmount(element.rangeFullLoad, unit)));
        }
        else if (element.rangeFullLoad < element.amount) {
            notes.Add(LSs.RangeAnalysisFullLoadAmount.L(DataUtils.FormatAmount(element.rangeFullLoad, unit),
                DataUtils.FormatAmount(element.rangeFullLoadSpeed, UnitOfMeasure.Percent)));

            if (rangeSizing?.ActualFullLoadSpeed(element) is double actual) {
                float amount = element.rangeMin + ((float)actual * (element.amount - element.rangeMin));
                notes.Add(LSs.RangeAnalysisActualFullLoadAmount.L(DataUtils.FormatAmount(amount, unit), DataUtils.FormatAmount((float)actual, UnitOfMeasure.Percent)));
            }
        }

        if (element.surplus > 0) {
            // Up to its maximum, the chest only gets more within its range; above it (above the minimum of a full chest), the surplus of the
            // overproduction limit or the overproduction is named.
            float gets = model.ShownAmount(element) + element.surplus;
            float above = gets - model.SummaryAmount(element);
            string getsText = DataUtils.FormatAmount(gets, unit);

            if ((element.overproductionLimitInEffect != null || element.algorithm == LinkAlgorithm.AllowOverProduction)
                && above > 1e-6f * MathF.Max(1, element.amount)) {

                string aboveText = DataUtils.FormatAmount(above, unit);
                notes.Add(element.overproductionLimitInEffect != null ? LSs.RangeAnalysisChestSurplusAboveMax.L(getsText, aboveText)
                    : model.scenario?.IsFull(element) == true ? LSs.RangeAnalysisChestOverproductionAboveMin.L(getsText, aboveText)
                    : LSs.RangeAnalysisChestOverproductionAboveMax.L(getsText, aboveText));
            }
            else {
                notes.Add(LSs.RangeAnalysisChestSurplus.L(getsText));
            }
        }

        if (notes.Count > 0) {
            tooltipOptions.DrawBelowHeader += gui => {
                foreach (string note in notes) {
                    gui.BuildText(note, TextBlockDisplayStyle.WrappedText);
                }

                // A line separates the notes about the chest from the description of the item below them.
                Rect line = gui.AllocateRect(0f, 0.1f, RectAlignment.MiddleFullRow);

                if (gui.isBuilding) {
                    gui.DrawRectangle(line, SchemeColor.BackgroundTextFaint);
                }
            };
        }

        switch (gui.BuildFactorioObjectWithEditableText(element.goods, text, out string newText, ButtonDisplayStyle.ProductionTableScaled(iconColor),
            tooltipOptions)) {

            case GoodsWithAmountEvent.LeftButtonClick:
                OpenProductDropdown(gui, gui.lastRect, element.goods, element.amount, element, ProductDropdownType.DesiredProduct, null, element.owner);
                break;
            case GoodsWithAmountEvent.RightButtonClick:
                RebuildIf(element.Destroy());
                break;
            case GoodsWithAmountEvent.TextEditing when DataUtils.TryParseAmountRange(newText, out float? min, out float max, unit) && max != 0:
                // A single amount changes the maximum and keeps the minimum (limited to the new maximum).
                element.RecordUndo().amount = max;

                if (min != null || element.amountMin > max) {
                    element.amountMin = Math.Min(min ?? max, max);
                }

                break;
        }
    }

    /// <summary>
    /// Gets the sizing of the range analysis that the sheet shows, or <see langword="null"/>. While a new analysis runs after an edit and
    /// has no sizing yet, this is the sizing of the previous analysis, marked as running.
    /// </summary>
    private RangeSizing? rangeSizing => model.rangeAnalysisEnabled ? model.rangeAnalysis?.latestSizing : null;

    /// <summary>
    /// Returns the sizing and the largest recipes per second of a recipe row in the range analysis mode, or <see langword="null"/>.
    /// </summary>
    private (RangeSizing sizing, RangeMaximum maximum)? RowMaximum(RecipeRow recipe)
        => rangeSizing is RangeSizing sizing && sizing.RecipesPerSecond(recipe) is RangeMaximum maximum ? (sizing, maximum) : null;

    /// <summary>
    /// Builds the worst case under the amount of an ingredient, product or fuel of a recipe row (<see cref="BuildRangeMaximum"/>).
    /// </summary>
    /// <param name="shown">The amount in the plan that the sheet solved (the nominal state or a scenario).</param>
    /// <param name="design">The amount at the design recipes per second of the row, or <see langword="null"/>.</param>
    /// <param name="maximum">The amount at the largest recipes per second of the row.</param>
    private void BuildRowGoodsMaximum(ImGui gui, RecipeRow recipe, (RangeSizing sizing, RangeMaximum maximum)? rowMaximum, IObjectWithQuality<Goods>? goods, float shown,
        float? design, float maximum) {

        if (goods != null && rowMaximum is var (sizing, source)) {
            BuildRangeMaximum(gui, recipe, sizing, shown, design, maximum, source, goods.target.flowUnitOfMeasure, false);
        }
    }

    /// <summary>
    /// <see langword="true"/> if the sheet shows the design values of the range analysis as its main numbers, instead of the plan.
    /// </summary>
    private bool designView => model.showDesignValues && model.scenario == null && rangeSizing is { offersDesignView: true };

    /// <summary>Returns the main number of an amount: its design value in the design view, otherwise the amount of the plan.</summary>
    private float MainAmount(float shown, float? design) => designView && design is float value ? value : shown;

    /// <summary>Returns "~" for an amount that shows its design value (<see cref="MainAmount"/>), otherwise <see langword="null"/>.</summary>
    private string? AmountPrefix(float? design) => designView && design != null ? "~" : null;

    /// <summary>
    /// Returns <see langword="true"/> if a worst case is far above its design value: more than 1.5 times, and for counts (buildings,
    /// accumulators) only if the player would have to build one more; a worst case above a design value of 0 counts too, unless it is numerical
    /// noise.
    /// </summary>
    private static bool DeviatesFromDesign(float design, float maximum, UnitOfMeasure unit) {
        if (maximum <= design * 1.5f) {
            return false;
        }

        // A small margin, so that a count that is whole up to the precision of the solver does not round up.
        return unit == UnitOfMeasure.None ? MathF.Ceiling(maximum - 1e-4f) > MathF.Ceiling(design - 1e-4f) : maximum > MinimumShownMaximum;
    }

    /// <summary>
    /// Builds the line "^max" under an amount in the range analysis mode: the worst case found over the analysed chest states. The
    /// nominal view shows at least the shown amount, because the nominal state is one of the analysed states. A worst case above the shown
    /// amount is darker than one that equals it. The tooltip describes the value, and a click shows the state that needs it.
    /// </summary>
    /// <remarks>The marker is "^", because the default font (Roboto) has no arrows.</remarks>
    /// <param name="owner">The recipe row or the table that shows the amount. When the player clicks the worst case, it stays at the same place
    /// on the screen while the sheet switches to the state (<see cref="MaximumAnchor"/>).</param>
    /// <param name="sizing">The sizing that gives the value.</param>
    /// <param name="shown">The amount in the plan that the sheet solved: the nominal state or a scenario.</param>
    /// <param name="design">The design value of the amount, or <see langword="null"/> if it is not known.</param>
    /// <param name="maximum">The worst case.</param>
    /// <param name="source">The maximum of the analysis, with the state that produced it.</param>
    /// <param name="unit">The unit of the amounts.</param>
    /// <param name="isTotal"><see langword="true"/> if the amount is a total over rows, such as the flow of a table.</param>
    /// <param name="hint">If not <see langword="null"/>, a line of the tooltip that says how the worst case is computed.</param>
    /// <remarks>
    /// Outside a scenario, once the design values are known (also at 100%), the worst case is orange when it is far above the design value,
    /// and its tooltip gives the nominal and the design value.
    /// </remarks>
    private void BuildRangeMaximum(ImGui gui, object owner, RangeSizing sizing, float shown, float? design, float maximum, RangeMaximum source,
        UnitOfMeasure unit, bool isTotal, string? hint = null) {

        bool withDesign = model.scenario == null && design != null;
        float designValue = design ?? shown;
        // The number that the sheet shows above the worst case: the plan, or the design value in the design view.
        float above = MainAmount(shown, design);
        float value = model.scenario == null ? MathF.Max(maximum, withDesign ? MathF.Max(above, designValue) : above) : maximum;
        bool running = !sizing.isFinished || model.rangeAnalysis?.result.sizing != sizing;
        string amount = DataUtils.FormatAmount(value, unit);
        bool deviates = withDesign && DeviatesFromDesign(designValue, value, unit);
        // A worst case that equals the number above it is faint (light grey); a larger one is dark grey, so it stands out; one far above the
        // design value is orange.
        // The darker orange of the warnings stands out better on the light theme, the brighter one on the dark theme.
        SchemeColor orange = Preferences.Instance.darkMode ? SchemeColor.WarningIcon : SchemeColor.WarningAlt;
        SchemeColor color = deviates ? orange : amount == DataUtils.FormatAmount(above, unit) ? SchemeColor.GreyAlt : SchemeColor.BackgroundIconAlt;
        gui.BuildText("^" + amount + (running ? "…" : ""), TextBlockDisplayStyle.Centered with { Color = color });
        int occurrence = maximumOccurrences.GetValueOrDefault(owner);
        maximumOccurrences[owner] = occurrence + 1;

        if (gui.isBuilding && maximumAnchor != null && maximumAnchor.owner == owner && maximumAnchor.occurrence == occurrence) {
            maximumAnchor.contentY = gui.lastRect.Y;
        }

        ButtonEvent evt = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.Grey);

        if (evt == ButtonEvent.MouseOver) {
            string tooltip = LSs.RangeAnalysisMaximumHint.L(amount, sizing.stateCount);

            if (running) {
                tooltip += "\n" + LSs.RangeAnalysisMaximumRunning;
            }

            if (model.rangeAnalysis?.finishedResult?.witness != null) {
                // The sizing leaves deadlocked scenarios out (it has no plan for them).
                tooltip += "\n" + LSs.RangeAnalysisMaximumDeadlockHint;
            }

            if (isTotal) {
                tooltip += "\n" + LSs.RangeAnalysisMaximumTotalHint;
            }

            if (hint != null) {
                tooltip += "\n" + hint;
            }

            if (withDesign) {
                // The three values in increasing order, each in its own paragraph: nominal, design value, worst case.
                string designText = LSs.RangeAnalysisDesignValue.L(DataUtils.FormatAmount(designValue, unit));

                if (!sizing.designComplete && sizing.isFinished) {
                    designText += "\n" + LSs.RangeAnalysisDesignIncomplete;
                }

                if (!sizing.designFromClean) {
                    designText += "\n" + LSs.RangeAnalysisDesignWithoutClean;
                }

                if (deviates) {
                    tooltip += "\n" + LSs.RangeAnalysisMaximumDeviates;
                }

                tooltip = LSs.RangeAnalysisNominalValue.L(DataUtils.FormatAmount(shown, unit)) + "\n\n" + designText + "\n\n" + tooltip + "\n";
            }

            gui.ShowTooltip(gui.lastRect, tooltip + "\n" + LSs.RangeAnalysisMaximumClick, 20f);
        }
        else if (evt == ButtonEvent.Click) {
            maximumAnchor = new MaximumAnchor(owner, occurrence, headerHeight + gui.lastRect.Y - scrollY);
            model.ShowScenario(sizing.CreateScenario(source));
        }
    }

    /// <summary>
    /// A worst case that the player clicked. The sheet switches to the state of the worst case, and its rows and the banner above it change
    /// their heights; the view scrolls so that the clicked worst case stays at the same place on the screen. The anchor is dropped when the
    /// player scrolls, or after <see cref="MaximumAnchorTime"/>.
    /// </summary>
    /// <param name="owner">The recipe row or table that shows the worst case.</param>
    /// <param name="occurrence">Which of the worst cases of <paramref name="owner"/> it is, in the order in which they are built.</param>
    /// <param name="screenY">Its position on the screen, from the top of the view (with the header).</param>
    private sealed class MaximumAnchor(object owner, int occurrence, float screenY) {
        public object owner { get; } = owner;
        public int occurrence { get; } = occurrence;
        public float screenY { get; } = screenY;
        public Stopwatch time { get; } = Stopwatch.StartNew();
        /// <summary>The position of the worst case in the content, found by the latest build, or <see langword="null"/>.</summary>
        public float? contentY { get; set; }
        /// <summary>The scroll position that the anchor set last, to notice when the player scrolls.</summary>
        public float? appliedScroll { get; set; }
    }

    /// <summary>How long a <see cref="MaximumAnchor"/> keeps the view in place: the solve of the state and the next results of the analysis.</summary>
    private static readonly TimeSpan MaximumAnchorTime = TimeSpan.FromSeconds(3);

    private MaximumAnchor? maximumAnchor;

    /// <summary>How many worst cases each recipe row or table has built so far in the current pass of <see cref="BuildContent"/>.</summary>
    private readonly Dictionary<object, int> maximumOccurrences = [];

    public override void Rebuild(bool visualOnly = false) {
        flatHierarchyBuilder.SetData(model);
        base.Rebuild(visualOnly);
    }

    /// <summary>
    /// The row that keeps its place on the screen when the heights above it change (scroll anchoring), for example when a nested table above it
    /// is expanded or collapsed, or when a click changes the heights of the rows and the banner above. <see cref="PositionContent"/> chooses
    /// the row and stores its top in the content and the header's height; <see cref="AdjustScroll"/> keeps the row in place in the next build.
    /// </summary>
    private (RecipeRow row, float top, float headerHeight)? scrollAnchor;

    /// <summary>
    /// The row that the player clicked last (with any mouse button), or <see langword="null"/> after a click outside the rows. A click usually
    /// changes the sheet, so this row keeps its place, also when the change comes from a menu opened from the row.
    /// </summary>
    private RecipeRow? clickedRow;

    /// <summary>
    /// Moves the view by as much as the <see cref="scrollAnchor"/> row moved, so a scroll by the player since the previous build is kept. At
    /// the top of the sheet the view stays at the top. A clicked worst case (<see cref="maximumAnchor"/>) has priority; it keeps its place in
    /// <see cref="PositionContent"/>.
    /// </summary>
    protected override Vector2 AdjustScroll(Vector2 scroll) {
        if (scroll.Y > 0 && maximumAnchor?.contentY == null && scrollAnchor is (RecipeRow row, float top, float oldHeaderHeight)
            && flatHierarchyBuilder.FindRowPosition(row) is (float newTop, _)) {
            scroll.Y += newTop - top + headerHeight - oldHeaderHeight;
        }

        return scroll;
    }

    /// <summary>
    /// Chooses the <see cref="scrollAnchor"/> row: the <see cref="clickedRow"/> while it is in view, otherwise the row at the top of the view.
    /// While a row is dragged, nothing is anchored, because the dragged row moves under the mouse. First, a clicked worst case
    /// (<see cref="maximumAnchor"/>) moves the view so that it stays at the same place on the screen.
    /// </summary>
    protected override void PositionContent(ImGui gui, Rect viewport) {
        if (maximumAnchor != null) {
            if (maximumAnchor.time.Elapsed > MaximumAnchorTime || (maximumAnchor.appliedScroll is float applied && applied != scrollY)) {
                maximumAnchor = null; // The time is over, or the player scrolled.
            }
            else if (maximumAnchor.contentY is float contentY) {
                scrollY = contentY + headerHeight - maximumAnchor.screenY;
                maximumAnchor.appliedScroll = scrollY;
            }
        }

        scrollAnchor = null;

        if (!bodyContent.isDragging) {
            float bodyHeight = visibleSize.Y - headerHeight;

            if (clickedRow != null && flatHierarchyBuilder.FindRowPosition(clickedRow) is (float top, float bottom) && bottom > scrollY && top < scrollY + bodyHeight) {
                scrollAnchor = (clickedRow, top, headerHeight);
            }
            else if (flatHierarchyBuilder.FindRowAt(scrollY) is RecipeRow row && flatHierarchyBuilder.FindRowPosition(row) is (float rowTop, _)) {
                scrollAnchor = (row, rowTop, headerHeight);
            }
        }

        base.PositionContent(gui, viewport);
    }

    private void RemoveRecipe(RecipeRow recipe) {
        _focusManager.CancelFocus(recipe);
        _ = recipe.owner.RecordUndo().recipes.Remove(recipe);
    }

    private void CopyRecipe(RecipeRow recipe) {
        if (RecipeRowClipboard.Copy(recipe)) {
            flatHierarchyBuilder.Flash(recipe);
            bodyContent.Rebuild();
        }
    }

    private void CutRecipe(RecipeRow recipe) {
        if (RecipeRowClipboard.Cut(recipe)) {
            RemoveRecipe(recipe);
            Rebuild(); // Don't find this row again before the change is committed.
        }
    }

    private void PasteRecipe(ProductionTable table, int? index = null) {
        if (RecipeRowClipboard.Paste(table, index) is RecipeRow recipe) {
            flatHierarchyBuilder.Flash(recipe);
            Rebuild(); // Don't use the old positions of the rows before the change is committed.
        }
    }

    /// <summary>
    /// Handles the shortcuts to copy, cut and paste recipe rows. Copy and cut use the row under the mouse. Paste adds the row directly below the row
    /// under the mouse, or at the end of the page if the mouse is not over a row.
    /// </summary>
    public override void ControlKey(SDL.SDL_Scancode code) {
        if (model == null || bodyContent.isDragging || InputSystem.Instance.isKeyRepeat) {
            return;
        }

        RecipeRow? row = InputSystem.Instance.HitTest() == bodyContent ? flatHierarchyBuilder.FindRowAt(bodyContent.mousePosition.Y) : null;

        switch (code) {
            case SDL.SDL_Scancode.SDL_SCANCODE_C when row != null:
                closeDropdown();
                CopyRecipe(row);
                break;
            case SDL.SDL_Scancode.SDL_SCANCODE_X when row != null:
                closeDropdown();
                CutRecipe(row);
                break;
            case SDL.SDL_Scancode.SDL_SCANCODE_V when RecipeRowClipboard.CanPaste():
                closeDropdown();
                (ProductionTable table, int index) = row?.GetPositionBelow() ?? (model, model.recipes.Count);
                PasteRecipe(table, index);
                break;
        }

        // Dropdowns stay open until the mouse is clicked elsewhere, but an open one could be for a row that is being removed or moved.
        static void closeDropdown() => InputSystem.Instance.SetMouseFocus(null);
    }

    /// <param name="recipe">If not <see langword="null"/>, this icon is directly associated with this <see cref="RecipeRow"/>.
    /// If <see langword="null"/>, the icon is from a non-<see cref="RecipeRow"/> location, such as the desired products box or a collapsed
    /// sub-table.</param>
    /// <param name="variants">If not <see langword="null"/>, the fluid variants (temperatures) that are valid for this particular ingredient.
    /// This may exclude some fluid temperatures that aren't acceptable for the current <paramref name="recipe"/>. This is always
    /// <see cref="null"/> if <paramref name="recipe"/> is <see cref="null"/>.</param>
    /// <param name="amountPrefix">If not <see langword="null"/>, a text before the amount, such as "~" for a design value.</param>
    /// <param name="produced"><see langword="false"/> if the icon is a product that the shown state does not make (in the range analysis mode, a
    /// goods listed for its worst case), so it is not overproduced either, even when the flags of its link say so (a degenerate basis).</param>
    private void BuildGoodsIcon(ImGui gui, IObjectWithQuality<Goods>? goods, IProductionLink? link, float amount, ProductDropdownType dropdownType,
        RecipeRow? recipe, ProductionTable context, ObjectTooltipOptions tooltipOptions, Goods[]? variants = null, string? amountPrefix = null,
        bool produced = true) {

        SchemeColor iconColor;
        bool drawTransparent = false;

        if (link != null) {
            // The icon is part of a production link
            if ((link.flags & (ProductionLink.Flags.HasProductionAndConsumption | ProductionLink.Flags.LinkRecursiveNotMatched | ProductionLink.Flags.ChildNotMatched)) != ProductionLink.Flags.HasProductionAndConsumption) {
                // The link has production and consumption sides, but either the production and consumption is not matched, or 'child was not matched'
                iconColor = SchemeColor.Error;
            }
            // TODO (Yafc-CE/yafc-ce/issues/269): refactor enum check into explicit instead of ordinal instructions
            else if (dropdownType >= ProductDropdownType.Product && produced
                && (IsOverproduced(link as ProductionLink) || TakesLimitedSurplus(link as ProductionLink))) {

                // Actual overproduction occurred in the recipe, or a surplus up to the overproduction limit
                iconColor = SchemeColor.Magenta;
            }
            else if (link.owner != context) {
                // It is a foreign link (e.g. not part of the sub group)
                iconColor = SchemeColor.Secondary;
            }
            else {
                // Regular (nothing going on) linked icon
                iconColor = SchemeColor.Primary;
            }
            drawTransparent = link is not ProductionLink;
        }
        else {
            // The icon is not part of a production link
            iconColor = goods.IsSourceResource() ? SchemeColor.Green : SchemeColor.None;
        }

        // TODO: See https://github.com/Yafc-CE/yafc-ce/issues/91
        //       and https://github.com/Yafc-CE/yafc-ce/pull/86#discussion_r1550377021
        SchemeColor textColor = flatHierarchyBuilder.nextRowTextColor;

        if (!flatHierarchyBuilder.nextRowIsHighlighted) {
            textColor = SchemeColor.None;
        }
        else if (recipe is { enabled: false }) {
            textColor = SchemeColor.BackgroundTextFaint;
        }

        GoodsWithAmountEvent evt;
        DisplayAmount displayAmount = new(amount, goods?.target.flowUnitOfMeasure ?? UnitOfMeasure.None);

        if (link?.LinkWarnings is IEnumerable<string> warnings) {
            tooltipOptions.DrawBelowHeader += gui => {
                foreach (string warning in warnings) {
                    gui.BuildText(warning, TextBlockDisplayStyle.ErrorText);
                }
            };
        }

        if (recipe != null && recipe.fixedBuildings > 0 && recipe.hierarchyEnabled
            && ((dropdownType == ProductDropdownType.Fuel && recipe.fixedFuel)
            || (dropdownType == ProductDropdownType.Ingredient && recipe.fixedIngredient == goods)
            || (dropdownType == ProductDropdownType.Product && recipe.fixedProduct == goods))) {

            evt = gui.BuildFactorioObjectWithEditableAmount(goods, displayAmount, ButtonDisplayStyle.ProductionTableScaled(iconColor, drawTransparent), tooltipOptions: tooltipOptions,
                setKeyboardFocus: _focusManager.ConsumeFocus(recipe, RecipeRowFocusTarget.FixedCount));
        }
        else {
            evt = (GoodsWithAmountEvent)gui.BuildFactorioObjectWithAmount(goods, displayAmount, ButtonDisplayStyle.ProductionTableScaled(iconColor, drawTransparent),
                TextBlockDisplayStyle.Centered with { Color = textColor }, tooltipOptions: tooltipOptions, prefix: amountPrefix);
        }

        switch (evt) {
            case GoodsWithAmountEvent.LeftButtonClick when goods is not null:
                OpenProductDropdown(gui, gui.lastRect, goods, amount, link, dropdownType, recipe, context, variants);
                break;
            case GoodsWithAmountEvent.RightButtonClick when goods is not null and { target.isLinkable: true } && (link is not ProductionLink || link.owner != context):
                RebuildIf(context.CreateLink(goods));
                break;
            case GoodsWithAmountEvent.RightButtonClick when link is ProductionLink { amount: 0 } pLink && link.owner == context:
                RebuildIf(pLink.Destroy());
                break;
            case GoodsWithAmountEvent.TextEditing when displayAmount.Value >= 0:
                // The amount is always stored in fixedBuildings. Scale it to match the requested change to this item.
                recipe!.RecordUndo().fixedBuildings *= displayAmount.Value / amount;
                break;
        }
    }

    /// <summary>
    /// Checks some criteria that are necessary but not sufficient to consider something overproduced.
    /// </summary>
    private static bool CheckPossibleOverproducing(ProductionLink? link) => link?.algorithm == LinkAlgorithm.AllowOverProduction && link.flags.HasFlag(ProductionLink.Flags.LinkNotMatched);

    /// <summary>
    /// Returns <see langword="true"/> if a link that allows overproduction is overproduced. A chest of the range analysis mode that is not full
    /// counts only above its maximum (<see cref="ProductionTable.SummaryAmount"/>): up to it, it only gets more within its range. The flags of a
    /// chest compare its production with the amount of the nominal state, so in a state with other amounts the production is compared instead.
    /// </summary>
    private static bool IsOverproduced(ProductionLink? link) {
        if (!CheckPossibleOverproducing(link)) {
            return false;
        }

        float summary = link!.owner.SummaryAmount(link);

        return (summary == link.amount && link.owner.ShownAmount(link) == link.amount) || link.linkFlow > summary + (1e-6f * MathF.Max(1, link.amount));
    }

    /// <summary>
    /// Returns <see langword="true"/> if a desired product takes a surplus above its amount (for a chest, above its maximum) up to its
    /// overproduction limit in the shown state, which the sheet marks like an overproduction.
    /// </summary>
    private static bool TakesLimitedSurplus(ProductionLink? link) => link != null && ProductionTable.SurplusAboveAmount(link) > 0;

    /// <param name="isForSummary">If <see langword="true"/>, this call is for a summary box, at the top of a root-level or nested table.
    /// If <see langword="false"/>, this call is for collapsed recipe row.</param>
    /// <param name="initializeDrawArea">If not <see langword="null"/>, this will be called before drawing the first element. This method may choose not to draw
    /// some or all of a table's extra products, and this lets the caller suppress the surrounding UI elements if no product end up being drawn.</param>
    private void BuildTableProducts(ImGui gui, ProductionTable table, ProductionTable context, ref ImGuiUtils.InlineGridBuilder grid,
        bool isForSummary, Action<ImGui>? initializeDrawArea = null) {

        var flow = table.flow;
        int firstProduct = Array.BinarySearch(flow, new ProductionTableFlow(Database.voidEnergy, 1e-9f, null), model);

        if (firstProduct < 0) {
            firstProduct = ~firstProduct;
        }

        RangeSizing? sizing = rangeSizing;

        for (int i = 0; i < flow.Length; i++) {
            float amt = flow[i].amount;

            if (isForSummary && flow[i].link is IProductionLink link) {
                amt -= table.SummaryAmount(link);
            }

            // In the range analysis mode, also the goods that the shown state does not produce (with a flow of numerical noise around 0), if
            // another state does. The sort of the flows scales the fluids, so these goods are not always next to each other, and all flows are checked.
            // A chest that allows overproduction or has an overproduction limit lists only what it gets above its maximum, so below it (also when
            // full, with no flow), likewise.
            bool unused = sizing != null && (IsZeroFlow(amt, flow[i].amount)
                || (isForSummary && amt < 0 && flow[i].link is IProductionLink chest && table.SummaryAmount(chest) != table.ShownAmount(chest)));

            if (i < firstProduct && !unused) {
                continue;
            }

            RangeMaximum? maximum = sizing?.TableProduction(table, flow[i].goods, isForSummary);

            if ((i < firstProduct || amt <= 0f || unused) && !(maximum?.value > MinimumShownMaximum)) {
                continue;
            }

            bool produced = amt > 0 && !unused;
            amt = MathF.Max(amt, 0);
            initializeDrawArea?.Invoke(gui);
            initializeDrawArea = null;

            grid.Next();
            float? design = maximum?.design is double designAmount ? MathF.Max((float)designAmount, 0) : null;
            BuildGoodsIcon(gui, flow[i].goods, flow[i].link, MainAmount(amt, design), ProductDropdownType.Product, null, context,
                HintLocations.OnConsumingRecipes, amountPrefix: AmountPrefix(design), produced: produced);

            if (sizing != null && maximum is RangeMaximum max) {
                BuildRangeMaximum(gui, table, sizing, amt, design, (float)max.value, max, flow[i].goods.target.flowUnitOfMeasure, true);
            }
        }
    }

    /// <summary>
    /// In the range analysis mode, a flow of a table whose absolute value is at most this, per second (relative to the flow above 1/s), counts as
    /// not used in the shown state: it is numerical noise around 0. Then the sheet lists the goods only for its worst case.
    /// </summary>
    private const float ZeroFlow = 1e-6f;

    /// <summary>Returns <see langword="true"/> if <paramref name="amount"/> is a flow of <see cref="ZeroFlow"/> noise.</summary>
    /// <param name="amount">The amount that the sheet would show.</param>
    /// <param name="flow">The flow of the table that the amount was computed from, if it is not the amount itself (the summary subtracts the
    /// requested amount of a desired product), which sets the scale of the noise.</param>
    private static bool IsZeroFlow(float amount, float flow = 0) => MathF.Abs(amount) <= ZeroFlow * MathF.Max(1, MathF.Abs(flow));

    /// <summary>
    /// The smallest worst case, per second, for which a goods that the shown state does not use is listed in the flows of a table (below it, the
    /// worst case is numerical noise).
    /// </summary>
    private const double MinimumShownMaximum = 1e-6;

    private static void FillRecipeList(ProductionTable table, List<RecipeRow> list) {
        foreach (var recipe in table.recipes) {
            list.Add(recipe);

            if (recipe.subgroup != null) {
                FillRecipeList(recipe.subgroup, list);
            }
        }
    }

    private static void FillLinkList(ProductionTable table, List<IProductionLink> list) {
        list.AddRange(table.allLinks);
        foreach (var recipe in table.recipes) {
            if (recipe.subgroup != null) {
                FillLinkList(recipe.subgroup, list);
            }
        }
    }

    private List<RecipeRow> GetRecipesRecursive() {
        List<RecipeRow> list = [];
        FillRecipeList(model, list);
        return list;
    }

    private static List<RecipeRow> GetRecipesRecursive(RecipeRow recipeRoot) {
        List<RecipeRow> list = [recipeRoot];

        if (recipeRoot.subgroup != null) {
            FillRecipeList(recipeRoot.subgroup, list);
        }

        return list;
    }

    private void BuildShoppingList(RecipeRow? recipeRoot) => ShoppingListScreen.Show(recipeRoot == null ? GetRecipesRecursive() : GetRecipesRecursive(recipeRoot));

    private static void BuildBeltInserterInfo(ImGui gui, Item item, float amount, float buildingCount) {
        var preferences = Project.current.preferences;
        var belt = preferences.defaultBelt;
        var inserter = preferences.defaultInserter;

        if (belt == null || inserter == null) {
            return;
        }

        float beltCount = amount / belt.beltItemsPerSecond;
        float buildingsPerHalfBelt = belt.beltItemsPerSecond * buildingCount / (amount * 2f);
        bool click = false;

        using (gui.EnterRow()) {
            click |= gui.BuildFactorioObjectButton(belt, ButtonDisplayStyle.Default) == Click.Left;
            gui.BuildText(DataUtils.FormatAmount(beltCount, UnitOfMeasure.None));

            if (buildingsPerHalfBelt > 0f) {
                gui.BuildText(LSs.ProductionTableBuildingsPerHalfBelt.L(DataUtils.FormatAmount(buildingsPerHalfBelt, UnitOfMeasure.None)));
            }
        }

        using (gui.EnterRow()) {
            int capacity = Math.Min(item.stackSize, preferences.inserterCapacity);
            float inserterBase = inserter.inserterSwingTime * amount / capacity;
            click |= gui.BuildFactorioObjectButton(inserter, ButtonDisplayStyle.Default) == Click.Left;
            string text = DataUtils.FormatAmount(inserterBase, UnitOfMeasure.None);

            if (buildingCount > 1) {
                text = LSs.ProductionTableInsertersPerBuilding.L(DataUtils.FormatAmount(inserterBase, UnitOfMeasure.None),
                    DataUtils.FormatAmount(inserterBase / buildingCount, UnitOfMeasure.None));
            }

            gui.BuildText(text);

            if (capacity > 1) {
                float withBeltSwingTime = inserter.inserterSwingTime + (2f * (capacity - 1.5f) / belt.beltItemsPerSecond);
                float inserterToBelt = amount * withBeltSwingTime / capacity;
                click |= gui.BuildFactorioObjectButton(belt, ButtonDisplayStyle.Default) == Click.Left;
                gui.AllocateSpacing(-1.5f);
                click |= gui.BuildFactorioObjectButton(inserter, ButtonDisplayStyle.Default) == Click.Left;
                text = LSs.ProductionTableApproximateInserters.L(DataUtils.FormatAmount(inserterToBelt, UnitOfMeasure.None));

                if (buildingCount > 1) {
                    text = LSs.ProductionTableApproximateInsertersPerBuilding.L(DataUtils.FormatAmount(inserterToBelt, UnitOfMeasure.None),
                        DataUtils.FormatAmount(inserterToBelt / buildingCount, UnitOfMeasure.None));
                }

                gui.BuildText(text);
            }
        }

        if (click && gui.CloseDropdown()) {
            PreferencesScreen.ShowProgression();
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> if <see cref="BuildTableIngredients"/> lists something: a goods that the table consumes, or, in the range
    /// analysis mode, a goods that it consumes in another state.
    /// </summary>
    private bool HasTableIngredients(ProductionTable table) {
        RangeSizing? sizing = rangeSizing;

        return table.flow.Any(f => IsListedIngredient(table, f, sizing, out _));
    }

    /// <summary>
    /// Returns <see langword="true"/> if <see cref="BuildTableIngredients"/> lists a flow of a table: a goods that the table consumes, or, in the
    /// range analysis mode, a goods that it consumes in another state.
    /// </summary>
    /// <param name="maximum">The worst case of the consumption, or <see langword="null"/>.</param>
    private static bool IsListedIngredient(ProductionTable table, ProductionTableFlow flow, RangeSizing? sizing, out RangeMaximum? maximum) {
        maximum = sizing?.TableConsumption(table, flow.goods);

        if (sizing != null && IsZeroFlow(flow.amount)) {
            return maximum?.value > MinimumShownMaximum;
        }

        return flow.amount < 0f;
    }

    private void BuildTableIngredients(ImGui gui, ProductionTable table, ProductionTable context, ref ImGuiUtils.InlineGridBuilder grid) {
        RangeSizing? sizing = rangeSizing;

        foreach (var flow in table.flow) {
            if (!IsListedIngredient(table, flow, sizing, out RangeMaximum? maximum)) {
                continue;
            }

            float shown = MathF.Max(-flow.amount, 0);
            float? design = maximum?.design is double designAmount ? MathF.Max((float)designAmount, 0) : null;
            grid.Next();
            BuildGoodsIcon(gui, flow.goods, flow.link, MainAmount(shown, design), ProductDropdownType.Ingredient, null, context,
                HintLocations.OnProducingRecipes, amountPrefix: AmountPrefix(design));

            if (sizing != null && maximum is RangeMaximum max) {
                BuildRangeMaximum(gui, table, sizing, shown, design, (float)max.value, max, flow.goods.target.flowUnitOfMeasure, true);
            }
        }
    }

    private static void DrawRecipeTagSelect(ImGui gui, RecipeRow recipe) {
        using (gui.EnterRow()) {
            for (int i = 0; i < tagIcons.Length; i++) {
                var (icon, color) = tagIcons[i];
                bool selected = i == recipe.tag;
                gui.BuildIcon(icon, color: selected ? SchemeColor.Background : color);

                if (selected) {
                    gui.DrawRectangle(gui.lastRect, color);
                }
                else {
                    var evt = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.BackgroundAlt, SchemeColor.BackgroundAlt);

                    if (evt) {
                        recipe.RecordUndo(true).tag = i;
                    }
                }
            }
        }
    }

    protected override void BuildHeader(ImGui gui) {
        base.BuildHeader(gui);
        BuildRangeAnalysisHeader(gui);
        flatHierarchyBuilder.BuildHeader(gui);
    }

    /// <summary>
    /// Builds the banner of the range analysis. It is shown whenever the mode is on, and it describes the scenario that the sheet shows
    /// and the latest finished analysis: red if the shown scenario deadlocks, orange if it is balanced but another scenario deadlocks, green if
    /// the player balanced the shown scenario, and otherwise the status of the analysis (light green when no deadlock is proven, light yellow
    /// while it is not). The sheet never switches to a scenario by itself. The banner is one row; the details are in the tooltip of its text.
    /// </summary>
    private void BuildRangeAnalysisHeader(ImGui gui) {
        if (model == null || !model.rangeAnalysisEnabled) {
            return;
        }

        ChestScenario? shown = model.scenario;
        RangeAnalysisResult? finished = model.rangeAnalysis?.finishedResult;
        ChestScenario? witness = finished?.witness;
        bool updating = model.rangeAnalysis?.result.isRunning ?? true;
        (string label, Action action) backToBase = (LSs.RangeAnalysisBackToNominal, model.ShowNominal);

        if (shown != null) {
            // While the analysis runs again after an edit, the scenario keeps the imbalances of the previous analysis.
            if (witness?.SameState(shown) ?? shown.imbalances.Count > 0) {
                // The kind of the deadlock (with some chests full, or with all chests requesting) is the first line of the tooltip. The sizing
                // leaves deadlocked scenarios out, so the numbers of this one may be above the worst cases; the tooltip says why.
                (string label, Action action)[] buttons = model.rangeAnalysis is RangeAnalysis analysis
                    ? [(LSs.RangeAnalysisExplain, () => DeadlockExplanationScreen.Show(analysis, shown)), backToBase]
                    : [backToBase];
                BuildRangeAnalysisBanner(gui, SchemeColor.Error, SchemeColor.ErrorText, updating, LSs.RangeAnalysisShowingScenario,
                    DeadlockText(shown) + "\n" + DeadlockDetails(shown) + "\n\n" + LSs.RangeAnalysisShowingScenarioHint, CauseHint(shown), buttons);
            }
            else if (witness != null) {
                BuildRangeAnalysisBanner(gui, SchemeColor.Warning, SchemeColor.WarningText, updating,
                    LSs.RangeAnalysisScenarioBalancedOtherDeadlock + " " + DeadlockText(witness), DeadlockDetails(witness), LSs.RangeAnalysisConversionHint,
                    (LSs.RangeAnalysisShowScenario, () => model.ShowScenario(witness)), backToBase);
            }
            else {
                // Not GreenText: it is black also in the dark mode, where the green is dark.
                BuildRangeAnalysisBanner(gui, SchemeColor.Green, SchemeColor.BackgroundText, updating, LSs.RangeAnalysisScenarioBalanced,
                    ChestsDetails(shown), null, backToBase);
            }
        }
        else if (witness is { fullChests.Count: 0, chestAtMax: null }) {
            // The base scenario itself deadlocks.
            BuildRangeAnalysisBanner(gui, SchemeColor.Error, SchemeColor.ErrorText, updating, DeadlockText(witness), DeadlockDetails(witness),
                LSs.RangeAnalysisConversionHint);
        }
        else if (witness != null) {
            BuildRangeAnalysisBanner(gui, SchemeColor.Warning, SchemeColor.WarningText, updating,
                LSs.RangeAnalysisNominalBalancedOtherDeadlock + " " + DeadlockText(witness), DeadlockDetails(witness), LSs.RangeAnalysisConversionHint,
                (LSs.RangeAnalysisShowScenario, () => model.ShowScenario(witness)));
        }
        else {
            // No deadlock (yet): the status of the analysis and of the search for the worst cases, which the button of the mode also shows. A
            // light color, so that the banner does not blend with the tabs above it.
            var (status, hint, color) = DescribeRangeAnalysis(model.rangeAnalysis?.result);
            var (background, text) = color switch {
                SchemeColor.Green => (SchemeColor.TagColorGreen, SchemeColor.BackgroundText),
                SchemeColor.Error => (SchemeColor.Error, SchemeColor.ErrorText),
                _ => (SchemeColor.TagColorYellow, SchemeColor.BackgroundText),
            };
            BuildRangeAnalysisBanner(gui, background, text, false, status + RangeSizingStatus(" · "), hint, null);
        }
    }

    /// <summary>
    /// Returns the short description of a deadlocked scenario for the banner. Its full chests and unbalanced links are in
    /// <see cref="DeadlockDetails"/>.
    /// </summary>
    private static string DeadlockText(ChestScenario deadlock) => deadlock.chestAtMax != null ? LSs.RangeAnalysisDeadlockChestAtMax
        : deadlock.fullChests.Count > 0 ? LSs.RangeAnalysisDeadlockFullChests : LSs.RangeAnalysisDeadlockAllRequesting;

    /// <summary>
    /// Returns the full chests of a scenario and its chest at the maximum, for the tooltip of the banner, or <see langword="null"/> if it has
    /// neither.
    /// </summary>
    private static string? ChestsDetails(ChestScenario scenario) {
        List<string> hints = [];

        if (scenario.fullChests.Count > 0) {
            hints.Add(LSs.RangeAnalysisFullChestsHint.L(string.Join(LSs.ListSeparator, scenario.fullChests.Select(l => l.goods.target.locName))));
        }

        if (scenario.chestAtMax != null) {
            hints.Add(LSs.RangeAnalysisChestAtMaxHint.L(scenario.chestAtMax.goods.target.locName));
        }

        return hints.Count == 0 ? null : string.Join("\n", hints);
    }

    /// <summary>
    /// Returns the help of the banner of a deadlocked scenario: how the scenario shows the last changes, or how the analysis chose the links.
    /// </summary>
    private static string CauseHint(ChestScenario deadlock)
        => deadlock.cause == DeadlockCauseKind.LastChange ? LSs.RangeAnalysisCauseHint : LSs.RangeAnalysisConversionHint;

    /// <summary>
    /// Returns the details of a deadlocked scenario for the tooltip of the banner: its full chests, how the deadlock relates to the last changes,
    /// and all links that cannot be balanced.
    /// </summary>
    private static string DeadlockDetails(ChestScenario deadlock) {
        List<string> lines = [];

        if (ChestsDetails(deadlock) is string chests) {
            lines.Add(chests);
        }

        if (deadlock.cause == DeadlockCauseKind.LastChange) {
            lines.Add(LSs.RangeAnalysisCauseLastChange);
        }
        else if (deadlock.cause == DeadlockCauseKind.OlderThanLastChange) {
            lines.Add(LSs.RangeAnalysisCauseOlder);
        }

        foreach (var imbalance in deadlock.imbalances) {
            IObjectWithQuality<Goods> goods = imbalance.link.goods;
            string amount = DataUtils.FormatAmount(MathF.Abs(imbalance.amount), goods.target.flowUnitOfMeasure);
            lines.Add(imbalance.amount > 0 ? LSs.RangeAnalysisSurplus.L(goods.target.locName, amount) : LSs.RangeAnalysisShortage.L(goods.target.locName, amount));
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// Builds the small button that switches the range analysis mode, in the left corner of the column headers. Its color shows the status of
    /// the analysis, and its tooltip describes it.
    /// </summary>
    private void BuildRangeAnalysisButton(ImGui gui) {
        if (model == null) {
            return;
        }

        bool enabled = model.rangeAnalysisEnabled;
        var (status, hint, color) = enabled ? DescribeRangeAnalysis(model.rangeAnalysis?.result)
            : (LSs.RangeAnalysisOff, null, SchemeColor.BackgroundTextFaint);

        if (enabled && color == SchemeColor.BackgroundTextFaint) {
            color = SchemeColor.BackgroundText; // Running: visible, but not a result yet.
        }
        else if (color == SchemeColor.Green) {
            color = SchemeColor.GreenIcon; // The green background is too dark for an icon in the dark mode.
        }

        string sizing = RangeSizingStatus("\n");

        if (ActualFullLoadSpeedText() is string actual) {
            sizing += "\n" + actual;
        }

        string tooltip = LSs.RangeAnalysis + ": " + status + (hint == null ? "" : "\n" + hint) + sizing + "\n\n" + LSs.RangeAnalysisHint + "\n\n"
            + (enabled ? LSs.RangeAnalysisClickToSwitchOff : LSs.RangeAnalysisClickToSwitchOn);

        // The same size and position as the menu buttons of the other column headers (TextDataColumn.BuildHeader).
        Rect cell = gui.statePosition;
        Rect rect = new Rect(cell.X + ((cell.Width - 2f) / 2), cell.Y - 0.1f, 2f, 2f);

        if (gui.isBuilding) {
            gui.DrawIcon(rect, Icon.Search, color);
        }

        ButtonEvent evt = gui.BuildButton(rect, SchemeColor.None, SchemeColor.Grey);

        if (evt == ButtonEvent.MouseOver) {
            gui.ShowTooltip(rect, tooltip, 25f);
        }
        else if (evt == ButtonEvent.Click) {
            model.RecordUndo().rangeAnalysisEnabled = !enabled;
        }
    }

    /// <summary>
    /// Returns the status of the search for the worst cases ("… chest states analysed, still searching"), after <paramref name="separator"/>, or
    /// an empty text before its first results.
    /// </summary>
    private string RangeSizingStatus(string separator) => rangeSizing is not RangeSizing current ? ""
        : separator + (current.isFinished && model.rangeAnalysis?.result.sizing == current ? LSs.RangeAnalysisSizingFinished : LSs.RangeAnalysisSizing)
            .L(current.stateCount);

    private static (string text, string? hint, SchemeColor color) DescribeRangeAnalysis(RangeAnalysisResult? result) {
        switch (result?.status) {
            case null or RangeAnalysisStatus.Waiting:
                return (LSs.RangeAnalysisWaiting, null, SchemeColor.BackgroundTextFaint);
            case RangeAnalysisStatus.Analysing:
                return (LSs.RangeAnalysisSingleChests, LSs.RangeAnalysisSingleChestsHint, SchemeColor.BackgroundTextFaint);
            case RangeAnalysisStatus.DeadlockFound:
                return (LSs.RangeAnalysisDeadlockFound, null, SchemeColor.Error);
            case RangeAnalysisStatus.NoDeadlockProven:
                return (LSs.RangeAnalysisProven, LSs.RangeAnalysisProvenHint, SchemeColor.Green);
            case RangeAnalysisStatus.NoDeadlockNotProven:
                return (LSs.RangeAnalysisNotProven, LSs.RangeAnalysisNotProvenHint, SchemeColor.BackgroundText);
            default:
                return (LSs.RangeAnalysisFailed.L(result.error ?? ""), null, SchemeColor.Error);
        }
    }

    /// <summary>The padding of the buttons of the banner: smaller than usual, so that the banner stays one line of text high.</summary>
    private static readonly Padding BannerButtonPadding = new(0.5f, 0.1f);

    /// <summary>
    /// Builds the banner of the range analysis: one row with the full-load speed and a text on the left (wrapped if needed, with its
    /// details in a tooltip), and the buttons side by side and a help icon on the right. The buttons are low, so the row is about one line of
    /// text high. In the design view a blue label above the row says so, and a button shows the nominal values again.
    /// </summary>
    /// <param name="rowText">The text of the banner.</param>
    /// <param name="details">The tooltip of the text, or <see langword="null"/>.</param>
    /// <param name="help">The tooltip of the help icon at the right end, or <see langword="null"/> for no icon.</param>
    /// <param name="buttons">The buttons, from left to right: their labels and actions.</param>
    private void BuildRangeAnalysisBanner(ImGui gui, SchemeColor background, SchemeColor text, bool updating, string rowText, string? details,
        string? help, params (string label, Action action)[] buttons) {

        bool design = designView;

        if (design) {
            buttons = [.. buttons, (LSs.RangeAnalysisShowNominalValues, model.ShowNominalValues)];
        }

        if (updating) {
            rowText += " " + LSs.RangeAnalysisUpdating;
        }

        // Next to buttons, the texts and the field start at the height of the text of the buttons.
        float offset = buttons.Length > 0 ? BannerButtonPadding.top : 0f;

        using (gui.EnterGroup(new Padding(0.5f, 0.2f), RectAllocator.LeftAlign, text)) {
            if (design) {
                using (gui.EnterGroup(new Padding(0.3f, 0.1f), RectAllocator.LeftAlign, SchemeColor.PrimaryText)) {
                    gui.BuildText(LSs.RangeAnalysisShowingDesignValues, TextBlockDisplayStyle.WrappedText);
                }

                _ = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.None).WithTooltip(gui, LSs.RangeAnalysisDesignValuesHint);

                if (gui.isBuilding) {
                    gui.DrawRectangle(gui.lastRect, SchemeColor.Primary);
                }
            }

            using (gui.EnterRow(allocator: RectAllocator.RightRow)) {
                if (help != null) {
                    gui.BuildIcon(Icon.Help, 1.25f, text);
                    _ = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.None).WithTooltip(gui, help);
                }

                foreach (var (label, action) in buttons.Reverse()) {
                    if (gui.BuildButton(label, padding: BannerButtonPadding)) {
                        action();
                    }
                }

                gui.allocator = RectAllocator.RemainingRow;

                using (gui.EnterRow(allocator: RectAllocator.LeftRow)) {
                    using (gui.EnterGroup(new Padding(0f, 0f, offset, 0f), RectAllocator.LeftRow)) {
                        BuildFullLoadSpeed(gui);
                    }

                    gui.AllocateSpacing(1f);
                    gui.allocator = RectAllocator.RemainingRow;
                    BuildBannerText(gui, rowText, details, offset);
                }
            }
        }

        if (gui.isBuilding) {
            gui.DrawRectangle(gui.lastRect, background);
        }
    }

    /// <summary>Builds the text of the banner, wrapped if needed, with its details in a tooltip.</summary>
    private static void BuildBannerText(ImGui gui, string text, string? details, float topOffset) {
        gui.BuildText(text, TextBlockDisplayStyle.WrappedText, topOffset: topOffset);

        if (details != null) {
            _ = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.None).WithTooltip(gui, details);
        }
    }

    protected override void BuildPageTooltip(ImGui gui, ProductionTable contents) {
        foreach (var link in contents.allLinks) {
            if (link.amount != 0f) {
                using (gui.EnterRow()) {
                    gui.BuildFactorioObjectIcon(link.goods);
                    using (gui.EnterGroup(default, RectAllocator.LeftAlign, spacing: 0)) {
                        gui.BuildText(link.goods.target.locName);
                        gui.BuildText(DataUtils.FormatAmount(link.amount, link.goods.target.flowUnitOfMeasure));
                    }
                }
            }
        }

        foreach (var row in contents.recipes) {
            if (row.recipe != null && row.fixedBuildings != 0 && row.entity != null) {
                using (gui.EnterRow()) {
                    gui.BuildFactorioObjectIcon(row.recipe);
                    using (gui.EnterGroup(default, RectAllocator.LeftAlign, spacing: 0)) {
                        gui.BuildText(row.recipe.target.locName);
                        gui.BuildText(row.entity.target.locName + ": " + DataUtils.FormatAmount(row.fixedBuildings, UnitOfMeasure.None));
                    }
                }
            }

            if (row.subgroup != null) {
                BuildPageTooltip(gui, row.subgroup);
            }
        }
    }

    private static readonly Dictionary<WarningFlags, LocalizableString0> WarningsMeaning = new()
    {
        {WarningFlags.AssumesNauvisSolarRatio, LSs.WarningDescriptionAssumesNauvisSolar},
        {WarningFlags.ReactorsNeighborsFromPrefs, LSs.WarningDescriptionAssumesReactorFormation},
        {WarningFlags.FuelUsageInputLimited, LSs.WarningDescriptionHasMaxFuelConsumption},
        {WarningFlags.AsteroidCollectionNotModelled, LSs.WarningDescriptionAsteroidCollectors},
        {WarningFlags.AssumesFulgoraAndModel, LSs.WarningDescriptionAssumesFulgoranLightning},
        {WarningFlags.UselessQuality, LSs.WarningDescriptionUselessQuality},
        {WarningFlags.ExcessProductivity, LSs.WarningDescriptionExcessProductivityBonus},
        {WarningFlags.RecipeNotAllowed, LSs.WarningDescriptionRecipeNotAllowed},
        {WarningFlags.EntityNotAllowed, LSs.WarningDescriptionEntityNotAllowed},

        {WarningFlags.EntityNotSpecified, LSs.WarningDescriptionEntityNotSpecified},
        {WarningFlags.FuelNotSpecified, LSs.WarningDescriptionFuelNotSpecified},
        {WarningFlags.FuelTemperatureExceedsMaximum, LSs.WarningDescriptionFluidTooHot},
        {WarningFlags.FuelDoesNotProvideEnergy, LSs.WarningDescriptionFuelDoesNotProvideEnergy},
        {WarningFlags.FuelWithTemperatureNotLinked, LSs.WarningDescriptionFluidWithTemperature},

        {WarningFlags.DeadlockCandidate, LSs.WarningDescriptionDeadlockCandidate},
        {WarningFlags.OverproductionRequired, LSs.WarningDescriptionOverproductionRequired},
        {WarningFlags.ExceedsBuiltCount, LSs.WarningDescriptionNeedsMoreBuildings},
    };

    private static readonly (Icon icon, SchemeColor color)[] tagIcons = [
        (Icon.Empty, SchemeColor.BackgroundTextFaint),
        (Icon.Check, SchemeColor.Green),
        (Icon.Warning, SchemeColor.WarningIcon),
        (Icon.Error, SchemeColor.Error),
        (Icon.Edit, SchemeColor.Primary),
        (Icon.Help, SchemeColor.BackgroundText),
        (Icon.Time, SchemeColor.BackgroundText),
        (Icon.DarkMode, SchemeColor.BackgroundText),
        (Icon.Settings, SchemeColor.BackgroundText),
    ];

    protected override void BuildContent(ImGui gui) {
        if (model == null) {
            return;
        }

        if (gui.action == ImGuiAction.MouseDown && gui.mousePresent) {
            clickedRow = flatHierarchyBuilder.FindRowAt(gui.mousePosition.Y);
        }

        maximumOccurrences.Clear();

        if (gui.isBuilding && maximumAnchor != null) {
            maximumAnchor.contentY = null;
        }

        BuildSummary(gui, model);
        gui.AllocateSpacing();
        flatHierarchyBuilder.Build(gui);
        gui.SetMinWidth(flatHierarchyBuilder.width);
    }

    private static void AddDesiredProductAtLevel(ProductionTable table) => SelectMultiObjectPanel.SelectWithQuality(
        Database.goods.all.Except(table.linkMap.Where(p => p.Value.amount != 0).Select(p => p.Key.target)).Where(g => g.isLinkable),
        new(LSs.ProductionTableAddDesiredProduct, Multiple: true, SelectedQuality: Quality.Normal),
        product => {
            if (table.linkMap.TryGetValue(product, out var existing) && existing is ProductionLink link) {
                if (link.amount != 0) {
                    return;
                }

                link.RecordUndo().amount = 1f;
            }
            else {
                table.RecordUndo().links.Add(new ProductionLink(table, product.target.With(product.quality)) { amount = 1f });
                table.RebuildLinkMap();
            }
        });

    /// <summary>
    /// Builds the full-load speed of the sheet at the left of the bottom row of the banner, so that it is always in view, with its
    /// explanation and the actual full-load speed of the sized sheet in the tooltip, and the link to the design values.
    /// </summary>
    private void BuildFullLoadSpeed(ImGui gui) {
        ProductionTable table = model;
        gui.BuildText(LSs.RangeAnalysisFullLoadSpeed);
        string tooltip = LSs.RangeAnalysisFullLoadSpeedHint;

        if (ActualFullLoadSpeedText() is string actual) {
            tooltip += "\n\n" + actual;
        }

        _ = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.None).WithTooltip(gui, tooltip);
        DisplayAmount speed = new(table.fullLoadSpeed, UnitOfMeasure.Percent);

        // Without vertical padding, the field has the height of the header text and does not make the header taller. The fixed positioning
        // counts its own rectangle as content, so without spacing 0 the field would start one spacing below the text.
        using (gui.EnterFixedPositioning(4f, 0f, default)) {
            gui.spacing = 0f;

            if (gui.BuildFloatInput(speed, TextBoxDisplayStyle.ModuleParametersTextInput) && float.IsFinite(speed.Value)) {
                table.RecordUndo().fullLoadSpeed = Math.Clamp(speed.Value, 0, 1);
                gui.Rebuild();
            }
        }

        // The design view only below 100%: at 100% the design values almost equal the nominal values. The banner of the design view
        // explains them. Only in the base scenario: in another scenario the link would also switch the sheet back to the base scenario, which is not clear.
        if (model.scenario == null && !designView && rangeSizing is { offersDesignView: true } && gui.BuildLink(LSs.RangeAnalysisShowDesignValues)) {
            table.ShowDesignValues();
        }
    }

    /// <summary>
    /// Returns the actual full-load speed of the sized sheet, as a percentage or a range of percentages of the chests, or
    /// <see langword="null"/> if it is not known.
    /// </summary>
    private string? ActualFullLoadSpeedText() {
        if (rangeSizing is not RangeSizing { excessShare: not null } sizing) {
            return null;
        }

        double[] speeds = [.. model.links.Select(sizing.ActualFullLoadSpeed).OfType<double>()];

        if (speeds.Length == 0) {
            return null;
        }

        double min = speeds.Min(), max = speeds.Max();
        string text = DataUtils.FormatAmount((float)min, UnitOfMeasure.Percent);

        if (max - min > 0.005) {
            text += "–" + DataUtils.FormatAmount((float)max, UnitOfMeasure.Percent);
        }

        return LSs.RangeAnalysisActualFullLoadSpeed.L(text);
    }

    private void BuildSummary(ImGui gui, ProductionTable table) {
        bool isRoot = table == model;
        if (!isRoot && !table.containsDesiredProducts) {
            return;
        }

        int elementsPerRow = MathUtils.Floor((flatHierarchyBuilder.width - 2f) / 4f);
        gui.spacing = 1f;
        Padding pad = new Padding(1f, 0.2f);
        using (gui.EnterGroup(pad)) {
            gui.BuildText(LSs.ProductionTableDesiredProducts);
            using var grid = gui.EnterInlineGrid(3f, 1f, elementsPerRow);
            foreach (var link in table.links.ToList()) {
                if (link.amount != 0f) {
                    grid.Next();
                    DrawDesiredProduct(gui, link);
                }
            }

            grid.Next();
            if (gui.BuildButton(Icon.Plus, SchemeColor.Primary, SchemeColor.PrimaryAlt, size: 2.5f)) {
                AddDesiredProductAtLevel(table);
            }
        }

        if (gui.isBuilding) {
            gui.DrawRectangle(gui.lastRect, SchemeColor.Background, RectangleBorder.Thin);
        }

        if (HasTableIngredients(table)) {
            using (gui.EnterGroup(pad)) {
                gui.BuildText(isRoot ? LSs.ProductionTableSummaryIngredients : LSs.ProductionTableImportIngredients);
                var grid = gui.EnterInlineGrid(3f, 1f, elementsPerRow);
                BuildTableIngredients(gui, table, table, ref grid);
                grid.Dispose();
            }

            if (gui.isBuilding) {
                gui.DrawRectangle(gui.lastRect, SchemeColor.Background, RectangleBorder.Thin);
            }
        }

        // In the range analysis mode the summary can list goods that the shown state does not produce; the group is only drawn if it has some.
        if (table.flow.Length > 0 && (table.flow[^1].amount > 0 || rangeSizing != null)) {
            ImGui.Context? context = null;
            ImGuiUtils.InlineGridBuilder grid = default;
            void initializeGrid(ImGui gui) {
                context = gui.EnterGroup(pad);
                gui.BuildText(isRoot ? LSs.ProductionTableExtraProducts : LSs.ProductionTableExportProducts);
                grid = gui.EnterInlineGrid(3f, 1f, elementsPerRow);
            }

            BuildTableProducts(gui, table, table, ref grid, true, initializeGrid);

            if (context != null) {
                grid.Dispose();
                context.Value.Dispose();

                if (gui.isBuilding) {
                    gui.DrawRectangle(gui.lastRect, SchemeColor.Background, RectangleBorder.Thin);
                }
            }
        }
    }
}
