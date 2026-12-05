using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Rimfolk.Phase0A;

internal static class ControlPatches
{
    internal static bool AllowedMainTab(MainButtonDef tab) =>
        tab == null || tab == MainButtonDefOf.Inspect || tab == MainButtonDefOf.Menu ||
        tab == MainButtonDefOf.World || tab == MainButtonDefOf.Factions ||
        tab.tabWindowClass == typeof(MainTabWindow_Architect) ||
        tab.tabWindowClass == typeof(MainTabWindow_Wildlife) ||
        PersonalSettings.AllowsTab(tab.tabWindowClass);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GetGizmos")]
    private static extern IEnumerable<Gizmo> GetDraftGizmos(Pawn_DraftController controller);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_SelPawnForGear")]
    private static extern Pawn GearPawn(ITab_Pawn_Gear tab);

    private static bool CanControl(Pawn pawn) => PlayerCharacter.Current?.CanControl(pawn) == true;
    private static bool SoloPCSelected() => CanControl(Find.Selector.SingleSelectedThing as Pawn);
    private static bool MayUseGear(ITab_Pawn_Gear tab) => SoloPCSelected() && CanControl(GearPawn(tab));

    private static bool MayUseGearItem(ITab_Pawn_Gear tab, Thing item)
    {
        Pawn owner = GearPawn(tab);
        if (!SoloPCSelected() || !CanControl(owner))
            return false;

        // A menu action can outlive the selection or the item's move to another holder.
        IThingHolder holder = item?.ParentHolder;
        return holder != null && (holder == owner.inventory || holder == owner.equipment || holder == owner.apparel);
    }

    private static bool RightMouseClick =>
        Event.current is { button: 1, type: EventType.MouseDown or EventType.MouseUp };

    [HarmonyPatch(typeof(MainButtonWorker), nameof(MainButtonWorker.Visible), MethodType.Getter)]
    private static class ButtonVisibility
    {
        private static void Postfix(MainButtonDef ___def, ref bool __result)
        {
            if (PlayerCharacter.Restricted && !AllowedMainTab(___def))
                __result = false;
        }
    }

    [HarmonyPatch(typeof(MainButtonWorker), nameof(MainButtonWorker.InterfaceTryActivate))]
    private static class ButtonActivation
    {
        private static bool Prefix(MainButtonDef ___def) =>
            !PlayerCharacter.Restricted || AllowedMainTab(___def);
    }

    [HarmonyPatch(typeof(MainTabsRoot), nameof(MainTabsRoot.SetCurrentTab))]
    private static class MainTab
    {
        private static bool Prefix(MainButtonDef tab) => !PlayerCharacter.Restricted || AllowedMainTab(tab);
    }

    [HarmonyPatch(typeof(DesignatorManager), nameof(DesignatorManager.Select))]
    private static class DesignatorSelection
    {
        private static bool Prefix(Designator des) =>
            !PlayerCharacter.Restricted || PersonalDesignations.CanSelect(des);
    }

    [HarmonyPatch(typeof(DesignatorManager), nameof(DesignatorManager.ProcessInputEvents))]
    private static class DesignatorInput
    {
        private static bool Prefix(DesignatorManager __instance, out Pawn __state)
        {
            __state = PersonalDesignations.IssuingPawn;
            if (!PlayerCharacter.Restricted)
                return true;
            if (!PersonalDesignations.CanSelect(__instance.SelectedDesignator))
            {
                if (__instance.SelectedDesignator != null)
                    __instance.Deselect();
                return false;
            }

            PersonalDesignations.IssuingPawn = PlayerCharacter.Current.AvailablePawn;
            return true;
        }

        private static void Finalizer(Pawn __state) => PersonalDesignations.IssuingPawn = __state;
    }

