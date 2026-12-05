using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace Rimfolk.Phase0A;

internal static class PersonalConstruction
{
    private sealed class Ownership
    {
        internal Pawn Owner;
    }

    private static readonly ConditionalWeakTable<Thing, Ownership> Orders = new();

    [ThreadStatic]
    private static Pawn placingOwner;

    [ThreadStatic]
    private static Frame failedFrame;

    internal static bool IsSupported(Designator_Build designator) =>
        designator.GetType() == typeof(Designator_Build) &&
        designator.PlacingDef is ThingDef { category: ThingCategory.Building, blueprintDef: not null, frameDef: not null } def &&
        (def.PlaceWorkers.NullOrEmpty() || def.PlaceWorkers.All(worker =>
            worker.GetType() == typeof(PlaceWorker_DoorLearnOpeningSpeed) ||
            worker.GetType() == typeof(PlaceWorker_ShowFacilitiesConnections))) &&
        !def.building.isAttachment;

    internal static bool CanCancel(Thing thing) =>
        Orders.TryGetValue(thing, out var order) && order.Owner != null &&
        order.Owner == PlayerCharacter.Current?.AvailablePawn;

    private static bool CanWork(Thing constructible, Pawn worker) =>
        constructible == null || !Orders.TryGetValue(constructible, out var order) ||
        (order.Owner == worker && PlayerCharacter.Current?.IsDesignatedPawn(worker) == true &&
            worker.IsFreeColonist && !worker.Dead && !worker.Downed && !worker.InMentalState);

    private static bool CanDeliver(JobDriver_HaulToContainer driver)
    {
        Job job = driver.job;
        Pawn worker = driver.pawn;
        return CanWork(job.targetB.Thing, worker) && CanWork(job.targetC.Thing, worker) &&
            (job.targetQueueB == null || job.targetQueueB.All(target => CanWork(target.Thing, worker)));
    }

    private static void Transfer(Thing previous, Thing replacement)
    {
        if (replacement != null && Orders.TryGetValue(previous, out var order))
            Orders.Add(replacement, order);
    }

    private static void ScribeOwner(Thing thing)
    {
        bool personal = Orders.TryGetValue(thing, out var order);
        Scribe_Values.Look(ref personal, "rimfolkPersonalConstruction");
        if (!personal)
            return;

        order ??= Orders.GetValue(thing, _ => new Ownership());
        Scribe_References.Look(ref order.Owner, "rimfolkPersonalConstructionOwner");
    }

    private static void MarkLabel(Thing thing, ref string label)
    {
        if (Orders.TryGetValue(thing, out _))
            label = "Personal · " + label;
    }

    private static bool CanPlace(Designator_Build designator, IntVec3 cell)
    {
        if (!IsSupported(designator) || EyedropperActive(designator) || DebugSettings.godMode ||
            designator.PlacingDef.GetStatValueAbstract(StatDefOf.WorkToBuild, designator.StuffDef) <= 0f)
            return false;

        var map = designator.Map;
        var def = designator.PlacingDef;
        foreach (IntVec3 occupied in GenAdj.OccupiedRect(cell, PlacementRotation(designator), def.Size))
        {
            if (!occupied.InBounds(map) || map.designationManager.HasMapDesignationAt(occupied))
                return false;

            foreach (Thing existing in occupied.GetThingList(map))
            {
                if (existing is Blueprint or Frame ||
                    GenSpawn.SpawningWipes(def.blueprintDef, existing.def) ||
                    existing is Building && GenSpawn.SpawningWipes(def, existing.def) ||
                    map.designationManager.HasMapDesignationOn(existing))
                    return false;
            }
        }

        return true;
    }

