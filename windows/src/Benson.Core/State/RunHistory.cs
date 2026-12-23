using System.Globalization;
using Benson.Core.Brain;
using Benson.Core.Models;

namespace Benson.Core.State;

/// <summary>
/// Permanent one-line-per-command history (events.log only keeps the last 80 lines). Holds timing, cost and outcome;
/// never the command text.
/// </summary>
public static class RunHistory
{
    public const string FileName = "runs.csv";
    private const string Header = "time,path,outcome,seconds,turns,actions,usd,model";
    private static readonly object IoLock = new();

    public static string LogLine(TaskRunSummary run, TimeSpan elapsed, double usd) => string.Create(
        CultureInfo.InvariantCulture,
        $"Run ({PathLabel(run)}, {run.Outcome}): {elapsed.TotalSeconds:F1}s, {run.Turns} turns, {run.Actions} actions, ~${usd:F4} - {run.Command}");

    public static string CsvLine(DateTimeOffset at, TaskRunSummary run, TimeSpan elapsed, double usd, string? model = null) => string.Create(
        CultureInfo.InvariantCulture,
        $"{at:yyyy-MM-ddTHH:mm:sszzz},{PathLabel(run)},{run.Outcome},{elapsed.TotalSeconds:F2},{run.Turns},{run.Actions},{usd:F6},{(model ?? string.Empty).Replace(',', ' ')}");

    /// <summary>Best effort: a locked or unwritable file never breaks a command.</summary>
    public static void Append(string path, DateTimeOffset at, TaskRunSummary run, TimeSpan elapsed, double usd, string? model = null)
    {
        lock (IoLock)
        {
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var prefix = File.Exists(path) ? string.Empty : Header + Environment.NewLine;
                File.AppendAllText(path, prefix + CsvLine(at, run, elapsed, usd, model) + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>One line per model step for the test log. Typed text is left out; only its length is kept.</summary>
    public static string TurnLine(int turn, LLMResponseResult result, ReasoningEffortLevel effort, SizeD? image)
    {
        var usage = result.Usage;
        string shot = image is { } size ? $"{size.Width:F0}x{size.Height:F0}" : "none";
        string steps = string.Join("; ", result.Plan.Actions.Select(StepLabel));
        return string.Create(CultureInfo.InvariantCulture,
            $"Turn {turn} [{result.ModelUsed}, effort {effort}]: {result.LatencyMs} ms, tokens in {usage.InputTokens} cached {usage.CachedReadTokens} out {usage.OutputTokens}, ${usage.EstimatedUsd:F6}, image {shot}, done {result.Plan.Done}, steps: {(steps.Length > 0 ? steps : "none")}{(string.IsNullOrWhiteSpace(result.Plan.Expect) ? "" : $", expect \"{result.Plan.Expect.ReplaceLineEndings(" ")}\"")}");
    }

    private static string StepLabel(ActionStep step)
    {
        string? target = step.Target ?? step.TargetText ?? step.Url ?? step.Query ?? step.Key;
        if (target is null && step.X is { } x && step.Y is { } y)
            target = string.Create(CultureInfo.InvariantCulture, $"{x:F0},{y:F0}");
        if (target is null && step.Text is { } text)
            target = $"{text.Length} chars";
        return string.IsNullOrEmpty(target) ? step.Op : $"{step.Op} {target.ReplaceLineEndings(" ")}";
    }

    private static string PathLabel(TaskRunSummary run) => run.HandledLocally ? "local" : "model";
}
