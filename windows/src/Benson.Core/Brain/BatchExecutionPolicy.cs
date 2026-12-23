using Benson.Core.Models;

namespace Benson.Core.Brain;

/// <summary>
/// Pure rules for running one <c>execute_batch</c> in order:
/// - Every step result is prefixed <c>OK</c> or <c>ERR</c> so the model can tell outcomes apart at a glance.
/// - A batch stops at the first failed or skipped step. Remaining steps are reported as not executed so a
///   failed click can never be followed by typing and Return into whatever happens to have focus.
/// - Key presses are not sent right after a click that changed nothing on screen unless a text input holds focus.
/// </summary>
public static class BatchExecutionPolicy
{
    /// <summary>
    /// Ops that send keystrokes to whatever currently has keyboard focus.
    /// </summary>
    public static readonly HashSet<string> KeyPressOps = new(StringComparer.Ordinal)
    {
        "key",
        "hotkey"
    };

    public const string NotExecutedReason = "not executed: an earlier step in this batch failed";

    public const string UnchangedClickBeforeKeysNote =
        "ERR click: changed nothing on screen, so the following keys were not sent. If the target was already focused or selected, send the keys without clicking again; otherwise re-check the target.";

    /// <summary>
    /// Repeated beside every command because small models follow an example next to the request far better than a system rule.
    /// </summary>
    public static string PlanAheadNote(int turn) => turn == 1
        ? "PLAN AHEAD: answer with every step up to the end of the request, not only the next one. Example for \"open my account page on example.com\": actions = [open_url https://example.com with expect \"Account\", press target \"Account\"], done = true, expect = text only the account page shows. Use names in the language of the user's screen. Never invent the address of a page: open the site's home page and press the link."
        : "PLAN AHEAD: if these steps finish the request, set done = true with expect in this same answer. Never answer with only a wait.";

    public const string BlindPointNote =
        "not executed: this batch opened a page or app after the screenshot, so these coordinates belong to the old screen. Use `press` with the visible name, or look at the new screen first.";

    /// <summary>A coordinate chosen from the screenshot means nothing once an earlier step of the same batch replaced the screen.</summary>
    public static bool IsBlindPoint(ActionStep step, bool openedSomethingInBatch) =>
        openedSomethingInBatch && step.X.HasValue && step.Y.HasValue &&
        (step.Op is "click" or "double_click" or "right_click" or "hover" or "drag");

    public static string ResultLine(string op, string detail, bool failed) =>
        $"{(failed ? "ERR" : "OK")} {op}: {detail}";

    /// <summary>
    /// One line per step that was planned but never ran because the batch stopped early.
    /// </summary>
    public static List<string> NotExecutedLines(IReadOnlyList<ActionStep> actions)
    {
        if (actions is null || actions.Count == 0)
            return [];

        var lines = new List<string>(actions.Count);
        foreach (var action in actions)
            lines.Add($"ERR {action.Op}: {NotExecutedReason}");
        return lines;
    }

    /// <summary>
    /// True when <paramref name="nextOp"/> would press keys right after a click that left the pixels around it
    /// unchanged and no text input took focus. The click most likely missed, so the keys would land elsewhere.
    /// </summary>
    public static bool ShouldStopBeforeKeys(
        bool previousClickUnchanged,
        string nextOp,
        bool focusIsTextInput) =>
        previousClickUnchanged && KeyPressOps.Contains(nextOp) && !focusIsTextInput;
}
