using System.Collections.Generic;
using System.Text;

public class PinRecipesManager
{

    public XUi XUI { get; private set; }

    public EntityPlayerLocal Player { get; private set; }

    private static PinRecipesManager instance = null;

    public List<PinnedRecipeSDO> Recipes = new List<PinnedRecipeSDO>();

    private sealed class SavedPinnedRecipe
    {
        public readonly string RecipeName;
        public readonly int Count;
        public readonly int CraftingTier;
        public readonly string Signature;

        public SavedPinnedRecipe(string recipeName, int count, int craftingTier, string signature)
        {
            RecipeName = recipeName;
            Signature = signature;
            Count = count;
            CraftingTier = craftingTier;
        }
    }

    private readonly Dictionary<int, List<SavedPinnedRecipe>> _savedRecipesByPlayer =
        new Dictionary<int, List<SavedPinnedRecipe>>();

    public List<XUiC_PinnedRecipe> Slots = new List<XUiC_PinnedRecipe>();

    public List<XUiC_PinRecipes> Windows = new List<XUiC_PinRecipes>();

    private const int PlayerDataMarker = 0x4F435052;

    public static byte FileVersion = 5;

    public XUiC_CraftingWindowGroup CraftArea = null;

    public static bool IsMenuOpen()
    {
        if (HasInstance == false) return false;
        return Instance.MenusOpen > 0;
    }

    private readonly HashSet<GUIWindow> windowsWithActionSet = new HashSet<GUIWindow>();

    public int MenusOpen => windowsWithActionSet.Count;

    public void OnActionSetEnabled(GUIWindow window)
    {
        if (windowsWithActionSet.Add(window) && windowsWithActionSet.Count == 1)
            SetWidgetsDirty();
    }

    public void OnActionSetDisabled(GUIWindow window)
    {
        if (windowsWithActionSet.Remove(window) && windowsWithActionSet.Count == 0)
            SetWidgetsDirty();
    }

    public static PinRecipesManager OptInstance => instance;

    public static PinRecipesManager Instance
    {
        get
        {
            if (instance != null) return instance;
            return new PinRecipesManager();
        }
    }

    public static bool HasInstance => instance != null;

    public static bool HasRecipes => HasInstance && instance.Recipes.Count > 0;

    private PinRecipesManager()
    {
        instance = this;
    }

    // Unload and reset singleton
    public static void Clear()
    {
        if (instance == null) return;
        instance.DetachPlayerAndInventory();
        instance.Recipes.Clear();
        instance.Slots.Clear();
        instance.Windows.Clear();
        instance.windowsWithActionSet.Clear();
        instance._savedRecipesByPlayer.Clear();
        instance.CraftArea = null;
        instance = null;
    }

    public void AttachPlayerAndInventory(XUi xui)
    {
        if (XUI != null && XUI != xui)
            DetachPlayerAndInventory();
        int previousEntityId = Player?.entityId ?? -1;
        XUI = xui; Player = xui?.playerUI?.entityPlayer;
        if (Player != null && Player.entityId != previousEntityId)
            LoadRecipesForPlayer(Player.entityId);
        if (xui?.PlayerInventory != null)
        {
            xui.PlayerInventory.OnBackpackItemsChanged -= OnInventoryChanged;
            xui.PlayerInventory.OnBackpackItemsChanged += OnInventoryChanged;
            xui.PlayerInventory.OnToolbeltItemsChanged -= OnInventoryChanged;
            xui.PlayerInventory.OnToolbeltItemsChanged += OnInventoryChanged;
        }
        if (QuestEventManager.Current != null)
        {
            QuestEventManager.Current.SkillPointSpent -= OnSkillPointSpent;
            QuestEventManager.Current.SkillPointSpent += OnSkillPointSpent;
        }
        OnInventoryChanged(); OnSkillsChanged(); // Update the stats when attached
    }

    public void DetachPlayerAndInventory()
    {
        if (Player != null) StoreRecipesForPlayer(Player.entityId);
        if (XUI?.PlayerInventory != null) XUI.PlayerInventory.OnBackpackItemsChanged -= OnInventoryChanged;
        if (XUI?.PlayerInventory != null) XUI.PlayerInventory.OnToolbeltItemsChanged -= OnInventoryChanged;
        if (QuestEventManager.Current != null) QuestEventManager.Current.SkillPointSpent -= OnSkillPointSpent;
        XUI = null; Player = null;
    }

    private void OnInventoryChanged()
    {
        foreach (var recipe in Recipes)
            recipe.OnInventoryChanged();
        SetWidgetsDirty();
    }

