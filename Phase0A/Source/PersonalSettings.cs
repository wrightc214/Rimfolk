using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Rimfolk.Phase0A;

internal static class PersonalSettings
{
    private sealed class TableView
    {
        internal bool Restricted;
        internal Pawn Pawn;
    }

    private static readonly ConditionalWeakTable<PawnTable, TableView> Views = new();

    [ThreadStatic]
    private static bool drawingRestrictedResearch;

    internal static bool AllowsTab(Type type) =>
        type == typeof(MainTabWindow_Work) || type == typeof(MainTabWindow_Schedule) ||
        type == typeof(MainTabWindow_Assign) || type == typeof(MainTabWindow_Research);

    private static bool IsPersonalTable(PawnTableDef def) =>
        def == PawnTableDefOf.Work || def == PawnTableDefOf.Restrict || def == PawnTableDefOf.Assign;

    [HarmonyPatch(typeof(PawnTable), nameof(PawnTable.PawnTableOnGUI))]
    private static class RefreshPersonalView
    {
        private static void Prefix(PawnTable __instance, PawnTableDef ___def)
        {
            if (!IsPersonalTable(___def))
                return;

            var view = Views.GetValue(__instance, _ => new TableView());
            bool restricted = PlayerCharacter.Restricted;
            Pawn owner = restricted ? PlayerCharacter.Current.AvailablePawn : null;
            if (view.Restricted == restricted && view.Pawn == owner)
                return;

            view.Restricted = restricted;
            view.Pawn = owner;
            __instance.SetDirty();
        }
    }

    [HarmonyPatch(typeof(PawnTable), "RecachePawns")]
    private static class PersonalRows
    {
        private static void Postfix(PawnTableDef ___def, List<Pawn> ___cachedPawns)
        {
            if (!PlayerCharacter.Restricted || !IsPersonalTable(___def))
                return;

            Pawn owner = PlayerCharacter.Current.AvailablePawn;
            ___cachedPawns.RemoveAll(pawn => pawn != owner);
        }
    }

    [HarmonyPatch(typeof(MainTabWindow_Work), "DoManualPrioritiesCheckbox")]
    private static class WorkPriorityMode
    {
        private static bool Prefix()
        {
            if (!PlayerCharacter.Restricted)
                return true;

            Widgets.Label(new Rect(5f, 5f, 235f, 30f), "Player character work");
            return false;
        }
    }

    [HarmonyPatch(typeof(WindowStack), nameof(WindowStack.Add))]
    private static class SharedPolicyEditors
    {
        private static bool Prefix(Window window) =>
            !PlayerCharacter.Restricted || window is not (
                Dialog_ManageAreas or Dialog_ManageApparelPolicies or Dialog_ManageFoodPolicies or
                Dialog_ManageDrugPolicies or Dialog_ManageReadingPolicies);
    }

    [HarmonyPatch(typeof(MainTabWindow_Research), nameof(MainTabWindow_Research.DoWindowContents))]
    private static class ResearchDrawing
    {
        private static void Prefix(out bool __state)
        {
            __state = drawingRestrictedResearch;
            drawingRestrictedResearch = PlayerCharacter.Restricted;
        }

        private static void Finalizer(bool __state) => drawingRestrictedResearch = __state;
    }

    [HarmonyPatch(typeof(MainTabWindow_Research), "DrawStartButton")]
    private static class ResearchActions
    {
        private static bool Prefix(Rect startButRect)
        {
            if (!PlayerCharacter.Restricted)
                return true;

            Widgets.Label(startButRect, "Communal research · read-only");
            return false;
        }
    }

    [HarmonyPatch(typeof(MainTabWindow_Research), "DoBeginResearch")]
    private static class DeferredResearch
    {
        private static bool Prefix() => !PlayerCharacter.Restricted;
    }

    [HarmonyPatch(typeof(ResearchManager), nameof(ResearchManager.SetCurrentProject))]
    private static class ResearchDebugStart
    {
        private static bool Prefix() => !drawingRestrictedResearch;
    }

    [HarmonyPatch(typeof(ResearchManager), nameof(ResearchManager.FinishProject))]
    private static class ResearchDebugFinish
    {
        private static bool Prefix() => !drawingRestrictedResearch;
    }

    [HarmonyPatch(typeof(ResearchManager), nameof(ResearchManager.ApplyTechprint))]
    private static class ResearchDebugTechprint
    {
        private static bool Prefix() => !drawingRestrictedResearch;
    }
}
