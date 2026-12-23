using Benson.Core.Models;
using Benson.Core.Abstractions;

namespace Benson.Core.Brain;

public enum CompletionCheckSetting
{
    Off,
    Local,
    Model
}

public enum CompletionCheckModeKind
{
    None,
    Local,
    Model
}

public sealed record CompletionCheckMode(CompletionCheckModeKind Kind, string? ExpectedText = null)
{
    public static readonly CompletionCheckMode None = new(CompletionCheckModeKind.None);
    public static readonly CompletionCheckMode Model = new(CompletionCheckModeKind.Model);
    public static CompletionCheckMode Local(string expected) => new(CompletionCheckModeKind.Local, expected);
}

/// <summary>
/// Single post-done verification policy: "Done" is shown immediately, then one settled look at the screen
/// decides whether to speak up (a free local text match when the model named expected visible text,
/// or an opt-in single model call with a fresh screenshot and goal).
/// </summary>
public static class CompletionCheck
{
    /// <summary>What Retry sends. Session history tells the model what was attempted.</summary>
    public const string RetryCommand = "Check whether the last task actually finished, and finish it if it did not.";

    public const int LocalTimeoutMs = 2500;

    public static CompletionCheckSetting ParseSetting(string? raw) =>
        (raw ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "off" or "none" or "false" or "disabled" => CompletionCheckSetting.Off,
            "model" or "vision" or "llm" => CompletionCheckSetting.Model,
            _ => CompletionCheckSetting.Local
        };

    public static string ToWireValue(CompletionCheckSetting setting) => setting switch
    {
        CompletionCheckSetting.Off => "off",
        CompletionCheckSetting.Model => "model",
        _ => "local"
    };

    /// <summary>
    /// Only tasks that changed something are checked. A local match is preferred because it is free;
    /// the model check runs only when enabled and the model gave nothing to look for.
    /// </summary>
    public static CompletionCheckMode SelectMode(
        bool planDone,
        string? expect,
        bool taskChangedSomething,
        bool localEnabled,
        bool modelEnabled)
    {
        if (!planDone || !taskChangedSomething)
            return CompletionCheckMode.None;

        var expected = (expect ?? string.Empty).Trim();
        if (localEnabled && expected.Length > 0)
            return CompletionCheckMode.Local(expected);
        if (modelEnabled)
            return CompletionCheckMode.Model;
        return CompletionCheckMode.None;
    }

    public static CompletionCheckMode SelectMode(
        bool planDone,
        string? expect,
        bool taskChangedSomething,
        CompletionCheckSetting setting) => setting switch
    {
        CompletionCheckSetting.Off => CompletionCheckMode.None,
        CompletionCheckSetting.Local => SelectMode(planDone, expect, taskChangedSomething, localEnabled: true, modelEnabled: false),
        CompletionCheckSetting.Model => SelectMode(planDone, expect, taskChangedSomething, localEnabled: true, modelEnabled: true),
        _ => CompletionCheckMode.None
    };

    /// <summary>
    /// Text to look for, most specific first. On-screen text is matched within one line, so a long expectation
    /// is also tried by its opening four words.
    /// </summary>
    public static List<string> SearchTerms(string? expected)
    {
        if (string.IsNullOrWhiteSpace(expected))
            return [];

        var flat = expected.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (flat.Length == 0)
            return [];

        var terms = new List<string>(2);
        var full = string.Join(" ", flat);
        if (full.Length <= 60)
            terms.Add(full);
        if (flat.Length > 4)
            terms.Add(string.Join(" ", flat.Take(4)));
        if (terms.Count == 0)
            terms.Add(full.Length <= 60 ? full : full[..60]);
        return terms;
    }

    /// <summary>
    /// The model may finish in the same answer as its last steps. Benson then looks for the promised text itself,
    /// which replaces the extra model turn that only confirmed the result.
    /// </summary>
    public static bool CanProveLocally(ModelPlanResponse plan, bool anyFailed, CompletionCheckSetting setting) =>
        plan.Done && !anyFailed && plan.Actions.Count > 0 &&
        setting != CompletionCheckSetting.Off && !string.IsNullOrWhiteSpace(plan.Expect);

    /// <summary>Text that was on screen before the steps ran proves nothing about them.</summary>
    public static bool WasAlreadyVisible(string? expected, AccessibilitySnapshot before, IReadOnlyList<OcrTextTarget> ocrBefore)
    {
        var terms = SearchTerms(expected);
        bool Has(string? text) => !string.IsNullOrEmpty(text) && terms.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));
        return Has(before.WindowTitle) || before.Nodes.Any(n => Has(n.Title) || Has(n.Value)) || ocrBefore.Any(o => Has(o.Text));
    }

    public static string NotSeenNote(string? expected) =>
        $"HINT: You set done, but \"{(expected ?? string.Empty).Trim()}\" did not appear on screen. Look at the screenshot: finish what is missing, or set done with an `expect` that is really visible.";

    public static string UnconfirmedReply(string? expected)
    {
        var trimmed = (expected ?? string.Empty).Trim();
        var shown = trimmed.Length <= 60 ? trimmed : trimmed[..60];
        return $"I could not confirm that worked: I do not see \"{shown}\" on screen. Check it, or have me retry.";
    }

    /// <summary>
    /// One-off user message for the model check. Never added to session history.
    /// </summary>
    public static string ModelCheckPrompt(string? goal)
    {
        var parts = (goal ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var flatGoal = string.Join(" ; ", parts).Trim();
        var capped = flatGoal.Length <= 480 ? flatGoal : flatGoal[..480];
        return $"""
            COMPLETION CHECK (do not act, send no actions).
            USER GOAL: {capped}
            Benson just reported this goal as done. Look at the attached screenshot.
            If the goal is visibly met, reply with done:true and an empty `say`.
            If it is not, reply with done:true and one short sentence in `say` that names what is missing.
            """;
    }

    /// <summary>
    /// Reads the model's answer to <see cref="ModelCheckPrompt"/>: an empty <c>say</c> means the goal looks met.
    /// </summary>
    public static (bool Confirmed, string Missing) ModelVerdict(ModelPlanResponse plan)
    {
        var said = (plan?.Say ?? string.Empty).Trim();
        return (said.Length == 0, said);
    }

    public static string ModelUnconfirmedReply(string? missing)
    {
        var trimmed = (missing ?? string.Empty).Trim();
        var shown = trimmed.Length <= 160 ? trimmed : trimmed[..160];
        return $"That may not have finished: {shown}";
    }
}