    public void SetCraftArea(XUiC_CraftingWindowGroup area, bool force = false)
    {
        if (CraftArea == area && !force) return;
        // Set first, as counting reads the workstation input from it
        CraftArea = area;
        foreach (var recipe in Recipes)
        {
            recipe.UpdateCraftArea(area);
            recipe.OnInventoryChanged();
        }
        SetWidgetsDirty();
    }

    // Recount when the contents of the open workstation change
    public void RefreshCraftArea(XUiC_CraftingWindowGroup area)
    {
        if (area != null && CraftArea == area)
            SetCraftArea(area, true);
    }

    private void OnSkillPointSpent(string skillName)
    {
        OnSkillsChanged();
    }

    public void OnSkillsChanged()
    {
        foreach (var recipe in Recipes)
            recipe.OnUserStatsChanged();
        foreach (var slot in Slots)
            slot.ReAssign();
        SetWidgetsDirty();
    }

    // Input slots that crafting takes ingredients from, if the window has
    // any. What goes into the forge is only there to be melted down.
    public static XUiC_WorkstationInputGrid GetCraftingInput(XUiC_CraftingWindowGroup area)
    {
        var workstation = area as XUiC_WorkstationWindowGroup;
        if (workstation == null) return null;
        var input = workstation.inputWindow as XUiC_WorkstationInputGrid;
        return input is XUiC_WorkstationMaterialInputGrid ? null : input;
    }

    public static XUiC_CraftingWindowGroup GetOpenCraftingWindow()
    {
        if (instance == null) return null;
        return instance.CraftArea;
    }

    public void SetWidgetsDirty()
    {
        // Update main and all children
        foreach (var ui in Windows)
            ui.SetAllChildrenDirty();
    }

    // Refresh the shared loot window on "Unpin"
    // Currently only refreshes "grab" icon
    public void RefreshContainers()
    {
        var loot = XUI?.FindWindowGroupByName(XUiC_LootWindowGroup.ID);
        if (loot != null && loot.IsOpen)
            loot.RefreshBindingsSelfAndChildren();
    }

    // We only really support one window currently
    public void RegisterWindow(XUiC_PinRecipes widget)
    {
        Windows.Add(widget);
    }

    // Do not pass any updates when unregistered
    public void UnregisterWindow(XUiC_PinRecipes widget)
    {
        Windows.Remove(widget);
    }

    // Make sure to update when slot changes
    private void HandleSlotUpdate(int slot)
    {
        if (slot >= Slots.Count) return;
        if (slot >= Recipes.Count) Slots[slot].SetRecipe(null);
        else Slots[slot].SetRecipe(Recipes[slot]);
    }

    // Register widget controller for one pinned recipe
    public void RegisterSlot(XUiC_PinnedRecipe widget)
    {
        Slots.Add(widget);
        HandleSlotUpdate(Slots.Count - 1);
    }

    // Unregister widget controller for one pinned recipe
    public void UnregisterSlot(XUiC_PinnedRecipe widget)
    {
        Slots.Remove(widget);
        // Not properly implemented
        // We don't really need it!
    }


    // Add a recipe and amount to the queued pins
    // Note: only a few may be shown on the screen
    public void PinRecipe(Recipe recipe, int amount)
    {
        Recipes.Add(new PinnedRecipeSDO(recipe, amount, CraftArea));
        HandleSlotUpdate(Recipes.Count - 1);
        SetWidgetsDirty();
    }

    // Remove a pin from the queue (for whatever reason)
    // Make sure to show any more queued recipes instead
    public bool UnpinRecipe(PinnedRecipeSDO rdo)
    {
        int slot = Recipes.IndexOf(rdo);
        if (slot == -1) return false;
        Recipes.RemoveAt(slot);
        for (int i = slot; i < Slots.Count; i++)
            HandleSlotUpdate(i);
        // Update "grab" button
        RefreshContainers();
        SetWidgetsDirty();
        return true;
    }

