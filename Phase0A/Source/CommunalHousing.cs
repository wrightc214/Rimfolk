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
    private Plant pendingTree;

    public CommunalHousing(Map map) : base(map) { }

    public override void ExposeData()
    {
        Scribe_Values.Look(ref nextReviewTick, "rimfolkNextHousingReview");
        Scribe_References.Look(ref pendingTree, "rimfolkHousingTree");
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
        if (residents.Count < 2 || !residents.Any(pawn =>
                !player.IsDesignatedPawn(pawn) && !pawn.Downed && !pawn.InMentalState &&
                !pawn.WorkTypeIsDisabled(WorkTypeDefOf.Construction) &&
                pawn.workSettings?.WorkIsActive(WorkTypeDefOf.Construction) == true))
            return;

        ThingDef bed = ThingDefOf.Bed;
        int capacity = map.listerBuildings.allBuildingsColonist.OfType<Building_Bed>()
            .Where(existing => existing.def.building.bed_humanlike && !existing.ForPrisoners && !existing.Medical)
            .Sum(existing => existing.SleepingSlotsCount);
        if (capacity >= residents.Count)
            return;

        var material = ThingDefOf.WoodLog;
        var plans = map.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint)
            .Concat(map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame))
            .Where(thing => thing.Faction == Faction.OfPlayer).ToArray();
        // Let vanilla finish any ordinary bed already in progress before commissioning another.
        if (plans.Any(thing => thing.def.entityDefToBuild is ThingDef { building.bed_humanlike: true }))
            return;

        int committedWood = plans.OfType<IConstructible>().Sum(plan => plan.ThingCountNeeded(material));
        int cost = bed.CostListAdjusted(material).Where(ingredient => ingredient.thingDef == material)
            .Sum(ingredient => ingredient.count);
        if (cost == 0)
            return;
        int woodShortfall = cost * 2 + committedWood + OperatingWoodReserve(material) -
            map.resourceCounter.GetCount(material);

        foreach (var existing in map.listerBuildings.allBuildingsColonist.OfType<Building_Bed>())
        {
            if (!existing.def.building.bed_humanlike || existing.ForPrisoners || existing.Medical)
                continue;
            Room room = existing.GetRoom();
            if (room == null || room.PsychologicallyOutdoors)
                continue;

            foreach (IntVec3 cell in room.Cells)
            {
                if (!CanPlaceBed(cell, existing.Rotation, room, bed, material))
                    continue;

                if (woodShortfall > 0)
                {
                    QueueWoodHarvest(cell, material, woodShortfall, player);
                    return;
                }

                GenConstruct.PlaceBlueprintForBuild(bed, cell, map, existing.Rotation, Faction.OfPlayer, material);
                Messages.Message("The colony planned another bed.", new TargetInfo(cell, map),
                    MessageTypeDefOf.NeutralEvent, historical: false);
                return;
            }
        }
    }

    private int OperatingWoodReserve(ThingDef wood)
    {
        int required = 0;
        foreach (Building building in map.listerBuildings.allBuildingsColonist)
        {
            var fuel = building.TryGetComp<CompRefuelable>();
            if (fuel != null && fuel.Props.fuelFilter.Allows(wood))
                required += fuel.GetFuelCountToFullyRefuel();

            if (building is not Building_WorkTable table ||
                table.billStack.FirstShouldDoNow is not Bill_Production bill)
                continue;
            foreach (IngredientCount ingredient in bill.recipe.ingredients)
            {
                if (ingredient.filter.AllowedThingDefs.All(def => def == wood) &&
                    ingredient.filter.Allows(wood) && bill.IsFixedOrAllowedIngredient(wood))
                    required += UnityEngine.Mathf.CeilToInt(ingredient.GetBaseCount());
            }
        }
        return required;
    }

    private void QueueWoodHarvest(IntVec3 site, ThingDef wood, int shortfall, PlayerCharacter player)
    {
        var manager = map.designationManager;
        if (pendingTree is { Spawned: true } && manager.DesignationOn(pendingTree, DesignationDefOf.HarvestPlant) != null)
            return;
        pendingTree = null;

        var workers = map.mapPawns.FreeColonistsSpawned.Where(pawn =>
            !player.IsDesignatedPawn(pawn) && !pawn.Downed && !pawn.InMentalState).ToArray();
        var haulers = workers.Where(pawn => pawn.workSettings?.WorkIsActive(WorkTypeDefOf.Hauling) == true).ToArray();
        if (haulers.Length == 0)
            return;

        int woodAwaitingStorage = map.listerThings.ThingsOfDef(wood)
            .Where(stack => stack.Spawned && !stack.IsInValidStorage() && haulers.Any(hauler =>
                !stack.IsForbidden(hauler) && hauler.CanReach(stack, PathEndMode.ClosestTouch, Danger.Some)))
            .Sum(stack => stack.stackCount);
        if (woodAwaitingStorage >= shortfall)
            return;

        var cutters = workers.Where(pawn => pawn.workSettings?.WorkIsActive(WorkTypeDefOf.PlantCutting) == true).ToArray();
        if (cutters.Length == 0)
            return;

        foreach (IntVec3 cell in GenRadial.RadialCellsAround(site, ForestryRadius, true))
        {
            if (!cell.InBounds(map) || cell.Fogged(map) || map.zoneManager.ZoneAt(cell) is Zone_Growing)
                continue;
            if (cell.GetPlant(map) is not { HarvestableNow: true } tree ||
                !tree.def.plant.IsTree || tree.def.plant.isStump || tree.def.plant.harvestedThingDef != wood ||
                tree.def.plant.warnIfMarkedForCut || manager.HasMapDesignationOn(tree) ||
                map.reservationManager.IsReserved(tree) ||
                tree.TryGetComp(out CompPlantPreventCutting protection) && protection.PreventCutting)
                continue;
            if (!cutters.Any(cutter => !tree.IsForbidden(cutter) &&
                cutter.CanReach(tree, PathEndMode.ClosestTouch, Danger.Some) &&
                PlantUtility.PawnWillingToCutPlant_Job(tree, cutter)))
                continue;

            manager.AddDesignation(new Designation(tree, DesignationDefOf.HarvestPlant));
            pendingTree = tree;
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
