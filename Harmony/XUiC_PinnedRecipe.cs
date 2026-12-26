using System.Collections.Generic;
using UnityEngine;

public class XUiC_PinnedRecipe : XUiController
{

    private PinnedRecipeSDO RDO;
    public Recipe Recipe => RDO?.Recipe;
    public int Amount => RDO == null ? -1 : RDO.Count;

    // Add count into title (if more than one)
    public string Title
    {
        get
        {
            if (RDO?.Recipe == null) return RDO?.Title;
            // Includes perks and the crafting output setting
            int count = XUiM_Recipes.GetRecipeCraftOutputCount(xui, RDO.Recipe);
            return count == 1 ? RDO.Title
                : string.Format("{0} [ff6033](x{1})[-]", RDO.Title, count);
        }
    }

    public string IconImg => RDO?.IconImg;
    public string IconTint => RDO?.IconTint;

    public bool IsLocked => RDO != null && RDO.IsLocked;
    public bool IsCraftable => RDO != null && RDO.IsCraftable;
    public bool IsCorrectArea => RDO != null && RDO.CorrectArea;

    private XUiC_PinnedRecipeIngredient[] uiIngredients;

    public void SetRecipe(PinnedRecipeSDO dto)
    {
        RDO = dto;
        ReAssign();
    }

    public void ReAssign()
    {
        if (RDO == null) return;
        // Reset existing ingredients on the UI
        for (int n = 0; n < uiIngredients.Length; n++)
        {
            uiIngredients[n].SetIngredient(null);
        }
        // Add ingredients for the current recipe
        for (int i = 0, n = 0; i < RDO.Ingredients.Count
            && n < uiIngredients.Length; i++)
        {
            var ingredient = RDO.GetIngredient(i);
            if (ingredient != null && ingredient.Need > 0)
            {
                uiIngredients[n++].SetIngredient(ingredient);
            }
        }
        IsDirty = true;
    }

    public override void OnOpen()
    {
        base.OnOpen();
        PinRecipesManager.Instance
            .RegisterSlot(this);
    }

    public override void OnClose()
    {
        base.OnClose();
        PinRecipesManager.Instance
            .UnregisterSlot(this);
    }

    public override void Init()
    {
        base.Init();
        // Collect all UI placeholders for pinned recipes
        uiIngredients = GetChildrenByType<XUiC_PinnedRecipeIngredient>();
        // Connect our event handlers if elements are found
        if (GetChildById("Unpin") is XUiController unpin) unpin.OnPress += OnUnpin;
        if (GetChildById("Decrement") is XUiController decrement) decrement.OnPress += OnDecrement;
        if (GetChildById("Increment") is XUiController increment) increment.OnPress += OnIncrement;
        if (GetChildById("Craft") is XUiController craft) craft.OnPress += OnCraft;
        OnScroll += HandleScroll;
        ForwardScroll(this);
        IsDirty = true;
    }

    public override void Cleanup()
    {
        base.Cleanup();
        uiIngredients = null;
        if (GetChildById("Unpin") is XUiController unpin) unpin.OnPress -= OnUnpin;
        if (GetChildById("Decrement") is XUiController decrement) decrement.OnPress -= OnDecrement;
        if (GetChildById("Increment") is XUiController increment) increment.OnPress -= OnIncrement;
        if (GetChildById("Craft") is XUiController craft) craft.OnPress -= OnCraft;
        OnScroll -= HandleScroll;
    }

    // Elements with their own events (tooltips, clicks) catch the scroll
    // wheel without passing it on, so hand it over to the pin ourselves
    private void ForwardScroll(XUiController parent)
    {
        foreach (XUiController child in parent.Children)
        {
            if (child.ViewComponent?.EventOnScroll == true)
                child.OnScroll += HandleScroll;
            ForwardScroll(child);
        }
    }

    public override void Update(float _dt)
    {
        base.Update(_dt);
        if (IsDirty == false) return;
        if (!XUi.IsGameRunning()) return;
        ViewComponent.IsVisible = (Recipe != null);
        RefreshBindings();
        IsDirty = false;
    }

    public override bool GetBindingValueInternal(ref string value, string bindingName)
    {
        switch (bindingName)
        {
            case "title":
                value = Title;
                return true;
            case "icon":
                value = IconImg;
                return true;
            case "iconTint":
                value = IconTint;
                return true;
            case "amount":
                value = Amount.ToString();
                return true;
            case "quality":
                value = RDO == null ? "[NA]" :
                    RDO.CraftingTier.ToString();
                return true;
            case "hasQuality":
                value = RDO == null ? "False" :
                    RDO.HasQuality().ToString();
                return true;
            case "isVisible":
                value = (Recipe != null).ToString();
                return true;
            case "canCraft":
                value = (IsCraftable && IsCorrectArea).ToString();
                return true;
            case "isCorrectArea":
                value = (IsCorrectArea).ToString();
                return true;
            case "isRecipeLocked":
                value = (IsLocked).ToString();
                return true;
            case "showDecrement":
                value = (Amount > 1 && PinRecipesManager.
                    Instance.MenusOpen > 0).ToString();
                return true;
            case "showIncrement":
                value = (Amount != -1 && PinRecipesManager.
                    Instance.MenusOpen > 0).ToString();
                return true;
        }
        value = "";
        return false;
    }