    [HarmonyPatch(typeof(GizmoGridDrawer), nameof(GizmoGridDrawer.DrawGizmoGridFor))]
    private static class SelectedObjectCommands
    {
        private static bool Prefix(IEnumerable<object> selectedObjects, ref Gizmo mouseoverGizmo)
        {
            if (!PlayerCharacter.Restricted)
                return true;

            using var selection = selectedObjects.GetEnumerator();
            if (selection.MoveNext() && selection.Current is Pawn pawn && CanControl(pawn) && !selection.MoveNext())
                return true;

            mouseoverGizmo = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
    private static class PawnCommands
    {
        private static bool Prefix(Pawn __instance, ref IEnumerable<Gizmo> __result)
        {
            if (!PlayerCharacter.Restricted)
                return true;

            // Only the vanilla draft controller supplies commands in locked play.
            __result = SoloPCSelected() && CanControl(__instance) && __instance.drafter != null
                ? GetDraftGizmos(__instance.drafter).OfType<Command_Toggle>()
                : Array.Empty<Gizmo>();
            return false;
        }
    }

    [HarmonyPatch(typeof(Pawn_DraftController), "GetGizmos")]
    private static class PawnDraftCommands
    {
        private static void Postfix(Pawn ___pawn, ref IEnumerable<Gizmo> __result)
        {
            if (PlayerCharacter.Restricted && (!SoloPCSelected() || !CanControl(___pawn)))
                __result = Array.Empty<Gizmo>();
        }
    }

    [HarmonyPatch(typeof(GizmoGridDrawer), nameof(GizmoGridDrawer.DrawGizmoGrid))]
    private static class DesignatorCommands
    {
        private static void Prefix(ref IEnumerable<Gizmo> gizmos)
        {
            if (PlayerCharacter.Restricted)
                gizmos = gizmos.Where(gizmo => gizmo is not Designator designator ||
                    PersonalDesignations.IsSupported(designator));
        }
    }

    [HarmonyPatch(typeof(Selector), "HandleMapClicks")]
    private static class MapOrders
    {
        private static bool Prefix() => !PlayerCharacter.Restricted || !RightMouseClick || SoloPCSelected();
    }

    [HarmonyPatch(typeof(FloatMenuMakerMap), nameof(FloatMenuMakerMap.GetOptions))]
    private static class ContextOrders
    {
        private static bool Prefix(List<Pawn> selectedPawns, Vector3 clickPos, ref FloatMenuContext context,
            ref List<FloatMenuOption> __result, out Pawn __state)
        {
            __state = manualWorkPawn;
            manualWorkPawn = null;
            if (!PlayerCharacter.Restricted)
                return true;

            if (SoloPCSelected() && selectedPawns.Count == 1 && CanControl(selectedPawns[0]))
            {
                manualWorkPawn = selectedPawns[0];
                return true;
            }

            context = new FloatMenuContext(new List<Pawn>(), clickPos, Find.CurrentMap);
            __result = new List<FloatMenuOption>();
            return false;
        }

        private static void Finalizer(Pawn __state)
        {
            manualWorkPawn = __state;
        }
    }

    [HarmonyPatch(typeof(FloatMenuOptionProvider_Mechanitor), nameof(FloatMenuOptionProvider_Mechanitor.GetOptionsFor))]
    private static class MechanitorContextOrders
    {
        private static bool Prefix(ref IEnumerable<FloatMenuOption> __result)
        {
            if (!PlayerCharacter.Restricted)
                return true;

            __result = Array.Empty<FloatMenuOption>();
            return false;
        }
    }

    [HarmonyPatch(typeof(FloatMenuOptionProvider_StartRitual), nameof(FloatMenuOptionProvider_StartRitual.GetOptionsFor))]
    private static class RitualContextOrders
    {
        private static bool Prefix(ref IEnumerable<FloatMenuOption> __result)
        {
            if (!PlayerCharacter.Restricted)
                return true;

            __result = Array.Empty<FloatMenuOption>();
            return false;
        }
    }

    // This temporary view applies only while building the selected PC's map order menu.
    [ThreadStatic]
    private static Pawn manualWorkPawn;

    [HarmonyPatch(typeof(Pawn_WorkSettings), nameof(Pawn_WorkSettings.GetPriority))]
    private static class ManualWorkPriority
    {
        private static void Postfix(Pawn ___pawn, WorkTypeDef w, ref int __result)
        {
            if (__result == 0 && manualWorkPawn != null && ___pawn == manualWorkPawn &&
                w != null && !___pawn.WorkTypeIsDisabled(w))
                __result = 3;
        }
    }

    [HarmonyPatch(typeof(Pawn_WorkSettings), nameof(Pawn_WorkSettings.WorkIsActive))]
    private static class ManualWorkAssignment
    {
        private static void Postfix(Pawn ___pawn, WorkTypeDef w, ref bool __result)
        {
            if (!__result && manualWorkPawn != null && ___pawn == manualWorkPawn && w != null)
                __result = !___pawn.WorkTypeIsDisabled(w);
        }
    }

    [HarmonyPatch(typeof(Pawn_WorkSettings), "CacheWorkGiversInOrder")]
    private static class AutonomousWorkCache
    {
        private static void Prefix(out Pawn __state)
        {
            __state = manualWorkPawn;
            manualWorkPawn = null;
        }

        private static void Finalizer(Pawn __state)
        {
            manualWorkPawn = __state;
        }
    }

    [HarmonyPatch(typeof(Targeter), nameof(Targeter.ProcessInputEvents))]
    private static class TargetingInput
    {
        private static bool Prefix(Targeter __instance)
        {
            if (!PlayerCharacter.Restricted || !__instance.IsTargeting || SoloPCSelected())
                return true;

            __instance.StopTargeting();
            return false;
        }
    }

    [HarmonyPatch(typeof(Targeter), nameof(Targeter.OrderPawnForceTarget))]
    private static class TargetedOrders
    {
        private static bool Prefix(ITargetingSource targetingSource) =>
            !PlayerCharacter.Restricted || (SoloPCSelected() && CanControl(targetingSource?.CasterPawn));
    }

    [HarmonyPatch(typeof(WorldSelector), "HandleWorldClicks")]
    private static class WorldOrders
    {
        private static bool Prefix() => !PlayerCharacter.Restricted || !RightMouseClick;
    }

    [HarmonyPatch(typeof(MainTabWindow_Inspect), nameof(MainTabWindow_Inspect.CurTabs), MethodType.Getter)]
    private static class InspectionTabs
    {
        private static void Postfix(ref IEnumerable<InspectTabBase> __result)
        {
            // Vanilla returns null for selections without an inspect tab list.
            if (PlayerCharacter.Restricted && __result != null)
                __result = __result.Where(tab => tab is ITab_Pawn_Gear or ITab_Pawn_Health
                    or ITab_Pawn_Character or ITab_Pawn_Needs or ITab_Pawn_Social
                    || tab is ITab_Bills && PersonalBills.SelectedWorktable != null);
        }
    }

    [HarmonyPatch(typeof(WorldInspectPane), nameof(WorldInspectPane.CurTabs), MethodType.Getter)]
    private static class WorldInspectionTabs
    {
        private static void Postfix(ref IEnumerable<InspectTabBase> __result)
        {
            if (PlayerCharacter.Restricted)
                __result = Array.Empty<InspectTabBase>();
        }
    }

    [HarmonyPatch(typeof(ITab_Pawn_Gear), "CanControl", MethodType.Getter)]
    private static class GearControl
    {
        private static void Postfix(ITab_Pawn_Gear __instance, ref bool __result)
        {
            if (PlayerCharacter.Restricted && __result)
                __result = MayUseGear(__instance);
        }
    }

    [HarmonyPatch(typeof(ITab_Pawn_Gear), "CanControlColonist", MethodType.Getter)]
    private static class GearColonistControl
    {
        private static void Postfix(ITab_Pawn_Gear __instance, ref bool __result)
        {
            if (PlayerCharacter.Restricted && __result)
                __result = MayUseGear(__instance);
        }
    }

    [HarmonyPatch(typeof(ITab_Pawn_Gear), "InterfaceDrop")]
    private static class GearDrop
    {
        private static bool Prefix(ITab_Pawn_Gear __instance, Thing t) =>
            !PlayerCharacter.Restricted || MayUseGearItem(__instance, t);
    }

    [HarmonyPatch(typeof(ITab_Pawn_Gear), "InterfaceIngest")]
    private static class GearIngest
    {
        private static bool Prefix(ITab_Pawn_Gear __instance, Thing t) =>
            !PlayerCharacter.Restricted || MayUseGearItem(__instance, t);
    }

    [HarmonyPatch(typeof(HealthCardUtility), nameof(HealthCardUtility.DrawPawnHealthCard))]
    private static class HealthOperations
    {
        private static void Prefix(ref bool allowOperations)
        {
            if (PlayerCharacter.Restricted)
                allowOperations = false;
        }
    }
}
