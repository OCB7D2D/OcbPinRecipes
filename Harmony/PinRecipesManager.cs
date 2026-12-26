using System.Collections.Concurrent;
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

    // Player data is read and written on network threads, so those only use
    // this store. The lists in it are never changed once they are added.
    private static readonly ConcurrentDictionary<int, List<SavedPinnedRecipe>>
        savedRecipesByPlayer = new ConcurrentDictionary<int, List<SavedPinnedRecipe>>();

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
        // A dedicated server has stored data, but may have no instance
        instance?.ClearInstance();
        savedRecipesByPlayer.Clear();
    }

    private void ClearInstance()
    {
        DetachPlayerAndInventory();
        Recipes.Clear();
        Slots.Clear();
        Windows.Clear();
        windowsWithActionSet.Clear();
        CraftArea = null;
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
            recipe.UpdateCraftArea(area);
        // Also picks up perk changes from gear or buffs
        OnSkillsChanged();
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

    // Refresh container grab buttons when pins change
    public void RefreshContainers()
    {
        var loot = XUI?.FindWindowGroupByName(XUiC_LootWindowGroup.ID);
        if (loot != null && loot.IsOpen)
            loot.RefreshBindingsSelfAndChildren();
        var bag = XUI?.FindWindowGroupByName(XUiC_BagStorageWindowGroup.ID);
        if (bag != null && bag.IsOpen)
            bag.RefreshBindingsSelfAndChildren();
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
        RefreshContainers();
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
    public static void ReadPlayerData(PooledBinaryReader br, int entityId, StreamModeRead streamMode)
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

        savedRecipesByPlayer[entityId] = savedRecipes;
        // Loading updates the UI, which only the main thread may do. Else
        // the recipes are loaded once the player gets attached.
        if (ThreadManager.IsMainThread() && instance?.Player != null
            && instance.Player.entityId == entityId)
            instance.LoadRecipesForPlayer(entityId);
    }

    // The game collects player data on the main thread before it is saved
    // or sent, so copy our pins at the same time
    public void SnapshotPlayer(EntityPlayer player)
    {
        if (Player != null && player != null && Player.entityId == player.entityId)
            StoreRecipesForPlayer(Player.entityId);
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

    // Whether the game settings allow the recipe in the given crafting
    // window. Without a window it is enough if it can be crafted anywhere.
    public static bool IsRecipeAvailable(Recipe recipe,
        XUiC_CraftingWindowGroup window = null)
    {
        if (!World.BiomeProgressionEnabled
            && recipe.tags.Test_AnySet(XUiM_Recipes.biomeprogressionTag)) return false;
        if (ItemClass.MaxTechType < ItemClass.ItemTechTypes.T3
            && recipe.GetOutputItemClass().ItemTechType > ItemClass.MaxTechType) return false;
        if (recipe.craftingArea == "forge" && recipe.tags.Test_AnySet(XUiM_Recipes.DisableSmelter
            ? XUiM_Recipes.useSmelterTag : XUiM_Recipes.replaceSmelterTag)) return false;
        if (window != null && !string.IsNullOrEmpty(window.Workstation))
            return XUiM_Recipes.WorkstationCrafting;
        bool isBackpackRecipe = string.IsNullOrEmpty(recipe.craftingArea);
        bool inBackpack = isBackpackRecipe
            && XUiM_Recipes.BackpackCrafting != BackpackCraftingOptions.Disabled
            && XUiM_Recipes.FilterByBackpackSandboxSetting(recipe);
        if (window != null) return inBackpack;
        // Backpack recipes can also be crafted at the workbench
        return inBackpack || XUiM_Recipes.WorkstationCrafting;
    }

    // Recipes for an item that the game settings allow
    public static List<Recipe> GetAvailableRecipes(string recipeName)
    {
        List<Recipe> recipes = CraftingManager.GetRecipes(recipeName);
        recipes.RemoveAll(recipe => !IsRecipeAvailable(recipe));
        return recipes;
    }

    // Keeps pins the settings currently hide, so they are not lost. Falls
    // back to another recipe for the item if the data has changed.
    private static Recipe FindRecipe(string recipeName, string signature)
    {
        List<Recipe> recipes = CraftingManager.GetRecipes(recipeName);
        return recipes.Find(recipe => GetRecipeSignature(recipe) == signature)
            ?? GetAvailableRecipes(recipeName).Find(IsPinnable)
            ?? recipes.Find(IsPinnable);
    }

    private static bool IsPinnable(Recipe recipe)
    {
        return recipe.ingredients.Count > 0 && !recipe.materialBasedRecipe;
    }

    private void StoreRecipesForPlayer(int entityId)
    {
        List<SavedPinnedRecipe> savedRecipes = new List<SavedPinnedRecipe>();
        foreach (PinnedRecipeSDO recipe in Recipes)
            savedRecipes.Add(new SavedPinnedRecipe(recipe.Recipe.GetName(),
                recipe.Count, recipe.CraftingTier, GetRecipeSignature(recipe.Recipe)));
        savedRecipesByPlayer[entityId] = savedRecipes;
    }

    private void LoadRecipesForPlayer(int entityId)
    {
        Recipes.Clear();
        if (savedRecipesByPlayer.TryGetValue(entityId, out List<SavedPinnedRecipe> savedRecipes))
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
    public static void WritePlayerData(PooledBinaryWriter bw, int entityId)
    {
        if (!savedRecipesByPlayer.TryGetValue(entityId, out List<SavedPinnedRecipe> savedRecipes))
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

    private readonly Dictionary<int, ItemStack> ingredients = new Dictionary<int, ItemStack>();

    // Items with installed mods are never used up
    public static bool IsUsable(ItemStack stack, int type)
    {
        if (stack == null || stack.IsEmpty()) return false;
        ItemValue value = stack.itemValue;
        return value.type == type && !(value.HasModSlots && value.HasMods());
    }

    // Order in which items are used up: lowest quality, then most worn
    public static int CompareForUse(ItemValue a, ItemValue b)
    {
        int result = a.Quality.CompareTo(b.Quality);
        return result != 0 ? result
            : a.PercentUsesLeft.CompareTo(b.PercentUsesLeft);
    }

    public bool GrabRequiredItems(XUiM_PlayerInventory inventory,
        ItemStackGrid grid, ItemStack[] items, List<PinnedRecipeSDO> recipes)
    {
        bool changed = false;
        ingredients.Clear();
        foreach (PinnedRecipeSDO recipe in recipes)
        {
            foreach (PinnedIngredientSDO ingredient in recipe.Ingredients)
            {
                int needed = ingredient.Needed;
                if (needed <= 0) continue;
                int type = ingredient.ItemValue.type;
                if (ingredients.TryGetValue(type, out ItemStack total))
                    total.count += needed;
                else ingredients.Add(type, new ItemStack(ingredient.ItemValue, needed));
            }
        }
        foreach (var ingredient in ingredients)
        {
            // Subtract what we carry only once, after summing up all pins
            int remaining = ingredient.Value.count
                - inventory.GetItemCount(ingredient.Value.itemValue);
            List<int> slots = new List<int>();
            for (int index = 0; index < items.Length; index++)
                if (!grid.IsSlotLocked(index) && IsUsable(items[index], ingredient.Key))
                    slots.Add(index);
            slots.Sort((a, b) =>
            {
                int result = CompareForUse(items[a].itemValue, items[b].itemValue);
                return result != 0 ? result : a - b;
            });
            for (int n = 0; n < slots.Count && remaining > 0; n++)
            {
                ItemStack source = items[slots[n]];
                ItemStack stack = source.Clone();
                int count = stack.count = Utils.FastMin(remaining, source.count);
                inventory.AddItem(stack);
                int moved = count - stack.count;
                if (moved <= 0) continue;
                source.count -= moved;
                if (source.count == 0) source.Clear();
                remaining -= moved;
                changed = true;
            }
        }
        ingredients.Clear();
        return changed;
    }

    private Bag OpenBag
    {
        get
        {
            if (XUI == null || string.IsNullOrEmpty(XUiC_BagStorageWindowGroup.ID)) return null;
            var group = XUI.FindWindowGroupByName(XUiC_BagStorageWindowGroup.ID)
                as XUiC_BagStorageWindowGroup;
            return group != null && XUI.playerUI.windowManager.IsWindowOpen(group.WindowGroup)
                ? group.Bag : null;
        }
    }

    public bool HasGrabContainer => OpenBag != null || XUI?.LootContainer != null;

    public void GrabIngredients()
    {
        var inventory = XUI?.PlayerInventory;
        if (inventory == null) return;
        Bag bag = OpenBag;
        if (bag != null)
        {
            ItemStack[] slots = bag.ItemGrid.CloneItems();
            if (GrabRequiredItems(inventory, bag.ItemGrid, slots, Recipes))
                bag.SetSlots(slots, false);
        }
        else if (XUI.LootContainer is TEFeatureStorage container)
        {
            ItemStack[] slots = container.ItemGrid.CloneItems();
            if (GrabRequiredItems(inventory, container.ItemGrid, slots, Recipes))
            {
                for (int index = 0; index < slots.Length; index++)
                    container.UpdateSlot(index, slots[index]);
                container.SetModified();
            }
        }
    }

}
