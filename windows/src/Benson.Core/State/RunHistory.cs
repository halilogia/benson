using System.Globalization;
using Benson.Core.Brain;

namespace Benson.Core.State;

/// <summary>
/// Permanent one-line-per-command history (events.log only keeps the last 80 lines). Holds timing, cost and outcome;
/// never the command text.
/// </summary>
public static class RunHistory
{
    public const string FileName = "runs.csv";
    private const string Header = "time,path,outcome,seconds,turns,actions,usd";
    private static readonly object IoLock = new();

    public static string LogLine(TaskRunSummary run, TimeSpan elapsed, double usd) => string.Create(
        CultureInfo.InvariantCulture,
        $"Run ({PathLabel(run)}, {run.Outcome}): {elapsed.TotalSeconds:F1}s, {run.Turns} turns, {run.Actions} actions, ~${usd:F4} - {run.Command}");

    public static string CsvLine(DateTimeOffset at, TaskRunSummary run, TimeSpan elapsed, double usd) => string.Create(
        CultureInfo.InvariantCulture,
        $"{at:yyyy-MM-ddTHH:mm:sszzz},{PathLabel(run)},{run.Outcome},{elapsed.TotalSeconds:F2},{run.Turns},{run.Actions},{usd:F6}");

    /// <summary>Best effort: a locked or unwritable file never breaks a command.</summary>
    public static void Append(string path, DateTimeOffset at, TaskRunSummary run, TimeSpan elapsed, double usd)
    {
        lock (IoLock)
        {
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var prefix = File.Exists(path) ? string.Empty : Header + Environment.NewLine;
                File.AppendAllText(path, prefix + CsvLine(at, run, elapsed, usd) + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static string PathLabel(TaskRunSummary run) => run.HandledLocally ? "local" : "model";
}
