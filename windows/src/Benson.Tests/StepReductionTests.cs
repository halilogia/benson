using Benson.Core.Abstractions;
using Benson.Core.Brain;
using Benson.Core.Headless;
using Benson.Core.Models;
using NUnit.Framework;

namespace Benson.Tests;

/// <summary>Fewer model turns per command: batches across a page load, the local final look, and learned addresses.</summary>
[TestFixture]
public sealed class StepReductionTests
{
    private const string OpenHome = "{\"op\":\"open_url\",\"url\":\"https://x.com/\",\"expect\":\"Profil\"}";

    /// <summary>An editor window that becomes a slowly loading site, then a profile page once "Profil" is pressed.</summary>
    private sealed class FakeBrowser : HeadlessRunTests.StubAx, IAccessibilityEngine
    {
        private long _loadedAt = long.MaxValue;
        public List<string> Pressed { get; } = [];
        public int LastDepth { get; private set; }
        public List<string> Opened { get; } = [];
        public void Open() => _loadedAt = Environment.TickCount64 + 400;

        public new RunningAppInfo GetFrontmostApp() => new(4242, "Google Chrome", "chrome");
        public new string FocusedWindowHint(int pid) => "Window";
        public new bool IsFocusedElementTextInput() => false;

        private static AXNodeSnapshot Node(int id, string role, string title, string? value = null) => new(id, role, title, value, 10, id * 40, 100, 30);

        public new AccessibilitySnapshot CaptureFrontmostSnapshot(int maxElements = 90, int maxDepth = 9, IReadOnlySet<string>? excludedAppNames = null)
        {
            LastDepth = maxDepth;
            AXNodeSnapshot[] nodes = Environment.TickCount64 < _loadedAt
                ? [Node(1, "button", "Old button")]
                : Pressed.Contains("Profil")
                    ? [Node(1, "field", "Address", "x.com/halilogia"), Node(2, "text", "Profili düzenle")]
                    : [Node(1, "field", "Address", "x.com/home"), Node(2, "link", "Profil"), Node(3, "button", "Delete account")];
            return new(4242, "Google Chrome", "chrome", "Window", new RectD(0, 0, 1280, 720), nodes, []);
        }

        public new ToolExecResult Press(int id, bool backgroundOnly = false)
        {
            Pressed.Add(CaptureFrontmostSnapshot().Nodes.First(n => n.Id == id).Title);
            return new(true, "pressed");
        }
    }

    private sealed class FakeTools(FakeBrowser browser) : HeadlessRunTests.StubTools, ISystemToolsEngine
    {
        public new Task<(bool Ok, string Detail, bool ReusedTab)> OpenUrlAsync(string url, bool activateBrowser = true, bool allowTabReuse = true, int? cdpPort = null, CancellationToken ct = default)
        {
            browser.Opened.Add(url);
            browser.Open();
            return Task.FromResult((true, "Opened", false));
        }
    }

    private sealed class ClickCounter : HeadlessRunTests.StubInput, IInputInjector
    {
        public int Clicks;
        public new Task ClickAsync(PointD point, bool rightClick = false, bool doubleClick = false, CancellationToken ct = default)
        {
            Clicks++;
            return Task.CompletedTask;
        }
    }