    // There is a weird edge case, as you can run the game twice from
    // the same steam account. When you connect one to the other, you
    // will end up with the same "EOS ID", thus only one user profile.
    // Without our "fix", the recipes would then get somewhat synced.
    // I believe under the hood this may also trigger other edge cases.
    // Btw. we store into `Saves/{World}/{SaveGame}/Player/EOS_XYZ.ttp`
    public void ReadPlayerData(PooledBinaryReader br, int entityId, StreamModeRead streamMode)
    {
        List<SavedPinnedRecipe> savedRecipes = new List<SavedPinnedRecipe>();
        long startPosition = br.BaseStream.Position;
        bool hasMarker = br.BaseStream.Length - startPosition >= sizeof(int)
            && br.ReadInt32() == PlayerDataMarker;
        bool hasData = hasMarker;
        byte fileVersion = 0;
        if (hasMarker)
        {
            fileVersion = br.ReadByte();
        }
        else if (streamMode == StreamModeRead.Persistency && startPosition < br.BaseStream.Length)
        {
            br.BaseStream.Position = startPosition;
            fileVersion = br.ReadByte();
            hasData = true;
        }
        else
        {
            br.BaseStream.Position = startPosition;
        }

        if (hasData)
        {
            int count = br.ReadInt32();
            if (count < 0 || count > 1000)
            {
                Log.Warning("OcbPinRecipes: Ignoring invalid pinned-recipe count: " + count);
                count = 0;
            }
            for (int index = 0; index < count; ++index)
            {
                if (br.BaseStream.Length - br.BaseStream.Position < sizeof(int) * 2)
                {
                    Log.Warning("OcbPinRecipes: Truncated pinned-recipe data");
                    break;
                }
                int amount = Utils.FastMax(1, Utils.FastMin(br.ReadInt32(), 9999));
                int tier = br.ReadInt32();
                if (tier < -1)
                    tier = -1;
                if (fileVersion < 3)
                {
                    // Old saves only hold a hash that does not survive a restart
                    br.ReadInt32();
                    Log.Warning("OcbPinRecipes: Cannot restore recipe pinned with an old version");
                    continue;
                }
                string recipeName = br.ReadString();
                string signature = fileVersion >= 5 ? br.ReadString() : string.Empty;
                savedRecipes.Add(new SavedPinnedRecipe(recipeName, amount, tier, signature));
            }
        }
        else if (streamMode == StreamModeRead.Persistency)
        {
            Log.Warning("OcbPinRecipes: Vanilla game detected, user data will be upgraded");
        }

        _savedRecipesByPlayer[entityId] = savedRecipes;
        if (Player != null && Player.entityId == entityId)
            LoadRecipesForPlayer(entityId);
    }

    // Identifies one of several recipes that produce the same item
    private static string GetRecipeSignature(Recipe recipe)
    {
        var signature = new StringBuilder();
        signature.Append(recipe.craftingArea).Append('|').Append(recipe.count);
        foreach (ItemStack ingredient in recipe.ingredients)
            signature.Append('|').Append(ingredient.itemValue.ItemClass.GetItemName())
                .Append(':').Append(ingredient.count);
        return signature.ToString();
    }

    // Falls back to the first recipe for the item if the data has changed
    private static Recipe FindRecipe(string recipeName, string signature)
    {
        List<Recipe> recipes = CraftingManager.GetRecipes(recipeName);
        return recipes.Find(recipe => GetRecipeSignature(recipe) == signature)
            ?? recipes.Find(recipe => recipe.ingredients.Count > 0 && !recipe.materialBasedRecipe)
            ?? CraftingManager.GetRecipe(recipeName);
    }

    private void StoreRecipesForPlayer(int entityId)
    {
        List<SavedPinnedRecipe> savedRecipes = new List<SavedPinnedRecipe>();
        foreach (PinnedRecipeSDO recipe in Recipes)
            savedRecipes.Add(new SavedPinnedRecipe(recipe.Recipe.GetName(),
                recipe.Count, recipe.CraftingTier, GetRecipeSignature(recipe.Recipe)));
        _savedRecipesByPlayer[entityId] = savedRecipes;
    }

    private void LoadRecipesForPlayer(int entityId)
    {
        Recipes.Clear();
        if (_savedRecipesByPlayer.TryGetValue(entityId, out List<SavedPinnedRecipe> savedRecipes))
        {
            foreach (SavedPinnedRecipe savedRecipe in savedRecipes)
            {
                Recipe recipe = FindRecipe(savedRecipe.RecipeName, savedRecipe.Signature);
                if (recipe != null)
                    Recipes.Add(new PinnedRecipeSDO(recipe, savedRecipe.Count, CraftArea, savedRecipe.CraftingTier));
            }
        }
        for (int index = 0; index < Slots.Count; index++)
            HandleSlotUpdate(index);
        SetWidgetsDirty();
    }