    private void OnUnpin(XUiController sender, int mouseButton)
    {
        PinRecipesManager.Instance.UnpinRecipe(RDO);
    }

    private void OnIncrement(XUiController sender, int mouseButton)
    {
        if (RDO == null) return;
        int factor = IsShiftPressed ? 10 : 1;
        RDO.SetCount(RDO.Count + factor);
        SetAllChildrenDirty();
    }

    private void OnDecrement(XUiController sender, int mouseButton)
    {
        if (RDO == null) return;
        if (RDO.Count < 2) return;
        int factor = IsShiftPressed ? 10 : 1;
        int count = RDO.Count - factor;
        if (count < 1) count = 1;
        RDO.SetCount(count);
        SetAllChildrenDirty();
    }

    // Scroll through different recipes for same item
    private void HandleAltScroll(float delta)
    {
        if (RDO == null) return;
        string name = RDO.Recipe.GetName();
        List<Recipe> recipes = PinRecipesManager.GetAvailableRecipes(name);
        recipes.RemoveAll(x => x.ingredients.Count == 0 || x.materialBasedRecipe);
        var mgr = PinRecipesManager.OptInstance;
        if (mgr == null || recipes.Count == 0) return;
        // Is -1 if the settings hide the pinned recipe by now
        var idx = recipes.IndexOf(RDO.Recipe);
        idx += (int)(delta * 10f);
        if (idx < 0) idx = recipes.Count - 1;
        if (idx >= recipes.Count) idx = 0;
        RDO.UpdateRecipe(recipes[idx]);
        SetRecipe(RDO); // Update Myself
    }

    // Scroll through different qualities for recipe
    private void HandleQualityScroll(float delta)
    {
        if (RDO == null) return;
        if (PinRecipes.NoQuality) return;
        var klass = Recipe.GetOutputItemClass();
        if (!klass.ShowQualityBar) return;
        // Hardcoded to 6 in vanilla
        var maxq = RDO.MaxQuality();
        if (maxq <= 0) return;
        var tier = RDO.CraftingTier + (int)(delta * 10);
        if (tier < 1) tier = maxq;
        else if (tier > maxq) tier = 1;
        RDO.CraftingTier = tier;
        RDO.UpdateRecipe(RDO.Recipe, true);
        SetRecipe(RDO); // Update Myself
    }

    static bool IsAltPressed => Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
    static bool IsShiftPressed => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

    private void HandleScroll(XUiController sender, float delta)
    {
        if (RDO == null) return;
        var mgr = PinRecipesManager.OptInstance;
        if (mgr == null) return;
        // Handle alternative recipe scroll
        if (IsAltPressed)
        {
            if (IsShiftPressed)
            {
                // Handle quality alternation
                HandleQualityScroll(delta);
            }
            else
            {
                // Handle recipe alternation
                HandleAltScroll(delta);
            }
        }
        else
        {
            // Handle increased amount (shift) scroll
            float factor = IsShiftPressed ? 100f : 10f;
            RDO.SetCount(RDO.Count + (int)(delta * factor));
        }
        SetAllChildrenDirty();
    }

