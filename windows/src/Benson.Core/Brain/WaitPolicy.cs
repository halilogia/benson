namespace Benson.Core.Brain;

/// <summary>
/// Bounds for <c>wait</c>/<c>wait_ms</c>, <c>wait_for</c>, and optional <c>expect</c> checks on any step.
/// </summary>
public static class WaitPolicy
{
    /// <summary>Single-turn <c>wait</c>/<c>wait_ms</c> cap (2000 ms) so models do not burn turn time sleeping.</summary>
    public const int MinWaitMs = 50;
    public const int DefaultWaitMs = 500;
    public const int MaxWaitMs = 2000;

    /// <summary>Bounds for local condition polling (<c>wait_for</c> and per-step <c>expect</c>).</summary>
    public const int DefaultWaitForTimeoutMs = 3000;
    public const int DefaultExpectTimeoutMs = 2500;
    /// <summary>A page or app needs longer to appear than a click needs to take effect.</summary>
    public const int DefaultOpenExpectTimeoutMs = 5000;
    public const int MinTimeoutMs = 200;
    public const int MaxTimeoutMs = 15000;
    public const int PollIntervalMs = 200;

    public static int ClampedWaitMs(int? requestedMs) =>
        Math.Clamp(requestedMs ?? DefaultWaitMs, MinWaitMs, MaxWaitMs);

    /// <summary>
    /// On a freshly opened page a text that is missing once the screen has stopped changing was usually a wrong guess.
    /// </summary>
    public const int OpenedPageMinWaitMs = 3000;
    public const int OpenedPageStillMs = 2000;

    public static bool OpenedPageIsStill(long waitedMs, long unchangedMs) =>
        waitedMs >= OpenedPageMinWaitMs && unchangedMs >= OpenedPageStillMs;

    public static int DefaultExpectTimeoutFor(string op) =>
        op is "open_url" or "open_app" ? DefaultOpenExpectTimeoutMs : DefaultExpectTimeoutMs;

    public static int ClampedTimeout(int? requestedMs, int defaultMs) =>
        Math.Clamp(requestedMs ?? defaultMs, MinTimeoutMs, MaxTimeoutMs);
}
