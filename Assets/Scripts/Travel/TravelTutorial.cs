using System.Collections.Generic;
using Draftmaster.Tracks;
using UnityEngine;

// Progress through the travel map's tutorial leg (Daytona -> Texas via Team HQ — see
// TravelTutorialRoute for the rules). PlayerPrefs-backed under "travel." like the rest of TravelState, so a
// mid-trip quit, a walk round a landmark or CareerReset all do the right thing.
//
// While the leg is on, the map only offers Texas as the destination, budgets enough stops for the
// detour, and tells the player to stop off at Team HQ. The car does not move until HQ has been tapped onto
// the drawn route (TravelRoute), HQ cannot be taken off it again, any hop that would leave it out of reach
// is refused, and START RACE WEEKEND is held back until it has been visited.
public static class TravelTutorial
{
    const string DoneKey = "travel.tutorial.done";
    const string LegKey = "travel.tutorial.leg";            // destination booked under the tutorial
    const string HitKeyPrefix = "travel.tutorial.hit.";     // + waypoint id -> called in this leg

    public const string PromptId = "travel.tutorial";

    public static bool Done => PlayerPrefs.GetInt(DoneKey, 0) == 1;
    public static bool LegBooked => PlayerPrefs.GetInt(LegKey, 0) == 1;

    // The tutorial is in charge of the map: either the trip is booked under it, or the player is parked at
    // Daytona (the demo's opener) with the next leg still to plan.
    public static bool Active =>
        !Done && (LegBooked || (!TravelState.HasDestination && TravelState.CurrentNodeId == TravelTutorialRoute.From));

    public static List<string> Remaining()
    {
        var left = new List<string>();
        foreach (var id in TravelTutorialRoute.Waypoints)
            if (PlayerPrefs.GetInt(HitKeyPrefix + id, 0) == 0) left.Add(id);
        return left;
    }

    static int Hops(string a, string b) => TravelGraph.ShortestHops(a, b);

    // Choosing: only the tutorial's destination is on offer.
    public static bool CanChoose(string circuitId) =>
        !Active || LegBooked || circuitId == TravelTutorialRoute.To;

    // Stops for the leg: the shortest run through both waypoints, plus the usual detour allowance.
    public static int BudgetFrom(string fromId) =>
        TravelTutorialRoute.RouteHops(fromId, Remaining(), TravelTutorialRoute.To, Hops) + TravelGraph.DetourAllowance;

    public static void BookLeg()
    {
        PlayerPrefs.SetInt(LegKey, 1);
        foreach (var id in TravelTutorialRoute.Waypoints) PlayerPrefs.DeleteKey(HitKeyPrefix + id);
        PlayerPrefs.Save();
    }

    // Every waypoint still to visit is on the route the player has drawn. Until then the car stays put.
    public static bool RouteReady
    {
        get
        {
            if (!Active || !LegBooked) return true;
            foreach (var id in Remaining()) if (!TravelRoute.HasStop(id)) return false;
            return true;
        }
    }

    public static bool CanMoveTo(string nodeId) =>
        !Active || !LegBooked ||
        (RouteReady &&
         TravelTutorialRoute.CanStep(nodeId, Remaining(), TravelTutorialRoute.To, TravelState.StopsLeft, Hops));

    // Why CanMoveTo said no, for the map's notice line.
    public static string BlockedReason(string nodeId)
    {
        if (!RouteReady) return "Not without Team HQ - tap it on the map to add it to your route.";
        return nodeId == TravelTutorialRoute.To
            ? "Not yet - Team HQ first."
            : "That road won't leave enough stops for Team HQ.";
    }

    // A waypoint the leg still needs stays on the route once it is there.
    public static bool CanRemoveStop(string nodeId) => !IsPendingWaypoint(nodeId) || !LegBooked;

    public static void OnArrived(string nodeId)
    {
        if (!Active || !LegBooked) return;
        foreach (var id in TravelTutorialRoute.Waypoints)
            if (id == nodeId) { PlayerPrefs.SetInt(HitKeyPrefix + id, 1); PlayerPrefs.Save(); }
    }

    public static bool CanStartWeekend => !Active || !LegBooked || Remaining().Count == 0;

    public static void Complete()
    {
        PlayerPrefs.SetInt(DoneKey, 1);
        PlayerPrefs.DeleteKey(LegKey);
        foreach (var id in TravelTutorialRoute.Waypoints) PlayerPrefs.DeleteKey(HitKeyPrefix + id);
        PlayerPrefs.Save();
    }

    static string NameOf(string id) => TravelGraph.Get(id)?.name ?? id;

    // What a waypoint is called on the map while the tutorial is pointing at it.
    public static string WaypointLabel(string nodeId) =>
        nodeId == TravelTutorialRoute.TeamHQ ? "TEAM HQ" : null;

    public static bool IsPendingWaypoint(string nodeId) => Active && Remaining().Contains(nodeId);

    // The prompt's one line, in the same strip as "Hold to run". Null once there is nothing to tell.
    public static string PromptText()
    {
        if (!Active) return null;
        string to = NameOf(TravelTutorialRoute.To);
        if (!LegBooked) return $"Pick {to}. {TravelTutorialRoute.Prompt}";

        if (Remaining().Count > 0)
            return RouteReady
                ? $"Route set via Team HQ - follow it, then on to {to}"
                : TravelTutorialRoute.Prompt;
        return TravelState.CurrentNodeId == TravelTutorialRoute.To
            ? "Made it - START RACE WEEKEND"
            : $"Team HQ done - follow the route to {to}";
    }
}
