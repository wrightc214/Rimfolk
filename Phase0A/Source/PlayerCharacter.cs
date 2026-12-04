using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Rimfolk.Phase0A;

public sealed class Phase0AMod : Mod
{
    public Phase0AMod(ModContentPack content) : base(content)
    {
        new Harmony("wrightc214.rimfolk.phase0a").PatchAll(typeof(Phase0AMod).Assembly);
    }
}

public sealed class PlayerCharacter : GameComponent
{
    private Pawn pawn;
    private bool designated;
    private bool developerOverride;

    public PlayerCharacter(Game game) { }

    internal static PlayerCharacter Current => Verse.Current.Game?.GetComponent<PlayerCharacter>();
    internal static bool Restricted => Current is { developerOverride: false };
    internal bool CanControl(Pawn candidate) => candidate != null && candidate == pawn && Available(candidate);

    private static bool Available(Pawn candidate) =>
        candidate is { Dead: false, Spawned: true, Downed: false, InMentalState: false, IsFreeColonist: true } &&
        candidate.Map == Find.CurrentMap;

    public override void ExposeData()
    {
        Scribe_References.Look(ref pawn, "rimfolkPhase0APawn");
        Scribe_Values.Look(ref designated, "rimfolkPhase0ADesignated");
    }

    public override void LoadedGame() => ClearManagementControls();

    public override void GameComponentUpdate()
    {
        if (developerOverride && !Prefs.DevMode)
            SetOverride(false);
    }

    public override void GameComponentOnGUI()
    {
        if (Find.CurrentMap == null)
            return;

        var panel = new Rect(UI.screenWidth - 242f, 106f, 230f, 84f);
        Widgets.DrawMenuSection(panel);
        string status = pawn != null ? $"PC: {pawn.LabelShortCap}" : "PC: unassigned";
        if (designated && !Available(pawn))
            status = pawn == null ? "PC: unavailable" : $"{status} (unavailable)";
        Widgets.Label(new Rect(panel.x + 8f, panel.y + 4f, 214f, 27f), status);

        var choice = Find.Selector.SingleSelectedThing as Pawn;
        if ((!designated || developerOverride) && Available(choice) && choice != pawn &&
            Widgets.ButtonText(new Rect(panel.x + 8f, panel.y + 30f, 214f, 22f), "Designate selected pawn"))
        {
            pawn = choice;
            designated = true;
            if (!developerOverride)
                ClearManagementControls();
        }

        if (Prefs.DevMode && Widgets.ButtonText(new Rect(panel.x + 8f, panel.y + 55f, 214f, 22f),
                developerOverride ? "Dev override ON · re-lock" : "Dev override OFF · unlock"))
            SetOverride(!developerOverride);
    }

    private void SetOverride(bool enabled)
    {
        developerOverride = enabled;
        if (!enabled)
            ClearManagementControls();
    }

    private void ClearManagementControls()
    {
        Find.DesignatorManager?.Deselect();
        Find.Targeter?.StopTargeting();
        if (!ControlPatches.AllowedMainTab(Find.MainTabsRoot?.OpenTab))
            Find.MainTabsRoot.SetCurrentTab(null, false);

        // Restore ordinary idle behavior for any pawns left drafted during setup or override.
        foreach (Map map in Find.Maps)
        foreach (Pawn other in map.mapPawns.FreeColonistsSpawned)
        {
            if (other != pawn && other.Drafted)
                other.drafter.Drafted = false;
        }
    }
}