    // Queue an adjusted recipe after validating all crafting requirements
    // Note: maybe we should enforce an update of the cached values?
    private void OnCraft(XUiController _sender, int _mouseButton)
    {
        if (!PinRecipesManager.HasInstance) return;

        // Get the crafting area if one is open
        XUiC_CraftingWindowGroup craftArea =
            PinRecipesManager.Instance.CraftArea;
        // Return if we can't craft anywhere
        if (craftArea == null) return;

        // Check if the recipe is actually unlocked
        if (!XUiM_Recipes.GetRecipeIsUnlocked(xui, Recipe)) return;
        if (!RDO.CraftingRequirementsValid(craftArea)) return;
        if (!PinRecipesManager.IsRecipeAvailable(Recipe, craftArea)) return;
        // ItemClass klass = ItemClass.GetForId(recipe.itemValueType);

        EntityPlayerLocal player = xui.playerUI.entityPlayer;
        // Keep one entry per item, as inventory checks look at each on its own
        List<ItemStack> needed = new List<ItemStack>();
        bool hasQualityIngredient = false;
        // Process all ingredients and adjust counts
        foreach (var ingredient in RDO.Ingredients)
        {
            ingredient.RecalcNeeded(player);
            var itemValue = ingredient.Ingredient.itemValue;
            int count = ingredient.Need;
            // This is the case for e.g. car batteries
            if (itemValue.HasQuality) hasQualityIngredient = true;
            if (count <= 0) continue;
            ItemStack entry = needed.Find(x => x.itemValue.type == itemValue.type);
            if (entry != null) entry.count += count;
            else needed.Add(new ItemStack(itemValue.Clone(), count));
        }
        int amount = Amount;
        XUiC_WorkstationInputGrid inputGrid =
            PinRecipesManager.GetCraftingInput(craftArea);
        bool useWorkstationInput = !hasQualityIngredient
            && inputGrid != null
            && inputGrid.HasItems(needed, amount);
        if (!useWorkstationInput && !xui.PlayerInventory.HasItems(needed, amount)) return;
        // Cancelling refunds the queued ingredients once per remaining craft,
        // so quality items are queued one by one with the items actually used
        int batchSize = hasQualityIngredient ? 1 : amount;
        int queued = 0;
        while (queued < amount)
        {
            Recipe batch = CreateQueueRecipe();
            batch.AddIngredients(needed);
            // Enqueue items to crafted after requirements are checked
            if (!craftArea.AddItemToQueue(batch, batchSize)) break;
            // Consume from the source that satisfied the full ingredient list
            if (useWorkstationInput)
            {
                inputGrid.RemoveItems(needed, batchSize);
            }
            else
            {
                List<ItemStack> removed = new List<ItemStack>();
                foreach (ItemStack entry in needed)
                    if (entry.itemValue.HasQuality)
                        RemoveQualityItems(entry.itemValue.type,
                            entry.count * batchSize, removed);
                // Also tells the UI about the slots changed above
                xui.PlayerInventory.RemoveItems(needed.FindAll(
                    x => !x.itemValue.HasQuality), batchSize, removed);
                if (hasQualityIngredient)
                {
                    batch.ingredients.Clear();
                    batch.AddIngredients(removed);
                }
            }
            queued += batchSize;
        }
        if (queued < amount)
        {
            GameManager.ShowTooltip(player, Localization.Get("xuiCraftQueueFull"));
            if (queued == 0) return;
        }
        if (craftArea is XUiC_WorkstationWindowGroup workstation)
        {
            if (workstation.fuelWindow is XUiC_WorkstationFuelGrid grid)
            {
                if (RDO.CraftingRequirementsValid(workstation))
                {
                    grid.TurnOn();
                }
            }
            // Vanilla now gets this info directly?
            // FieldHasQueueChanged.SetValue(workstation, true);
        }
        // Unpin the recipe once it fulfilled its purpose
        if (queued >= amount)
        {
            PinRecipesManager.Instance.UnpinRecipe(RDO);
        }
        else
        {
            RDO.SetCount(amount - queued);
            SetAllChildrenDirty();
        }
    }

    // The game removes whatever comes first, so we pick the slots ourselves
    private void RemoveQualityItems(int type, int count, List<ItemStack> removed)
    {
        Bag bag = xui.PlayerInventory.Backpack;
        Inventory toolbelt = xui.PlayerInventory.Toolbelt;
        var found = new List<(ItemStack stack, System.Action clear)>();
        for (int i = 0; i < bag.SlotCount; i++)
        {
            int slot = i;
            ItemStack stack = bag.ItemGrid[slot];
            if (PinRecipesManager.IsUsable(stack, type))
                found.Add((stack.Clone(), () => bag.SetSlot(slot, ItemStack.Empty.Clone())));
        }
        for (int i = 0; i < toolbelt.Length; i++)
        {
            int slot = i;
            ItemStack stack = toolbelt.GetStackAt(slot);
            if (PinRecipesManager.IsUsable(stack, type))
                found.Add((stack.Clone(), () => toolbelt.SetItem(slot, ItemStack.Empty.Clone())));
        }
        found.Sort((a, b) => PinRecipesManager
            .CompareForUse(a.stack.itemValue, b.stack.itemValue));
        for (int n = 0; n < found.Count && n < count; n++)
        {
            removed.Add(found[n].stack);
            found[n].clear();
        }
    }

    // Copy of the pinned recipe with all effects applied, for the queue
    private Recipe CreateQueueRecipe()
    {
        return new Recipe()
        {
            itemValueType = Recipe.itemValueType,
            // Apply craft output count effect (what to actually produce)
            count = XUiM_Recipes.GetRecipeCraftOutputCount(xui, Recipe),
            craftingArea = Recipe.craftingArea,
            craftExpGain = Recipe.craftExpGain,
            craftingTime = XUiM_Recipes.GetRecipeCraftTime(xui, Recipe),
            craftingToolType = Recipe.craftingToolType,
            craftingTier = RDO.CraftingTier,
            tags = Recipe.tags,
            UseIngredientModifier = false
        };
    }

}
