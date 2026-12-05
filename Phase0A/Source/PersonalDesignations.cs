using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace Rimfolk.Phase0A;

internal static class PersonalDesignations
{
    private sealed class Ownership
    {
        internal Pawn Owner;
    }

    private static readonly ConditionalWeakTable<Designation, Ownership> Orders = new();

    internal static bool IsPersonal(Designation designation) => Orders.TryGetValue(designation, out _);

    // Set only while dispatching a supported vanilla designator.
    [ThreadStatic]
    internal static Pawn IssuingPawn;

    internal static bool IsSupported(Designator designator)
    {
        if (designator is Designator_Build build)
            return PersonalConstruction.IsSupported(build);
        Type type = designator?.GetType();
        return type == typeof(Designator_Mine) || type == typeof(Designator_PlantsCut) ||
            type == typeof(Designator_PlantsHarvest) || type == typeof(Designator_PlantsHarvestWood) ||
            type == typeof(Designator_Hunt) || type == typeof(Designator_SmoothSurface) ||
            type == typeof(Designator_SmoothWalls) || type == typeof(Designator_SmoothFloors) ||
            type == typeof(Designator_Deconstruct) || type == typeof(Designator_Cancel);
    }

    internal static bool CanSelect(Designator designator) =>
        IsSupported(designator) && !DebugSettings.godMode &&
        PlayerCharacter.Current?.AvailablePawn != null;

    private static bool CanWork(Pawn pawn, Designation designation) =>
        designation == null || !Orders.TryGetValue(designation, out var order) ||
        (order.Owner == pawn && PlayerCharacter.Current?.IsDesignatedPawn(pawn) == true &&
            pawn.IsFreeColonist && !pawn.Dead && !pawn.Downed && !pawn.InMentalState);

    private static bool CanCancel(Designation designation) =>
        designation.def.designateCancelable && Orders.TryGetValue(designation, out var order) &&
        order.Owner != null && order.Owner == PlayerCharacter.Current?.AvailablePawn;

    private static void Cancel(DesignationManager manager, Designation designation)
    {
        Pawn owner = PlayerCharacter.Current.AvailablePawn;
        manager.RemoveDesignation(designation);
        var tracker = owner.jobs;
        tracker.jobQueue.RemoveAll(owner, job => MatchesOrder(job, designation));
        if (tracker.curJob is { } current && MatchesOrder(current, designation))
            tracker.EndCurrentJob(JobCondition.InterruptForced, startNewJob: false);
    }

    private static bool MatchesOrder(Job job, Designation designation)
    {
        var def = designation.def;
        var jobDef = job.def;
        if (designation.target.HasThing
            ? job.targetA.Thing != designation.target.Thing
            : job.targetA.Cell != designation.target.Cell)
            return false;

        return def == DesignationDefOf.Mine && jobDef == JobDefOf.Mine ||
            def == DesignationDefOf.CutPlant && jobDef == JobDefOf.CutPlantDesignated ||
            def == DesignationDefOf.HarvestPlant && jobDef == JobDefOf.HarvestDesignated ||
            def == DesignationDefOf.Hunt && jobDef == JobDefOf.Hunt ||
            def == DesignationDefOf.SmoothFloor && jobDef == JobDefOf.SmoothFloor ||
            def == DesignationDefOf.SmoothWall && jobDef == JobDefOf.SmoothWall ||
            def == DesignationDefOf.Deconstruct && jobDef == JobDefOf.Deconstruct;
    }

    private static bool CanPlace(DesignationManager manager, LocalTargetInfo target, Pawn owner)
    {
        if (target.HasThing)
        {
            Thing thing = target.Thing;
            if (!thing.Spawned || thing.Map != manager.map ||
                manager.HasMapDesignationOn(thing) || thing.IsForbidden(owner))
                return false;

            if (thing is Plant && manager.map.zoneManager.ZoneAt(thing.Position) is Zone_Growing)
                return false;
        }
        else if (!target.Cell.InBounds(manager.map) || manager.HasMapDesignationAt(target.Cell) ||
            target.Cell.GetEdifice(manager.map) is { } edifice &&
            manager.map.reservationManager.IsReserved(edifice))
        {
            return false;
        }

        return !manager.map.reservationManager.IsReserved(target);
    }

    private static bool IsSupported(DesignationDef def) =>
        def == DesignationDefOf.Mine || def == DesignationDefOf.HarvestPlant ||
        def == DesignationDefOf.CutPlant || def == DesignationDefOf.Hunt ||
        def == DesignationDefOf.SmoothFloor || def == DesignationDefOf.SmoothWall ||
        def == DesignationDefOf.Deconstruct;