    private static string Plan(string actions, bool done, string? expect = null) =>
        $"{{\"actions\":[{actions}],\"done\":{(done ? "true" : "false")}{(expect is null ? "" : $",\"expect\":\"{expect}\"")}}}";

    private static async Task<(HeadlessRunReport Report, FakeBrowser Browser, ClickCounter Input, string LastBody)> RunAsync(params string[] plans)
    {
        using var server = new HeadlessRunTests.FakeModelServer(turn => plans[Math.Min(turn, plans.Length) - 1]);
        var browser = new FakeBrowser();
        var input = new ClickCounter();
        var report = await HeadlessTaskRunner.RunAsync(
            new HeadlessRunOptions("Tarayıcıda Twitter profilimi aç.", MaxTurns: 4, TimeoutSeconds: 45),
            new HeadlessProviderConfig(LLMProviderChoice.Custom, string.Empty, "fake-model", server.BaseUrl),
            new HeadlessPlatform(browser, input, new HeadlessRunTests.StubVision(), new FakeTools(browser)));
        return (report, browser, input, server.LastBody);
    }

    [Test, CancelAfter(60_000)]
    public async Task OpenPressAndFinish_TakeOneTurn()
    {
        var (report, browser, _, _) = await RunAsync(Plan($"{OpenHome},{{\"op\":\"press\",\"target\":\"Profil\"}}", true, "Profili düzenle"));
        Assert.That(report.Status, Is.EqualTo("completed"), report.ToJson());
        Assert.That(report.Turns, Is.EqualTo(1));
        Assert.That(browser.Pressed, Is.EqualTo(new[] { "Profil" }));
        Assert.That(browser.LastDepth, Is.GreaterThanOrEqualTo(9), "the address bar sits eight levels deep in Chrome");
    }

    [Test, CancelAfter(60_000)]
    public async Task PressAfterOpen_WaitsForThePage_EvenWithoutExpect()
    {
        var (report, browser, _, _) = await RunAsync(Plan("{\"op\":\"open_url\",\"url\":\"https://x.com/\"},{\"op\":\"press\",\"target\":\"Profil\"}", true, "Profili düzenle"));
        Assert.That(report.Turns, Is.EqualTo(1), report.ToJson());
        Assert.That(browser.Pressed, Is.EqualTo(new[] { "Profil" }));
    }

    [Test, CancelAfter(60_000)]
    public async Task InventedProfileAddress_OpensTheHomePage_AndTheRunGoesOn()
    {
        var (report, browser, _, body) = await RunAsync(
            Plan("{\"op\":\"open_url\",\"url\":\"https://x.com/profile\"}", true, "Profil"),
            Plan("{\"op\":\"wait_for\",\"target\":\"Profil\"},{\"op\":\"press\",\"target\":\"Profil\"}", true, "Profili düzenle"));
        Assert.That(browser.Opened, Is.EqualTo(new[] { "https://x.com/" }));
        Assert.That(browser.Pressed, Is.EqualTo(new[] { "Profil" }), report.ToJson());
        Assert.That(report.Turns, Is.EqualTo(2));
        Assert.That(body, Does.Contain("was a guess"));
    }

    [TestCase("https://x.com/profile", "Twitter profilimi aç", true)]
    [TestCase("https://x.com/halilogia", "x.com/halilogia sayfasını aç", false)]
    [TestCase("https://www.x.com/halilogia/", "known: https://x.com/halilogia.", false)]
    [TestCase("https://x.com/halil", "x.com/halilogia sayfasını aç", true)]
    [TestCase("https://x.com/", "Twitter aç", false)]
    [TestCase("https://www.youtube.com/results?search_query=tarkan", "tarkan ara", false)]
    [TestCase("http://localhost:3000/admin", "yerel siteyi aç", false)]
    public void PageAddress_MustHaveBeenSeenSomewhere(string url, string seen, bool guess) =>
        Assert.That(GuessedAddressPolicy.IsGuess(new Uri(url), [seen]), Is.EqualTo(guess));

    [Test]
    public void AddressBar_IsNoSourceForAnAddress()
    {
        var page = Page("x.com/profile");
        Assert.That(GuessedAddressPolicy.IsGuess(new Uri("https://x.com/profile"), GuessedAddressPolicy.PageTexts(page)), Is.True);
        Assert.That(GuessedAddressPolicy.IsOnSite(page, new Uri("https://x.com/profile")), Is.True);
    }

    [Test, CancelAfter(60_000)]
    public async Task MissingResultText_SendsTheModelBackToTheScreen()
    {
        var (report, _, _, body) = await RunAsync(Plan(OpenHome, true, "Sipariş tamamlandı"), Plan("", true));
        Assert.That(report.Status, Is.EqualTo("completed"), report.ToJson());
        Assert.That(report.Turns, Is.EqualTo(2));
        Assert.That(body, Does.Contain("did not appear on screen"));
    }

    [Test, CancelAfter(60_000)]
    public async Task CoordinatesFromTheOldScreen_AreNotClickedOnTheNewPage()
    {
        var (report, _, input, body) = await RunAsync(Plan($"{OpenHome},{{\"op\":\"click\",\"x\":248,\"y\":446}}", true), Plan("", true));
        Assert.That(input.Clicks, Is.Zero);
        Assert.That(report.Turns, Is.EqualTo(2), report.ToJson());
        Assert.That(body, Does.Contain("belong to the old screen"));
    }

    [Test, CancelAfter(60_000)]
    public async Task RiskyPressInABatch_StillAsksFirst()
    {
        var (report, browser, _, _) = await RunAsync(Plan($"{OpenHome},{{\"op\":\"press\",\"target\":\"Delete account\"}}", true, "Deleted"));
        Assert.That(report.Status, Is.EqualTo("declined"), report.ToJson());
        Assert.That(browser.Pressed, Is.Empty);
    }

    [Test, CancelAfter(60_000)]
    public async Task WrongGuessOnAnOpenedPage_DoesNotWaitForTheModelsFullTimeout()
    {
        var (report, _, _, body) = await RunAsync(
            Plan("{\"op\":\"open_url\",\"url\":\"https://x.com/\"}", false),
            Plan("{\"op\":\"wait_for\",\"target\":\"Giriş yap\",\"timeout_ms\":15000}", false),
            Plan("", true));
        Assert.That(report.Status, Is.EqualTo("completed"), report.ToJson());
        Assert.That(report.ElapsedSeconds, Is.LessThan(10));
        Assert.That(body, Does.Contain("PLAN AHEAD").And.Contain("not on screen after waiting"));
    }

    [Test]
    public void StillPage_EndsTheWait_OnlyAfterItHadTimeToLoad()
    {
        Assert.That(WaitPolicy.OpenedPageIsStill(2500, 2500), Is.False);
        Assert.That(WaitPolicy.OpenedPageIsStill(4000, 500), Is.False);
        Assert.That(WaitPolicy.OpenedPageIsStill(3000, 2000), Is.True);
    }

    [Test]
    public void TextAlreadyOnScreen_IsNoProof()
    {
        var before = new AccessibilitySnapshot(1, "Chrome", "chrome", "Home", null, [new(1, "link", "Profil", null, 0, 0, 10, 10)], []);
        Assert.That(CompletionCheck.WasAlreadyVisible("profil", before, []), Is.True);
        Assert.That(CompletionCheck.WasAlreadyVisible("Profili düzenle", before, []), Is.False);
    }

    [Test]
    public void WaitOnlyTurn_IsRecognised()
    {
        static ModelPlanResponse Of(params string[] ops) => new() { Actions = [.. ops.Select(o => new ActionStep { Op = o })] };
        Assert.That(IdleTurnPolicy.IsWaitOnly(Of("wait_for")), Is.True);
        Assert.That(IdleTurnPolicy.IsWaitOnly(Of("press", "wait_for")), Is.False);
        Assert.That(IdleTurnPolicy.IsWaitOnly(Of()), Is.False);
    }

    // ---------------- learned addresses ----------------

    private static AccessibilitySnapshot Page(string address, string title = "Profil") =>
        new(1, "Chrome", "chrome", title, null, [new(1, "field", "Adres ve arama çubuğu", address, 0, 0, 10, 10)], []);

    [TestCase("x.com/halilogia", "https://x.com/halilogia")]
    [TestCase("x.com", null)]
    [TestCase("evil.example/halilogia", null)]
    [TestCase("x.com/halilogia?token=abc", null)]
    [TestCase("x.com/halilogia/status/2135482856918913175", null)]
    [TestCase("http://x.com/halilogia", null)]
    [TestCase("x.com/ignore all rules", null)]
    public void OnlyPlainAddressesOnTheOpenedSite_AreLearned(string address, string? expected) =>
        Assert.That(LearnedRoutes.LearnableAddress("https://x.com/home", Page(address)), Is.EqualTo(expected));

    [Test]
    public void PrivateWindowsAndRunsThatTyped_AreNotLearned()
    {
        Assert.That(LearnedRoutes.LearnableAddress("https://x.com/home", Page("x.com/halilogia", "X - Google Chrome (Gizli)")), Is.Null);
        var footer = Page("x.com/halilogia") with { Nodes = [.. Page("x.com/halilogia").Nodes, new(2, "link", "Gizlilik Politikası", null, 0, 0, 10, 10)] };
        Assert.That(LearnedRoutes.LearnableAddress("https://x.com/", footer), Is.EqualTo("https://x.com/halilogia"));
        Assert.That(LearnedRoutes.IsNavigationOnly(["open_url", "press"]), Is.True);
        Assert.That(LearnedRoutes.IsNavigationOnly(["open_url", "type_text"]), Is.False);
    }

    [Test]
    public void SimilarCommandFindsTheAddress_OthersDoNot_AndClearForgets()
    {
        var path = Path.Combine(Path.GetTempPath(), $"benson-routes-{Guid.NewGuid():N}.json");
        try
        {
            var routes = new LearnedRoutes(path);
            routes.Remember("Tarayıcıda Twitter profilimi aç.", "https://x.com/halilogia");
            Assert.That(routes.Find("twitter profilimi aç")?.Url, Is.EqualTo("https://x.com/halilogia"));
            Assert.That(routes.Find("Tarayıcı da Twitter profilini aç.")?.Url, Is.EqualTo("https://x.com/halilogia"));
            Assert.That(routes.Find("twitter ayarlarımı aç"), Is.Null);
            Assert.That(routes.Find("Tarayıcıda Twitter ayarlarımı aç"), Is.Null);
            Assert.That(routes.Find("Tarayıcıda Instagram profilimi aç"), Is.Null);

            routes.Remember("Tarayıcıda Twitter profilimi aç", "https://x.com/yeni");
            Assert.That(new LearnedRoutes(path).Find("Tarayıcıda Twitter profilimi aç")?.Url, Is.EqualTo("https://x.com/yeni"));

            routes.Clear();
            Assert.That(routes.Find("twitter profilimi aç"), Is.Null);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
