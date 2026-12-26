using HarmonyLib;
using System.Collections.Generic;
using System.Reflection;

public class PinRecipes : IModApi
{

    public static bool NoQuality = false;

    public void InitMod(Mod mod)
    {
        Log.Out("OCB Harmony Patch: " + GetType().ToString());
        Harmony harmony = new Harmony(GetType().ToString());
        harmony.PatchAll(Assembly.GetExecutingAssembly());
        NoQuality = ModManager.ModLoaded("Afterlife");
    }

    // Patch to add pin option into action list
    [HarmonyPatch(typeof(XUiC_ItemActionList))]
    [HarmonyPatch("SetCraftingActionList")]
    public class XUiC_ItemActionList_SetCraftingActionList
    {
        static void Postfix(XUiC_ItemActionList __instance,
            List<BaseItemActionEntry> ___itemActionEntries,
            XUiC_RecipeCraftCount ___craftCountControl,
            XUiController itemController)
        {
            if (itemController is XUiC_RecipeEntry xuiCRecipeEntry)
            {
                if (xuiCRecipeEntry.Recipe == null || xuiCRecipeEntry.Recipe.materialBasedRecipe) return;
                // Action name is localized, therefore we can't use it to match here
                ___itemActionEntries.RemoveAll(x => x.IconName == "ui_game_symbol_compass");
                var action = new ItemActionEntryPinRecipes(itemController,
                    xuiCRecipeEntry.Recipe, ___craftCountControl);
                __instance.AddActionListEntry(action);
            }
        }
    }

    // Patch into where regular windows are also opened
    // Note: It seems to me this is called pretty often!
    // Note: But all other windows do exactly the same!
    [HarmonyPatch(typeof(EntityPlayerLocal))]
    [HarmonyPatch("OnHUD")]
    public class EntityPlayerLocal_OnHUD
    {
        static void Postfix(GUIWindowManager ___windowManager)
        {
            if (GameManager.Instance.IsPaused()) return;
            if (XUiC_PinRecipes.ID == string.Empty) return;
            if (!___windowManager.IsWindowOpen(XUiC_PinRecipes.ID))
                ___windowManager.Open(XUiC_PinRecipes.ID, false);
        }
    }

    // Hide the pins when the main menu is shown
    [HarmonyPatch(typeof(XUiC_InGameMenuWindow))]
    [HarmonyPatch("OnOpen")]
    public class XUiC_InGameMenuWindow_OnOpen
    {
        static void Postfix(XUiC_InGameMenuWindow __instance)
        {
            if (!GameManager.Instance.IsPaused()) return;
            GUIWindowManager windowManager = __instance.xui.playerUI.windowManager;
            if (windowManager.IsWindowOpen(XUiC_PinRecipes.ID))
                windowManager.Close(XUiC_PinRecipes.ID);
        }
    }

    // Update state when cursor is showing
    [HarmonyPatch(typeof(GUIWindowManager))]
    [HarmonyPatch("EnableWindowActionSet")]
    public class XUiWindowGroup_OnOpen
    {
        static void Postfix(GUIWindow __0)
        {
            PinRecipesManager.Instance.OnActionSetEnabled(__0);
        }
    }

    // Update state when cursor is hidden
    [HarmonyPatch(typeof(GUIWindowManager))]
    [HarmonyPatch("DisableWindowActionSet")]
    public class XUiWindowGroup_onClose
    {
        static void Postfix(GUIWindow __0)
        {
            PinRecipesManager.Instance.OnActionSetDisabled(__0);
        }
    }

    // Update state when craft-station is opened
    [HarmonyPatch(typeof(XUiC_CraftingWindowGroup))]
    [HarmonyPatch("OnOpen")]
    public class XUiC_CraftingWindowGroup_OnOpen
    {
        static void Postfix(XUiC_CraftingWindowGroup __instance)
        {
            PinRecipesManager.Instance.SetCraftArea(__instance);
        }
    }

    // Update state when craft-station is closed
    [HarmonyPatch(typeof(XUiC_CraftingWindowGroup))]
    [HarmonyPatch("OnClose")]
    public class XUiC_CraftingInfoWindow_onClose
    {
        static void Postfix()
        {
            PinRecipesManager.Instance.SetCraftArea(null);
        }
    }

    // Update state when work-station is opened
    [HarmonyPatch(typeof(XUiC_WorkstationWindowGroup))]
    [HarmonyPatch("OnOpen")]
    public class XUiC_WorkstationWindowGroup_OnOpen
    {
        static void Postfix(XUiC_WorkstationWindowGroup __instance)
        {
            PinRecipesManager.Instance.SetCraftArea(__instance);
        }
    }

    // Update state when work-station is closed
    [HarmonyPatch(typeof(XUiC_WorkstationWindowGroup))]
    [HarmonyPatch("OnClose")]
    public class XUiC_WorkstationWindowGroup_onClose
    {
        static void Postfix()
        {
            PinRecipesManager.Instance.SetCraftArea(null);
        }
    }

