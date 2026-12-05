using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Rimfolk.Phase0A;

internal static class PersonalBills
{
    private sealed class Ownership
    {
        internal Pawn Owner;
    }

    private static readonly ConditionalWeakTable<Bill, Ownership> Orders = new();

    internal static Building_WorkTable SelectedWorktable =>
        Find.Selector.SingleSelectedThing is Building_WorkTable table &&
        table.Spawned && table.Map == Find.CurrentMap && table.Faction == Faction.OfPlayer
            ? table : null;

    private static bool CanEdit(Bill bill) =>
        Orders.TryGetValue(bill, out var order) && order.Owner != null &&
        PlayerCharacter.Current?.AvailablePawn == order.Owner &&
        SelectedWorktable?.billStack == bill.billStack &&
        !bill.DeletedOrDereferenced;

    [HarmonyPatch(typeof(Bill), nameof(Bill.ExposeData))]
    private static class SaveOwnership
    {
        private static void Postfix(Bill __instance)
        {
            bool personal = Orders.TryGetValue(__instance, out var order);
            Scribe_Values.Look(ref personal, "rimfolkPersonalBill");
            if (!personal)
                return;

            order ??= Orders.GetValue(__instance, _ => new Ownership());
            Scribe_References.Look(ref order.Owner, "rimfolkPersonalBillOwner");
        }
    }

    [HarmonyPatch(typeof(Bill), nameof(Bill.PawnAllowedToStartAnew))]
    private static class WorkEligibility
    {
        private static void Postfix(Bill __instance, Pawn p, ref bool __result)
        {
            if (__result && Orders.TryGetValue(__instance, out var order))
                __result = order.Owner == p && PlayerCharacter.Current?.IsDesignatedPawn(p) == true &&
                    p.IsFreeColonist && !p.Dead &&
                    !p.Downed && !p.InMentalState;
        }
    }

    [HarmonyPatch(typeof(ITab_Bills), "FillTab")]
    private static class WorktableTab
    {
        private static bool Prefix(ref Vector2 ___scrollPosition, ref float ___viewHeight,
            ref Bill ___mouseoverBill)
        {
            if (!PlayerCharacter.Restricted)
                return true;

            var table = SelectedWorktable;
            if (table == null)
                return false;

            ___mouseoverBill = table.billStack.DoListing(new Rect(10f, 10f, 400f, 460f),
                () => RecipeOptions(table), ref ___scrollPosition, ref ___viewHeight);
            return false;
        }

        private static List<FloatMenuOption> RecipeOptions(Building_WorkTable table)
        {
            var owner = PlayerCharacter.Current?.AvailablePawn;
            if (owner == null)
                return new List<FloatMenuOption> { new("The player character is unavailable.", null) };

            var options = new List<FloatMenuOption>();
            foreach (RecipeDef recipe in table.def.AllRecipes.OrderByDescending(recipe => recipe.displayPriority))
            {
                if (!CanUseRecipe(recipe, table, owner))
                    continue;

                options.Add(new FloatMenuOption(recipe.LabelCap, () => AddOrder(table, recipe, owner)));
            }

            if (options.Count == 0)
                options.Add(new FloatMenuOption("NoneBrackets".Translate(), null));
            return options;
        }

        private static void AddOrder(Building_WorkTable table, RecipeDef recipe, Pawn owner)
        {
            if (!PlayerCharacter.Restricted || PlayerCharacter.Current?.AvailablePawn != owner ||
                SelectedWorktable != table || table.billStack.Count >= BillStack.MaxCount ||
                !CanUseRecipe(recipe, table, owner))
                return;

            if (recipe.MakeNewBill() is not Bill_Production bill)
                return;

            bill.SetPawnRestriction(owner);
            Orders.Add(bill, new Ownership { Owner = owner });
            table.billStack.AddBill(bill);
        }

        private static bool CanUseRecipe(RecipeDef recipe, Building_WorkTable table, Pawn owner) =>
            recipe.AvailableNow && recipe.AvailableOnNow(table) &&
            (!recipe.mechanitorOnlyRecipe || MechanitorUtility.IsMechanitor(owner));
    }

    [HarmonyPatch(typeof(Bill), nameof(Bill.DoInterface))]
    private static class BillRow
    {
        private static bool Prefix(Bill __instance, float x, float y, float width, int index, ref Rect __result)
        {
            if (!PlayerCharacter.Restricted || CanEdit(__instance))
                return true;

            var rect = new Rect(x, y, width, 53f);
            if (index % 2 == 0)
                Widgets.DrawAltRect(rect);
            string scope = Orders.TryGetValue(__instance, out var order)
                ? order.Owner == null ? "Personal · owner unavailable" : $"Personal · {order.Owner.LabelShortCap}"
                : "Communal";
            Widgets.Label(rect.ContractedBy(5f), $"{__instance.LabelCap}\n{scope}");
            if (__instance is Bill_Production production)
                TooltipHandler.TipRegion(rect, production.RepeatInfoText);
            __result = rect;
            return false;
        }

    }

    [HarmonyPatch(typeof(Bill_Production), nameof(Bill_Production.LabelCap), MethodType.Getter)]
    private static class PersonalBillLabel
    {
        private static void Postfix(Bill_Production __instance, ref string __result)
        {
            if (PlayerCharacter.Restricted && CanEdit(__instance))
                __result = "Personal · " + __result;
        }
    }

    [HarmonyPatch(typeof(Dialog_BillConfig), nameof(Dialog_BillConfig.DoWindowContents))]
    private static class ConfigureBill
    {
        private static bool Prefix(Bill_Production ___bill, Rect inRect)
        {
            if (!PlayerCharacter.Restricted || CanEdit(___bill))
                return true;
            Widgets.Label(inRect, "This bill is read-only.");
            return false;
        }
    }

    [HarmonyPatch(typeof(Dialog_BillConfig), "GeneratePawnRestrictionOptions")]
    private static class WorkerOptions
    {
        private static bool Prefix(ref IEnumerable<Widgets.DropdownMenuElement<Pawn>> __result)
        {
            if (!PlayerCharacter.Restricted)
                return true;
            __result = Array.Empty<Widgets.DropdownMenuElement<Pawn>>();
            return false;
        }
    }

    [HarmonyPatch(typeof(BillStack), nameof(BillStack.Reorder))]
    private static class ReorderPersonalBills
    {
        private static bool Prefix(BillStack __instance, Bill bill, int offset)
        {
            if (!PlayerCharacter.Restricted)
                return true;
            if (!CanEdit(bill) || offset is not (-1 or 1))
                return false;

            var bills = __instance.Bills;
            int from = bills.IndexOf(bill);
            for (int to = from + offset; to >= 0 && to < bills.Count; to += offset)
            {
                if (!CanEdit(bills[to]))
                    continue;
                (bills[from], bills[to]) = (bills[to], bills[from]);
                break;
            }
            return false;
        }
    }
}