    [HarmonyPatch(typeof(Designator_Build), nameof(Designator_Build.CanDesignateCell))]
    private static class PlacementPreview
    {
        private static void Postfix(Designator_Build __instance, IntVec3 c, ref AcceptanceReport __result)
        {
            if (PlayerCharacter.Restricted && __result.Accepted && !CanPlace(__instance, c))
                __result = "Personal construction cannot replace an existing order or building.";
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "placingRot")]
    private static extern ref Rot4 PlacementRotation(Designator_Place designator);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "eyedropMode")]
    private static extern ref bool EyedropperActive(DesignatorWithEyedropper designator);

    [HarmonyPatch(typeof(Designator_Build), nameof(Designator_Build.DesignateSingleCell))]
    private static class PlaceBlueprint
    {
        private static bool Prefix(Designator_Build __instance, IntVec3 c, out Pawn __state)
        {
            __state = placingOwner;
            if (!PlayerCharacter.Restricted)
                return true;
            if (PersonalDesignations.IssuingPawn == null || !CanPlace(__instance, c))
                return false;
            placingOwner = PersonalDesignations.IssuingPawn;
            return true;
        }

        private static void Finalizer(Pawn __state) => placingOwner = __state;
    }

    [HarmonyPatch(typeof(GenConstruct), nameof(GenConstruct.PlaceBlueprintForBuild))]
    private static class MarkBlueprint
    {
        private static void Postfix(Blueprint_Build __result)
        {
            if (placingOwner != null && __result != null)
                Orders.Add(__result, new Ownership { Owner = placingOwner });
        }
    }

    [HarmonyPatch(typeof(Blueprint_Build), nameof(Blueprint_Build.ExposeData))]
    private static class SaveBlueprint
    {
        private static void Postfix(Blueprint_Build __instance) => ScribeOwner(__instance);
    }

    [HarmonyPatch(typeof(Frame), nameof(Frame.ExposeData))]
    private static class SaveFrame
    {
        private static void Postfix(Frame __instance) => ScribeOwner(__instance);
    }

    [HarmonyPatch(typeof(Blueprint_Build), nameof(Blueprint_Build.Label), MethodType.Getter)]
    private static class BlueprintLabel
    {
        private static void Postfix(Blueprint_Build __instance, ref string __result) =>
            MarkLabel(__instance, ref __result);
    }

    [HarmonyPatch(typeof(Frame), nameof(Frame.Label), MethodType.Getter)]
    private static class FrameLabel
    {
        private static void Postfix(Frame __instance, ref string __result) => MarkLabel(__instance, ref __result);
    }

    [HarmonyPatch(typeof(GenConstruct), nameof(GenConstruct.CanTouchTargetFromValidCell))]
    private static class ConstructionCandidate
    {
        private static bool Prefix(Thing constructible, Pawn worker) => CanWork(constructible, worker);
    }

    [HarmonyPatch(typeof(GenConstruct), nameof(GenConstruct.HandleBlockingThingJob))]
    private static class ConstructionObstructions
    {
        private static bool Prefix(Thing constructible, Pawn worker) =>
            CanWork(constructible, worker) &&
            (!Orders.TryGetValue(constructible, out _) ||
                GenConstruct.FirstBlockingThing(constructible, worker) is not Building);
    }

    [HarmonyPatch(typeof(WorkGiver_DeconstructForBlueprint), "BuildableBlueprintsAt")]
    private static class ReplacementCandidates
    {
        private static void Postfix(ref IEnumerable<Blueprint> __result) =>
            __result = __result.Where(blueprint => !Orders.TryGetValue(blueprint, out _));
    }

    [HarmonyPatch(typeof(WorkGiver_ConstructDeliverResources), "IsNewValidNearbyNeeder")]
    private static class DeliveryBatch
    {
        private static bool Prefix(Thing t, IConstructible constructible, Pawn pawn)
        {
            Orders.TryGetValue((Thing)constructible, out var primary);
            Orders.TryGetValue(t, out var nearby);
            return CanWork(t, pawn) && primary?.Owner == nearby?.Owner &&
                (primary == null) == (nearby == null);
        }
    }

    [HarmonyPatch(typeof(WorkGiver_ConstructDeliverResources), "ResourceDeliverJobFor")]
    private static class DeliveryCandidate
    {
        private static bool Prefix(Pawn pawn, IConstructible c) => CanWork((Thing)c, pawn);
    }

    [HarmonyPatch(typeof(JobDriver_HaulToContainer), nameof(JobDriver_HaulToContainer.TryMakePreToilReservations))]
    private static class DeliveryReservations
    {
        private static bool Prefix(JobDriver_HaulToContainer __instance) => CanDeliver(__instance);
    }

    [HarmonyPatch(typeof(JobDriver_HaulToContainer), "MakeNewToils")]
    private static class ActiveDelivery
    {
        private static void Prefix(JobDriver_HaulToContainer __instance) =>
            __instance.FailOn(() => !CanDeliver(__instance));
    }

    [HarmonyPatch(typeof(Blueprint), nameof(Blueprint.TryReplaceWithSolidThing))]
    private static class BlueprintTransition
    {
        private static bool Prefix(Blueprint __instance, Pawn workerPawn, ref Thing createdThing, ref bool jobEnded)
        {
            if (CanWork(__instance, workerPawn))
                return true;
            createdThing = null;
            jobEnded = false;
            return false;
        }

        private static void Postfix(Blueprint __instance, Thing createdThing, bool __result)
        {
            if (__result && createdThing is Frame)
                Transfer(__instance, createdThing);
        }
    }

    [HarmonyPatch(typeof(Frame), nameof(Frame.FailConstruction))]
    private static class FailedFrame
    {
        private static void Prefix(Frame __instance, out Frame __state)
        {
            __state = failedFrame;
            failedFrame = Orders.TryGetValue(__instance, out _) ? __instance : null;
        }

        private static void Finalizer(Frame __state) => failedFrame = __state;
    }

    [HarmonyPatch(typeof(ThingMaker), nameof(ThingMaker.MakeThing))]
    private static class RetryBlueprint
    {
        private static void Postfix(ThingDef def, Thing __result)
        {
            if (failedFrame != null && def == failedFrame.def.entityDefToBuild.blueprintDef)
                Transfer(failedFrame, __result);
        }
    }

    [HarmonyPatch(typeof(ThingUtility), nameof(ThingUtility.CheckAutoRebuildOnDestroyed))]
    private static class RebuildBlueprint
    {
        private static void Postfix(Thing thing, Blueprint_Build __result) => Transfer(thing, __result);
    }
}