    // Append the matching player's pinned recipes to their player data
    public void WritePlayerData(PooledBinaryWriter bw, int entityId)
    {
        List<SavedPinnedRecipe> savedRecipes;
        if (Player != null && Player.entityId == entityId)
        {
            StoreRecipesForPlayer(entityId);
            savedRecipes = _savedRecipesByPlayer[entityId];
        }
        else if (!_savedRecipesByPlayer.TryGetValue(entityId, out savedRecipes))
        {
            savedRecipes = new List<SavedPinnedRecipe>();
        }

        bw.Write(PlayerDataMarker);
        bw.Write(FileVersion);
        bw.Write(savedRecipes.Count);
        foreach (SavedPinnedRecipe recipe in savedRecipes)
        {
            bw.Write(recipe.Count);
            bw.Write(recipe.CraftingTier);
            bw.Write(recipe.RecipeName);
            bw.Write(recipe.Signature);
        }
    }

    // We can't use Equals since `Seed` is different!?
    private bool IsValidItemValue(ItemValue a, ItemValue b)
    {
        if (a == null)
        {
            return b == null;
        }
        else if (b == null)
        {
            return false;
        }
        else if (a.HasQuality)
        {
            return b.HasQuality
                && a.type == b.type
                && a.Quality == b.Quality;
        }
        else
        {
            return a.type == b.type;
        }
    }

    private bool IsValidItemValue(ItemStack a, ItemStack b)
    {
        return IsValidItemValue(a?.itemValue, b?.itemValue);
    }

    private int GetAvailableItems(ItemStack wanted, ItemStack[] bag)
    {
        int available = 0;
        foreach (ItemStack item in bag)
        {
            if (item == null || item.IsEmpty()) continue;
            if (!IsValidItemValue(item, wanted)) continue;
            available += item.count;
            if (available >= wanted.count) break;
        }
        return Utils.FastMin(available, wanted.count);
    }

    // Remove items from container (decreasing count in `taken`)
    private bool RemoveFromContainer(ItemStack[] container, ItemStack taken)
    {
        bool changed = false;
        for (int i = 0; i < container.Length; i += 1)
        {
            // Check if container has the specific item in this slot
            if (container[i] == null || container[i].IsEmpty()) continue;
            if (!IsValidItemValue(container[i], taken)) continue;
            // Check if we have less than we want
            // Full stack will be taken, left empty
            if (container[i].count <= taken.count)
            {
                taken.count -= container[i].count;
                container[i].Clear();
                changed = true;
            }
            // Otherwise stack has all we need
            else if (container[i].count > 0)
            {
                container[i].count -= taken.count;
                taken.count = 0;
                changed = true;
                break;
            }
        }
        return changed;
    }


    private Dictionary<int, int> ingredients = new Dictionary<int, int>();

    public bool GrabRequiredItems(XUiM_PlayerInventory inventory,
        ref ItemStack[] items, List<PinnedRecipeSDO> recipes)
    {
        bool changed = false;
        // Re-use container
        ingredients.Clear();
        // Cant do one by one, as it will not sum up the
        // wanted ingredients (would only add the maximum)
        foreach (PinnedRecipeSDO recipe in recipes)
        {
            foreach (PinnedIngredientSDO ingredient in recipe.Ingredients)
            {
                int type = ingredient.ItemValue.type;
                var wanted = ingredient.Needed - ingredient.Available;
                if (wanted <= 0) continue; // Already enough?
                if (ingredients.ContainsKey(type))
                    ingredients[type] += wanted;
                else ingredients.Add(type, wanted);
            }
        }
        // Try to grab items for all ingredients
        foreach (var ingredient in ingredients)
        {
            var iv = new ItemValue(ingredient.Key);
            var stack = new ItemStack(iv, ingredient.Value);
            int take = stack.count = GetAvailableItems(stack, items);
            // Abort if nothing to be taken
            if (stack.count == 0) continue;
            // Ignore return value, since it will only
            // return true if all items have been added
            // It will still take items partially though
            inventory.AddItem(stack);
            // Check if any items are taken at all
            if (stack.count == take) continue;
            // Calculate items to remove from container
            stack.count = take - stack.count;
            changed |= RemoveFromContainer(items, stack);
        }
        // Re-use container
        ingredients.Clear();
        return changed;
    }

    private void GrabIngredients(TEFeatureStorage container)
    {
        if (XUI == null) return;
        if (container == null) return;
        var inventory = XUI.PlayerInventory;
        if (inventory == null) return;
        ItemStack[] slots = new ItemStack[container.ItemGrid.Length];
        for (int index = 0; index < slots.Length; index++)
            slots[index] = container.ItemGrid[index].Clone();
        if (GrabRequiredItems(inventory, ref slots, Recipes))
        {
            for (int index = 0; index < slots.Length; index++)
                container.UpdateSlot(index, slots[index]);
            container.SetModified();
        }
    }

    public void GrabIngredients()
    {
        if (XUI?.LootContainer != null)
            GrabIngredients(XUI.LootContainer);
    }

}
