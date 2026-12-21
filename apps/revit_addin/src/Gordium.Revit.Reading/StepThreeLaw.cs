namespace Gordium.Revit.Reading;

/// <summary>The law step 3's exit-door and escape-window suggestions cite, by the code that governs the building (live
/// Revit check, 2026-12-20: on an R-2 apartment building, governed by the Building Code, the doors to the outside were
/// pre-ticked "Each dwelling unit needs one exit door (R318.2): keep Yes on its main one"; R318.2 is the Residential
/// Code's, for one- and two-family dwellings, and "keep Yes on its main one" could lead an architect to untick a real
/// building exit). Revit-free and tested (StepThreeLawTests).
/// <para>The law, quoted from the books Gordium holds (PDF pages; the same files the state folders' sources.yaml name):</para>
/// <list type="bullet">
/// <item>RCNYS 2025 R318.2 (p.99): "Not less than one egress door shall be provided for each dwelling unit. ... Other doors
/// shall not be required to comply with these minimum dimensions." So in a house each unit's one exit door is the one
/// held to its size: keeping Yes on its main one alone is the law's own reading.</item>
/// <item>BCNYS 2025 1006.3.3 (p.316): "Each story and occupiable roof shall have the minimum number of separate and distinct
/// exits, or access to exits, as specified in Table 1006.3.3." A door to the outside may be one of those exits; the
/// Building Code has no "one door per dwelling unit" (1006.3.4 item 5 lets a dwelling unit have a single exit, or access to
/// one, on conditions). The exits its rules count are the doors marked Gordium: Exit (the Building exits page,
/// <c>doors[].exit_kind</c>); none of the Building Code's rules reads this tick (<c>doors[].exit</c>, the Residential
/// Code's egress door: its rulebook's rules read it, the Building Code's read <c>means_of_egress_door</c> parts). So
/// the advice is never to untick one: Gordium can't tell which doors are exits.</item>
/// <item>Escape openings: RCNYS R319.1 (p.102): "... every sleeping room shall have not less than one operable emergency
/// escape and rescue opening."; BCNYS 1031.2 (pp.359-360) asks them only in the occupancies it lists (Group R-2 on a
/// story with one exit, R-3, R-4): "Basements and sleeping rooms below the fourth story above grade plane shall have not
/// fewer than one emergency escape and rescue opening in accordance with this section."</item>
/// </list>
/// <para>Which code: the Building Code where the form's own facts put the building under it (its use, or R101.2's
/// exception taken: never a weaker code than the facts require); else the code the last check decided, while none of the
/// facts that decide it has changed since; else not known, and the words say both codes. Never the Residential Code by
/// the form's own reading of a house (review round 2: a house the check can't decide, with care, a home occupation, rooms
/// let, an accessory dwelling unit or more than three stories, would have been told "keep Yes on its main one"): only
/// the check, deciding it from every fact RCNYS R101.2 reads (packages/design_checker/design_checker/code_scope.py),
/// says a house is the Residential Code's.</para>
/// </summary>
public static class StepThreeLaw
{
    /// <summary>The code that governs as step 3 knows it: <see cref="CodeBookRows.Building"/>,
    /// <see cref="CodeBookRows.Residential"/>, or null (not known yet).</summary>
    /// <param name="buildingCode">The form's facts put the building under the Building Code (SetupSteps.BuildingCodeGoverns).</param>
    /// <param name="checkedCode">The code the last check decided, while the facts that decide it are unchanged since; else null.</param>
    public static string? Code(bool buildingCode, string? checkedCode) =>
        buildingCode ? CodeBookRows.Building
        : checkedCode is CodeBookRows.Residential or CodeBookRows.Building ? checkedCode
        : null;

    /// <summary>Why a door to the outside is pre-ticked as an exit door, after where it is: the governing code's own
    /// section, and never advice to untick a door that may be a required exit (only the Residential Code, which asks
    /// one per dwelling unit, says to keep Yes on its main one).</summary>
    /// <param name="code">The code (<see cref="Code"/>).</param>
    /// <param name="routes">The Building exits page is shown (its doors marked Gordium: Exit are the exits counted).</param>
    public static string ExitDoor(string? code, bool routes) => code switch
    {
        CodeBookRows.Residential => ResidentialExit + ": keep Yes on its main one",
        CodeBookRows.Building => BuildingExit + ": " + KeepEvery + (routes ? CountedOnExits : ""),
        _ => Unsettled + " " + ResidentialExitLower + "; under the Building Code, " + BuildingExitLower + ". " + KeepEvery,
    };

    /// <summary>The law after the architect's own EGRESS note on a door: the governing code's section, no advice.</summary>
    public static string NotedExitDoor(string? code) => code switch
    {
        CodeBookRows.Residential => ResidentialExit,
        CodeBookRows.Building => BuildingExit,
        _ => Unsettled + " " + ResidentialExitLower + "; under the Building Code, " + BuildingExitLower,
    };

    /// <summary>The law after a suggested No on a sleeping room's other windows (one is suggested Yes).</summary>
    public static string EscapeOne(string? code) => code switch
    {
        CodeBookRows.Residential => "one per sleeping room is what the law asks (RCNYS R319.1)",
        CodeBookRows.Building => "one per sleeping room is what the law asks where it asks one (BCNYS 1031.2)",
        _ => "one per sleeping room is what the law asks (RCNYS R319.1; BCNYS 1031.2, where it asks one)",
    };

    /// <summary>RCNYS R318.2, in the pane's words.</summary>
    public const string ResidentialExit = "Each dwelling unit needs one exit door (RCNYS R318.2)";

    /// <summary>BCNYS 1006.3.3, in the pane's words.</summary>
    public const string BuildingExit = "A door to the outside may be one of the building's exits, and each story needs its exits (BCNYS 1006.3.3)";

    /// <summary>The advice wherever a door to the outside may be a required exit: never untick one.</summary>
    public const string KeepEvery = "Gordium can't tell which doors are exits, so keep Yes on every door to the outside that is one";

    /// <summary>Where the Building Code's exits are counted from, when that page is shown.</summary>
    public const string CountedOnExits = " (the exits the Building Code's rules count are the doors marked on Building exits)";

    /// <summary>The start of the words when the code isn't known yet.</summary>
    public const string Unsettled = "Which code governs isn't known yet (the check decides it): under the Residential Code,";

    private const string ResidentialExitLower = "each dwelling unit needs one exit door (RCNYS R318.2)";
    private const string BuildingExitLower = "each story needs its exits, and a door to the outside may be one (BCNYS 1006.3.3)";
}