    [HarmonyPatch(typeof(Designation), nameof(Designation.ExposeData))]
    private static class SaveOwnership
    {
        private static void Postfix(Designation __instance)
        {
            bool personal = Orders.TryGetValue(__instance, out var order);
            Scribe_Values.Look(ref personal, "rimfolkPersonalDesignation");
            if (!personal)
                return;

            order ??= Orders.GetValue(__instance, _ => new Ownership());
            Scribe_References.Look(ref order.Owner, "rimfolkPersonalDesignationOwner");
        }
    }

    [HarmonyPatch(typeof(DesignationManager), nameof(DesignationManager.AddDesignation))]
    private static class MarkNewOrder
    {
        private static bool Prefix(DesignationManager __instance, Designation newDes)
        {
            if (IssuingPawn == null)
                return true;
            if (!IsSupported(newDes.def) || !CanPlace(__instance, newDes.target, IssuingPawn))
                return false;

            Orders.Add(newDes, new Ownership { Owner = IssuingPawn });
            return true;
        }
    }

    [HarmonyPatch(typeof(PawnColumnWorker_Designator), "SetValue")]
    private static class WildlifeOrders
    {
        private static bool Prefix(PawnColumnWorker_Designator __instance, Pawn pawn, bool value, PawnTable table)
        {
            if (!PlayerCharacter.Restricted)
                return true;
            var owner = PlayerCharacter.Current?.AvailablePawn;
            if (__instance is not PawnColumnWorker_Hunt || owner == null || DebugSettings.godMode ||
                !pawn.Spawned || pawn.Map != owner.Map)
                return false;

            var manager = pawn.Map.designationManager;
            var designation = manager.DesignationOn(pawn, DesignationDefOf.Hunt);
            if (!value && designation != null && CanCancel(designation))
            {
                Cancel(manager, designation);
                table.SetDirty();
            }
            else if (value && designation == null && CanPlace(manager, pawn, owner))
            {
                designation = new Designation(pawn, DesignationDefOf.Hunt);
                Orders.Add(designation, new Ownership { Owner = owner });
                manager.AddDesignation(designation);
                table.SetDirty();
                Designator_Hunt.ShowDesignationWarnings(pawn);
            }

            return false;
        }
    }

    [HarmonyPatch(typeof(DesignationManager), nameof(DesignationManager.RemoveDesignation))]
    private static class ProtectExistingOrders
    {
        private static bool Prefix(Designation des) => IssuingPawn == null || CanCancel(des);
    }

    [HarmonyPatch(typeof(Designator), nameof(Designator.RightClickFloatMenuOptions), MethodType.Getter)]
    private static class BulkMenu
    {
        private static bool Prefix(ref IEnumerable<FloatMenuOption> __result)
        {
            if (!PlayerCharacter.Restricted)
                return true;
            // Deferred vanilla actions write directly to DesignationManager outside the drag handler.
            __result = Array.Empty<FloatMenuOption>();
            return false;
        }
    }

    [HarmonyPatch(typeof(Designator_Cancel), nameof(Designator_Cancel.CanDesignateCell))]
    private static class CancelPreview
    {
        private static bool Prefix(Designator_Cancel __instance, IntVec3 c, ref AcceptanceReport __result)
        {
            if (!PlayerCharacter.Restricted)
                return true;
            __result = c.InBounds(__instance.Map) &&
                (__instance.Map.designationManager.AllDesignationsAt(c).Any(CanCancel) ||
                    c.GetThingList(__instance.Map).Any(PersonalConstruction.CanCancel));
            return false;
        }
    }

    [HarmonyPatch(typeof(Designator_Cancel), nameof(Designator_Cancel.DesignateSingleCell))]
    private static class CancelOrders
    {
        private static bool Prefix(Designator_Cancel __instance, IntVec3 c)
        {
            if (!PlayerCharacter.Restricted)
                return true;
            if (IssuingPawn != null && c.InBounds(__instance.Map))
            {
                var map = __instance.Map;
                foreach (Designation designation in map.designationManager.AllDesignationsAt(c).Where(CanCancel).ToArray())
                    Cancel(map.designationManager, designation);
                foreach (Thing constructible in c.GetThingList(map).Where(PersonalConstruction.CanCancel).ToArray())
                    constructible.Destroy(DestroyMode.Cancel);
            }

            return false;
        }
    }

    [HarmonyPatch(typeof(Designator_Cancel), nameof(Designator_Cancel.DesignateThing))]
    private static class BlockVanillaThingCancellation
    {
        private static bool Prefix() => !PlayerCharacter.Restricted;
    }

    private static bool CanDeconstruct(Thing thing) =>
        thing != null && thing is not Blueprint and not Frame &&
        thing.GetInnerIfMinified().GetStatValue(StatDefOf.WorkToBuild) > 0f;