    // Update state when workstation slots are changed by the user
    [HarmonyPatch]
    public class XUiC_WorkstationGrid_UpdateBackend
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(XUiC_WorkstationToolGrid), "UpdateBackend");
            yield return AccessTools.Method(typeof(XUiC_WorkstationInputGrid), "UpdateBackend");
            yield return AccessTools.Method(typeof(XUiC_WorkstationFuelGrid), "UpdateBackend");
            yield return AccessTools.Method(typeof(XUiC_WorkstationOutputGrid), "UpdateBackend");
        }

        static void Postfix(XUiController __instance)
        {
            PinRecipesManager.OptInstance?.RefreshCraftArea(
                __instance?.WindowGroup?.Controller as XUiC_WorkstationWindowGroup);
        }
    }

    // Update state when the workstation itself changes its slots
    [HarmonyPatch]
    public class XUiC_WorkstationWindowGroup_TileEntityChanged
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(XUiC_WorkstationWindowGroup), "TileEntity_InputChanged");
            yield return AccessTools.Method(typeof(XUiC_WorkstationWindowGroup), "TileEntity_FuelChanged");
        }

        static void Postfix(XUiC_WorkstationWindowGroup __instance)
        {
            PinRecipesManager.OptInstance?.RefreshCraftArea(__instance);
        }
    }

    // Hook into UI startup when user is attached
    [HarmonyPatch(typeof(LocalPlayerUI))]
    [HarmonyPatch("DispatchNewPlayerForUI")]
    public class LocalPlayerUI_DispatchNewPlayerForUI
    {
        static void Postfix()
        {
            PinRecipesManager.Instance.OnSkillsChanged();
        }
    }

    // Hook into Grandpa's Forgetting Elixir
    [HarmonyPatch(typeof(Progression))]
    [HarmonyPatch("ResetProgression")]
    public class Progression_ResetProgression
    {
        static void Postfix()
        {
            PinRecipesManager.Instance.OnSkillsChanged();
        }
    }

    // Hook into function when skill magazines are read
    [HarmonyPatch(typeof(MinEventActionAddProgressionLevel))]
    [HarmonyPatch("Execute")]
    public class MinEventActionAddProgressionLevel_Execute
    {
        static void Postfix()
        {
            PinRecipesManager.Instance.OnSkillsChanged();
        }
    }

    // Copy the pins while the game collects the player data
    [HarmonyPatch(typeof(PlayerDataFile))]
    [HarmonyPatch("FromPlayer")]
    public class PlayerDataFile_FromPlayer
    {
        static void Postfix(EntityPlayer _player)
        {
            PinRecipesManager.OptInstance?.SnapshotPlayer(_player);
        }
    }

    // Patch player data write to append our data
    [HarmonyPatch(typeof(PlayerDataFile))]
    [HarmonyPatch("Write")]
    public class PlayerDataFile_Write
    {
        // Run last to allow late adding
        [HarmonyPriority(200)]
        static void Postfix(
            PlayerDataFile __instance,
            PooledBinaryWriter _bw)
        {
            PinRecipesManager.WritePlayerData(_bw, __instance.id);
        }
    }

    // Patch player data read to ingest our data
    [HarmonyPatch(typeof(PlayerDataFile))]
    [HarmonyPatch("Read")]
    public class PlayerDataFile_Read
    {
        // Run last to allow late adding
        [HarmonyPriority(200)]
        static void Postfix(
            PlayerDataFile __instance,
            PooledBinaryReader _br,
            StreamModeRead _eStreamMode)
        {
            PinRecipesManager.ReadPlayerData(_br, __instance.id, _eStreamMode);
        }
    }

    // Patch world unload to cleanup on exit
    // This ensures that recipes are not carried
    // over when you create a new world from scratch
    [HarmonyPatch(typeof(World))]
    [HarmonyPatch("UnloadWorld")]
    public class World_UnloadWorld
    {
        static void Postfix()
        {
            PinRecipesManager.Clear();
        }
    }

    // Add new field to loot containers
    [HarmonyPatch(typeof(XUiC_LootWindow))]
    [HarmonyPatch("GetBindingValueInternal")]
    public class XUiC_LootWindow_GetBindingValue
    {
        public static bool Prefix(
            ref string _value,
            string _bindingName,
            ref bool __result)
        {
            if (_bindingName == "hasPinnedRecipes")
            {
                _value = PinRecipesManager.HasRecipes.ToString();
                __result = true;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(XUiC_BagContainer))]
    [HarmonyPatch("GetBindingValueInternal")]
    public class XUiC_BagContainer_GetBindingValue
    {
        static bool Prefix(ref string _value, string _bindingName, ref bool __result)
        {
            return XUiC_LootWindow_GetBindingValue.Prefix(ref _value, _bindingName, ref __result);
        }
    }

    // ****************************************************
    // Implementation for grabbing ingredients from loot:
    // ****************************************************

    [HarmonyPatch(typeof(XUiC_ContainerStandardControls))]
    [HarmonyPatch("Init")]
    public class XUiC_ContainerStandardControls_Init
    {
        static void Postfix(XUiC_ContainerStandardControls __instance)
        {
            XUiController grab = __instance.GetChildById("btnPinGrab");
            if (grab != null) grab.OnPress += Grab_OnPress;
        }
        private static void Grab_OnPress(XUiController _sender, int _mouseButton)
        {
            if (!PinRecipesManager.HasInstance) return;
            PinRecipesManager.Instance.GrabIngredients();
        }
    }

    // ****************************************************
    // Implementation to postpone our xml patching.
    // Allows us to run after our dependencies :-)
    // ****************************************************

    // Return in our load order
    [HarmonyPatch(typeof(ModManager))]
    [HarmonyPatch("GetLoadedMods")]
    public class ModManager_GetLoadedMods
    {
        static void Postfix(ref List<Mod> __result)
        {
            moveSelf(ref __result);
            moveAddon(ref __result);
        }

        private static void moveAddon(ref List<Mod> result)
        {
            int myPos = -1, depPos = -1;
            if (result == null) return;
            // Find position of mods we depend on
            for (int i = 0; i < result.Count; i += 1)
            {
                switch (result[i].Name)
                {
                    case "OcbPinRecipes":
                        if (depPos < i + 1)
                            depPos = i + 1;
                        break;
                    case "OcbPinRecipesUiTdrHart":
                        myPos = i;
                        break;
                }
            }
            // Didn't detect ourself?
            if (myPos == -1)
            {
                return;
            }
            // Detected no dependencies?
            if (depPos == -1) return;
            if (depPos <= myPos) return;
            // Move our mod after deps
            var item = result[myPos];
            result.RemoveAt(myPos);
            result.Insert(depPos - 1, item);
        }

        private static void moveSelf(ref List<Mod> result)
        {
            int myPos = -1, depPos = -1;
            if (result == null) return;
            // Find position of mods we depend on
            for (int i = 0; i < result.Count; i += 1)
            {
                switch (result[i].Name)
                {
                    case "SMXcore":
                    case "Afterlife":
                    case "Dizor_VoidGags":
                        if (depPos < i + 1)
                            depPos = i + 1;
                        break;
                    case "OcbPinRecipes":
                        myPos = i;
                        break;
                }
            }
            // Didn't detect ourself?
            if (myPos == -1)
            {
                Log.Error("Did not detect our own Mod?");
                return;
            }
            // Detected no dependencies?
            if (depPos == -1) return;
            if (depPos <= myPos) return;
            // Move our mod after deps
            var item = result[myPos];
            result.RemoveAt(myPos);
            result.Insert(depPos - 1, item);
        }
    }

    // Register handlers when loot windows open/close
    [HarmonyPatch(typeof(XUiC_LootWindow))]
    [HarmonyPatch("OnOpen")]
    public class XUiC_LootContainer_OnOpen
    {
        static void Postfix(XUiC_LootWindow __instance)
        {
            __instance.xui?.GetWindow("windowPinRecipes")?
                .Controller?.Parent?.RefreshBindings();
            if (XUiC_PinRecipes.CtrlAction == null) return;
            __instance.xui.CalloutWindow?.AddCallout(XUiC_PinRecipes.CtrlBtn,
                "igcoPinGrab", XUiC_GamepadCalloutWindow.CalloutType.MenuLoot);
        }
    }

    // Register handlers when loot windows open/close
    [HarmonyPatch(typeof(XUiC_LootWindow))]
    [HarmonyPatch("OnClose")]
    public class XUiC_LootContainer_OnClose
    {
        static void Postfix(XUiC_LootWindow __instance)
        {
            __instance.xui?.GetWindow("windowPinRecipes")?
                .Controller?.Parent?.RefreshBindings();
        }
    }

    [HarmonyPatch(typeof(XUiC_BagStorageWindowGroup))]
    [HarmonyPatch("OnOpen")]
    public class XUiC_BagStorageWindowGroup_OnOpen
    {
        static void Postfix(XUiC_BagStorageWindowGroup __instance)
        {
            PinRecipesManager.OptInstance?.SetWidgetsDirty();
            if (XUiC_PinRecipes.CtrlAction == null || __instance.Bag == null) return;
            var callouts = __instance.xui.CalloutWindow;
            callouts?.AddCallout(XUiC_PinRecipes.CtrlBtn,
                "igcoPinGrab", XUiC_GamepadCalloutWindow.CalloutType.MenuLoot);
            callouts?.EnableCallouts(XUiC_GamepadCalloutWindow.CalloutType.MenuLoot);
        }
    }

    [HarmonyPatch(typeof(XUiC_BagStorageWindowGroup))]
    [HarmonyPatch("OnClose")]
    public class XUiC_BagStorageWindowGroup_OnClose
    {
        static void Postfix(XUiC_BagStorageWindowGroup __instance)
        {
            var callouts = __instance.xui.CalloutWindow;
            callouts?.ClearCallouts(XUiC_GamepadCalloutWindow.CalloutType.MenuLoot);
            callouts?.DisableCallouts(XUiC_GamepadCalloutWindow.CalloutType.MenuLoot);
            PinRecipesManager.OptInstance?.SetWidgetsDirty();
        }
    }

}
