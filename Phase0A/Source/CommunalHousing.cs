using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace Rimfolk.Phase0A;

public sealed class CommunalHousing : MapComponent
{
    private const int ReviewInterval = 2500;
    private const float ForestryRadius = 24f;
    private int nextReviewTick;

    public CommunalHousing(Map map) : base(map) { }

    public override void ExposeData()
    {
        Scribe_Values.Look(ref nextReviewTick, "rimfolkNextHousingReview");
    }

    public override void MapComponentTick()
    {
        int tick = Find.TickManager.TicksGame;
        if (tick < nextReviewTick)
            return;
        nextReviewTick = tick + ReviewInterval;

        var player = PlayerCharacter.Current;
        if (!PlayerCharacter.Restricted || !player.HasDesignatedPawn || !map.IsPlayerHome)
            return;

        var residents = map.mapPawns.FreeColonistsSpawned;
        if (residents.Count < 2)
            return;

        var material = ThingDefOf.WoodLog;
        ThingDef bed = ThingDefOf.Bed;
        int cost = bed.CostListAdjusted(material).Where(ingredient => ingredient.thingDef == material)
            .Sum(ingredient => ingredient.count);
        var plans = map.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint)
            .Concat(map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame))
            .Where(thing => thing.Faction == Faction.OfPlayer).ToArray();
        var (fuelDemand, craftingReserve) = OperatingWoodNeeds(material);
        int committedWood = plans.OfType<IConstructible>().Sum(plan => plan.ThingCountNeeded(material));
        int available = map.resourceCounter.GetCount(material) - committedWood - fuelDemand;
        int reservePerResident = Faction.OfPlayer.def.techLevel < TechLevel.Industrial ? 15 : 10;
        int minimum = residents.Count * reservePerResident + craftingReserve;
        int maximum = minimum + System.Math.Max(cost, (minimum + 1) / 2);
        var workers = residents.Where(pawn => !player.IsDesignatedPawn(pawn) &&
            !pawn.Downed && !pawn.InMentalState).ToArray();
        if (available < minimum)
            QueueWoodHarvest(material, maximum - available, workers);

        if (!workers.Any(pawn => !pawn.WorkTypeIsDisabled(WorkTypeDefOf.Construction) &&
                pawn.workSettings?.WorkIsActive(WorkTypeDefOf.Construction) == true))
            return;

        var beds = map.listerBuildings.allBuildingsColonist.OfType<Building_Bed>()
            .Where(existing => existing.def.building.bed_humanlike && !existing.ForPrisoners && !existing.Medical)
            .ToArray();
        // A shared bed counts for both residents only when both are actually assigned.
        if (beds.Sum(existing => System.Math.Max(1, existing.OwnersForReading.Count)) >= residents.Count ||
            plans.Any(thing => thing.def.entityDefToBuild is ThingDef { building.bed_humanlike: true }))
            return;

        if (cost == 0 || available - cost < minimum)
            return;

        foreach (var existing in beds)
        {
            Room room = existing.GetRoom();
            if (room == null || room.PsychologicallyOutdoors)
                continue;

            foreach (IntVec3 cell in room.Cells)
            {
                if (!CanPlaceBed(cell, existing.Rotation, room, bed, material))
                    continue;

                GenConstruct.PlaceBlueprintForBuild(bed, cell, map, existing.Rotation, Faction.OfPlayer, material);
                Messages.Message("The colony planned another bed.", new TargetInfo(cell, map),
                    MessageTypeDefOf.NeutralEvent, historical: false);
                return;
            }
        }
    }

    private (int fuelDemand, int craftingReserve) OperatingWoodNeeds(ThingDef wood)
    {
        int fuelDemand = 0;
        int craftingReserve = 0;
        foreach (Building building in map.listerBuildings.allBuildingsColonist)
        {
            var fuel = building.TryGetComp<CompRefuelable>();
            if (fuel != null && fuel.Props.fuelFilter.Allows(wood))
                fuelDemand += fuel.GetFuelCountToFullyRefuel();

            if (building is not Building_WorkTable table ||
                table.billStack.FirstShouldDoNow is not Bill_Production bill)
                continue;
            foreach (IngredientCount ingredient in bill.recipe.ingredients)
            {
                if (ingredient.filter.AllowedThingDefs.All(def => def == wood) &&
                    ingredient.filter.Allows(wood) && bill.IsFixedOrAllowedIngredient(wood))
                    craftingReserve += UnityEngine.Mathf.CeilToInt(ingredient.GetBaseCount());
            }
        }
        return (fuelDemand, craftingReserve);
    }

    private void QueueWoodHarvest(ThingDef wood, int shortfall, Pawn[] workers)
    {
        var manager = map.designationManager;
        var haulers = workers.Where(pawn => pawn.workSettings?.WorkIsActive(WorkTypeDefOf.Hauling) == true).ToArray();
        if (haulers.Length == 0)
            return;

        int woodAwaitingStorage = map.listerThings.ThingsOfDef(wood)
            .Where(stack => stack.Spawned && !stack.IsInValidStorage() && haulers.Any(hauler =>
                !stack.IsForbidden(hauler) && hauler.CanReach(stack, PathEndMode.ClosestTouch, Danger.Some)))
            .Sum(stack => stack.stackCount);
        var cutters = workers.Where(pawn => pawn.workSettings?.WorkIsActive(WorkTypeDefOf.PlantCutting) == true).ToArray();
        if (cutters.Length == 0)
            return;

        int expectedWood = manager.SpawnedDesignationsOfDef(DesignationDefOf.HarvestPlant)
            .Concat(manager.SpawnedDesignationsOfDef(DesignationDefOf.CutPlant))
            .Where(order => !PersonalDesignations.IsPersonal(order))
            .Select(order => order.target.Thing).OfType<Plant>().Distinct()
            .Where(tree => tree.HarvestableNow && tree.def.plant.harvestedThingDef == wood)
            .Sum(tree => tree.YieldNow());
        int remaining = shortfall - woodAwaitingStorage - expectedWood;
        if (remaining <= 0)
            return;

        var candidates = GenRadial.RadialCellsAround(cutters[0].Position, ForestryRadius, true)
            .Where(cell => cell.InBounds(map) && !cell.Fogged(map) && map.zoneManager.ZoneAt(cell) is not Zone_Growing)
            .Select(cell => cell.GetPlant(map))
            .Where(tree => tree is { HarvestableNow: true } && tree.def.plant.IsTree)
            .OrderByDescending(tree => tree.Growth >= 1f);
        foreach (Plant tree in candidates)
        {
            if (tree.def.plant.isStump || tree.def.plant.harvestedThingDef != wood ||
                tree.def.plant.warnIfMarkedForCut || manager.HasMapDesignationOn(tree) ||
                map.reservationManager.IsReserved(tree) ||
                tree.TryGetComp(out CompPlantPreventCutting protection) && protection.PreventCutting)
                continue;
            if (!cutters.Any(cutter => !tree.IsForbidden(cutter) &&
                cutter.CanReach(tree, PathEndMode.ClosestTouch, Danger.Some) &&
                PlantUtility.PawnWillingToCutPlant_Job(tree, cutter)))
                continue;

            manager.AddDesignation(new Designation(tree, DesignationDefOf.HarvestPlant));
            remaining -= tree.YieldNow();
            if (remaining <= 0)
                return;
        }
    }

    private bool CanPlaceBed(IntVec3 cell, Rot4 rotation, Room room, ThingDef bed, ThingDef material)
    {
        foreach (IntVec3 occupied in GenAdj.OccupiedRect(cell, rotation, bed.Size))
        {
            if (!occupied.InBounds(map) || occupied.Fogged(map) || !map.areaManager.Home[occupied] ||
                occupied.GetRoom(map) != room || occupied.GetThingList(map).Count != 0 ||
                map.designationManager.HasMapDesignationAt(occupied))
                return false;
        }

        return GenConstruct.CanPlaceBlueprintAt(bed, cell, rotation, map, false, stuffDef: material).Accepted;
    }
}