    [HarmonyPatch(typeof(Designator_Deconstruct), nameof(Designator_Deconstruct.CanDesignateThing))]
    private static class DeconstructPreview
    {
        private static void Postfix(Thing t, ref AcceptanceReport __result)
        {
            if (PlayerCharacter.Restricted && __result.Accepted && !CanDeconstruct(t))
                __result = false;
        }
    }

    [HarmonyPatch(typeof(Designator_Deconstruct), nameof(Designator_Deconstruct.DesignateThing))]
    private static class DeconstructOrder
    {
        private static bool Prefix(Thing t) =>
            !PlayerCharacter.Restricted || IssuingPawn != null && !DebugSettings.godMode && CanDeconstruct(t);
    }

    [HarmonyPatch(typeof(WorkGiver_Miner), nameof(WorkGiver_Miner.JobOnThing))]
    private static class MineJob
    {
        private static bool Prefix(Pawn pawn, Thing t) =>
            CanWork(pawn, pawn.Map.designationManager.DesignationAt(t.Position, DesignationDefOf.Mine));
    }

    [HarmonyPatch(typeof(WorkGiver_PlantsCut), nameof(WorkGiver_PlantsCut.JobOnThing))]
    private static class PlantJob
    {
        private static bool Prefix(Pawn pawn, Thing t)
        {
            var manager = pawn.Map.designationManager;
            return CanWork(pawn, manager.DesignationOn(t, DesignationDefOf.CutPlant)) &&
                CanWork(pawn, manager.DesignationOn(t, DesignationDefOf.HarvestPlant));
        }
    }

    [HarmonyPatch(typeof(WorkGiver_HunterHunt), nameof(WorkGiver_HunterHunt.HasJobOnThing))]
    private static class HuntCandidate
    {
        private static bool Prefix(Pawn pawn, Thing t) => HuntJob.Prefix(pawn, t);
    }

    [HarmonyPatch(typeof(WorkGiver_HunterHunt), nameof(WorkGiver_HunterHunt.JobOnThing))]
    private static class HuntJob
    {
        internal static bool Prefix(Pawn pawn, Thing t) =>
            CanWork(pawn, pawn.Map.designationManager.DesignationOn(t, DesignationDefOf.Hunt));
    }

    [HarmonyPatch(typeof(WorkGiver_Deconstruct), nameof(WorkGiver_Deconstruct.HasJobOnThing))]
    private static class DeconstructCandidate
    {
        private static bool Prefix(Pawn pawn, Thing t) =>
            CanWork(pawn, pawn.Map.designationManager.DesignationOn(t, DesignationDefOf.Deconstruct));
    }

    [HarmonyPatch(typeof(WorkGiver_RemoveBuilding), nameof(WorkGiver_RemoveBuilding.JobOnThing))]
    private static class DeconstructJob
    {
        private static bool Prefix(WorkGiver_RemoveBuilding __instance, Pawn pawn, Thing t) =>
            __instance is not WorkGiver_Deconstruct ||
            CanWork(pawn, pawn.Map.designationManager.DesignationOn(t, DesignationDefOf.Deconstruct));
    }

    [HarmonyPatch(typeof(WorkGiver_ConstructAffectFloor), nameof(WorkGiver_ConstructAffectFloor.HasJobOnCell))]
    private static class SmoothFloorCandidate
    {
        private static bool Prefix(WorkGiver_ConstructAffectFloor __instance, Pawn pawn, IntVec3 c) =>
            __instance is not WorkGiver_ConstructSmoothFloor || SmoothFloorJob.Prefix(pawn, c);
    }

    [HarmonyPatch(typeof(WorkGiver_ConstructSmoothFloor), nameof(WorkGiver_ConstructSmoothFloor.JobOnCell))]
    private static class SmoothFloorJob
    {
        internal static bool Prefix(Pawn pawn, IntVec3 c) =>
            CanWork(pawn, pawn.Map.designationManager.DesignationAt(c, DesignationDefOf.SmoothFloor));
    }

    [HarmonyPatch(typeof(WorkGiver_ConstructSmoothWall), nameof(WorkGiver_ConstructSmoothWall.HasJobOnCell))]
    private static class SmoothWallCandidate
    {
        private static bool Prefix(Pawn pawn, IntVec3 c) => SmoothWallJob.Prefix(pawn, c);
    }

    [HarmonyPatch(typeof(WorkGiver_ConstructSmoothWall), nameof(WorkGiver_ConstructSmoothWall.JobOnCell))]
    private static class SmoothWallJob
    {
        internal static bool Prefix(Pawn pawn, IntVec3 c) =>
            CanWork(pawn, pawn.Map.designationManager.DesignationAt(c, DesignationDefOf.SmoothWall));
    }
}
