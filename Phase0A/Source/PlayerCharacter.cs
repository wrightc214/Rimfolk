using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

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
    private static readonly string BuildId = ReadBuildId();

    private Pawn pawn;
    private bool designated;
    private bool developerOverride;
    private HashSet<Window> windowsBeforeOverride;

    public PlayerCharacter(Game game) { }

    internal static PlayerCharacter Current => Verse.Current.Game?.GetComponent<PlayerCharacter>();
    internal static bool Restricted => Current is { } state && (!state.developerOverride || !Prefs.DevMode);
    internal Pawn AvailablePawn => Available(pawn) ? pawn : null;
    internal bool IsDesignatedPawn(Pawn candidate) => candidate != null && candidate == pawn;
    internal bool HasDesignatedPawn => pawn != null;
    internal bool CanControl(Pawn candidate) => candidate != null && candidate == pawn && Available(candidate);

    private static bool Available(Pawn candidate) => UnavailableReason(candidate) == null;

    private static string UnavailableReason(Pawn candidate) => candidate switch
    {
        null => "Pawn unavailable",
        { Dead: true } => "Dead",
        { Spawned: false } => "Off map",
        _ when candidate.Map != Find.CurrentMap => "On another map",
        { IsFreeColonist: false } => "No longer a free colonist",
        { Downed: true } => "Downed",
        { InMentalState: true } => "Mental break",
        _ => null
    };

    private static string ReadBuildId()
    {
        string version = typeof(Phase0AMod).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        string revision = version?.Split('+', 2).ElementAtOrDefault(1);
        return revision?.Length >= 12 ? revision[..12] : "local build";
    }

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

        bool devMode = Prefs.DevMode;
        bool unlocked = developerOverride && devMode;
        var choice = Find.Selector.SingleSelectedThing as Pawn;
        bool canDesignate = (!designated || unlocked) && Available(choice) && choice != pawn;
        string reason = designated ? UnavailableReason(pawn) : null;
        string status = pawn == null
            ? designated ? "PC unavailable" : "PC unassigned"
            : $"PC: {pawn.LabelShortCap}";
        string help = null;
        if (designated && (pawn == null || pawn.Dead))
            help = unlocked
                ? "Select a living colonist to designate."
                : devMode ? "Unlock to designate a replacement." : "Enable Development Mode to replace the PC.";

        const float width = 282f;
        const float inset = 8f;
        float textWidth = width - 2f * inset;
        float statusHeight = Text.CalcHeight(status, textWidth);
        float helpHeight = help == null ? 0f : Text.CalcHeight(help, textWidth);
        float height = 2f * inset + statusHeight + 23f + (reason == null ? 0f : 23f) +
            helpHeight + (canDesignate ? 26f : 0f) + (devMode ? 26f : 0f);
        var panel = new Rect(UI.screenWidth - width - 12f, 106f, width, height);
        Widgets.DrawMenuSection(panel);
        float x = panel.x + inset;
        float y = panel.y + inset;
        Widgets.Label(new Rect(x, y, textWidth, statusHeight), status);
        y += statusHeight;
        Widgets.Label(new Rect(x, y, textWidth, 23f),
            $"{(unlocked ? "Override active" : "Locked")} · Build {BuildId}");
        y += 23f;

        if (reason != null)
        {
            Widgets.Label(new Rect(x, y, textWidth, 23f), reason);
            y += 23f;
        }

        if (help != null)
        {
            Widgets.Label(new Rect(x, y, textWidth, helpHeight), help);
            y += helpHeight;
        }

        if (canDesignate)
        {
            if (Widgets.ButtonText(new Rect(x, y, textWidth, 22f), "Designate selected pawn"))
            {
                pawn = choice;
                designated = true;
                if (!unlocked)
                    ClearManagementControls();
            }
            y += 26f;
        }

        if (devMode && Widgets.ButtonText(new Rect(x, y, textWidth, 22f),
                unlocked ? "Dev override ON · re-lock" : "Dev override OFF · unlock"))
            SetOverride(!unlocked);
    }

    private void SetOverride(bool enabled)
    {
        if (enabled)
        {
            windowsBeforeOverride = Find.WindowStack.Windows.ToHashSet();
            developerOverride = true;
            return;
        }

        developerOverride = false;
        if (Find.WorldRoutePlanner is { Active: true } planner)
            planner.Stop();

        var stack = Find.WindowStack;
        foreach (Window window in stack.Windows.ToArray())
        {
            if (window is FloatMenu || window.layer != WindowLayer.GameUI ||
                !windowsBeforeOverride.Contains(window))
                stack.TryRemove(window, false);
        }

        windowsBeforeOverride = null;
        ClearManagementControls();
    }

    private void ClearManagementControls()
    {
        Find.DesignatorManager?.Deselect();
        Find.Targeter?.StopTargeting();
        Find.WorldTargeter?.StopTargeting();
        Find.Selector?.gotoController?.Deactivate();
        Find.WorldInterface?.inspectPane?.CloseOpenTab();
        (MainButtonDefOf.Inspect.TabWindow as MainTabWindow_Inspect)?.CloseOpenTab();
        if (!ControlPatches.AllowedMainTab(Find.MainTabsRoot?.OpenTab))
            Find.MainTabsRoot.SetCurrentTab(null, false);

        foreach (Map map in Find.Maps)
        foreach (Pawn other in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
        {
            if (other == pawn)
                continue;

            var jobs = other.jobs;
            if (jobs != null)
            {
                var draftedOrders = jobs.jobQueue
                    .Where(queued => queued.tag == JobTag.DraftedOrder)
                    .Select(queued => queued.job)
                    .ToHashSet();
                jobs.jobQueue.RemoveAll(other, job => job.playerForced || draftedOrders.Contains(job));

                if (jobs.curJob is { playerForced: true })
                    jobs.EndCurrentJob(JobCondition.InterruptForced, startNewJob: false);
            }

            if (other.Drafted)
                other.drafter.Drafted = false;
        }
    }
}
