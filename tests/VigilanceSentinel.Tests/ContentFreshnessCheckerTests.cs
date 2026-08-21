using System.Text.Json;
using VigilanceSentinel.Models;
using VigilanceSentinel.Services;

namespace VigilanceSentinel.Tests;

public class ContentFreshnessCheckerTests
{
    private const string ChicagoId = "America/Chicago";

    private static ContentFreshnessConfig Config(string cutoff = "11:00", string tz = ChicagoId) => new()
    {
        Enabled = true,
        Url = "https://example.com/wp-json/wp/v2/posts",
        TimeZone = tz,
        ExpectPostByLocalTime = cutoff,
        TimeoutSeconds = 30
    };

    private static string PostsJson(string dateGmt, long id = 4913, string title = "A Post")
        => $"[{{\"id\":{id},\"date_gmt\":{JsonSerializer.Serialize(dateGmt)},\"title\":{{\"rendered\":{JsonSerializer.Serialize(title)}}}}}]";

    /* ---------- response parsing ---------- */

    [Fact]
    public void TryReadNewestPost_ReadsDateIdAndTitle()
    {
        var ok = ContentFreshnessChecker.TryReadNewestPost(
            PostsJson("2026-08-21T14:28:29"), out var published, out var title, out var id, out var error);

        Assert.True(ok, error);
        Assert.Equal(new DateTime(2026, 8, 21, 14, 28, 29, DateTimeKind.Utc), published);
        Assert.Equal(DateTimeKind.Utc, published.Kind);
        Assert.Equal("A Post", title);
        Assert.Equal(4913, id);
    }

    [Fact]
    public void TryReadNewestPost_TreatsUndesignatedDateAsUtcNotLocal()
    {
        /* WordPress emits date_gmt with no trailing Z.  Parsed as local time
           this would shift by the monitor machine's offset and could move the
           post across a day boundary. */
        ContentFreshnessChecker.TryReadNewestPost(
            PostsJson("2026-08-21T00:30:00"), out var published, out _, out _, out _);

        Assert.Equal(new DateTime(2026, 8, 21, 0, 30, 0, DateTimeKind.Utc), published);
    }

    [Fact]
    public void TryReadNewestPost_AcceptsPlainStringTitle()
    {
        var json = "[{\"id\":1,\"date_gmt\":\"2026-08-21T14:00:00\",\"title\":\"Plain\"}]";
        var ok = ContentFreshnessChecker.TryReadNewestPost(json, out _, out var title, out _, out _);

        Assert.True(ok);
        Assert.Equal("Plain", title);
    }

    [Theory]
    [InlineData("[]", "no published posts")]
    [InlineData("{\"id\":1}", "expected a JSON array")]
    [InlineData("[{\"id\":1}]", "no date_gmt")]
    [InlineData("[{\"id\":1,\"date_gmt\":\"not-a-date\"}]", "could not parse")]
    [InlineData("not json at all", "invalid JSON")]
    public void TryReadNewestPost_ReportsUnusableResponses(string json, string expectedFragment)
    {
        var ok = ContentFreshnessChecker.TryReadNewestPost(json, out _, out _, out _, out var error);

        Assert.False(ok);
        Assert.Contains(expectedFragment, error, StringComparison.OrdinalIgnoreCase);
    }

    /* ---------- time zone resolution ---------- */

    [Fact]
    public void TryResolveTimeZone_AcceptsIanaIdentifier()
    {
        var ok = ContentFreshnessChecker.TryResolveTimeZone(ChicagoId, out var tz, out var error);

        Assert.True(ok, error);
        Assert.NotNull(tz);
    }

    [Fact]
    public void TryResolveTimeZone_EmptyMeansUtc()
    {
        var ok = ContentFreshnessChecker.TryResolveTimeZone("", out var tz, out _);

        Assert.True(ok);
        Assert.Equal(TimeZoneInfo.Utc, tz);
    }

    [Fact]
    public void TryResolveTimeZone_ReportsUnknownIdentifier()
    {
        var ok = ContentFreshnessChecker.TryResolveTimeZone("Mars/Olympus_Mons", out _, out var error);

        Assert.False(ok);
        Assert.Contains("unknown timeZone", error);
    }

    /* ---------- cutoff and day boundary ----------

       Chicago is UTC-5 in August (CDT).  14:00 UTC is 09:00 local, 16:00 UTC is
       11:00 local, and 04:00 UTC is 23:00 local the previous day. */

    [Fact]
    public async Task Passes_WhenTodaysPostIsAlreadyOut()
    {
        var checker = new ContentFreshnessChecker(new HttpClient(
            new StubHandler(PostsJson("2026-08-21T14:28:29"))));

        /* 12:00 local, post went out 09:28 local the same day */
        var result = await checker.CheckAsync("s", Config(), new DateTime(2026, 8, 21, 17, 0, 0, DateTimeKind.Utc));

        Assert.True(result.Success);
        Assert.Contains("today's post is out", result.Message);
    }

    [Fact]
    public async Task Passes_BeforeCutoffEvenWhenNothingPublishedToday()
    {
        var checker = new ContentFreshnessChecker(new HttpClient(
            new StubHandler(PostsJson("2026-08-20T14:17:00"))));

        /* 10:00 local on the 21st, newest post is from the 20th, cutoff 11:00 */
        var result = await checker.CheckAsync("s", Config(), new DateTime(2026, 8, 21, 15, 0, 0, DateTimeKind.Utc));

        Assert.True(result.Success);
        Assert.Contains("due by 11:00", result.Message);
    }

    [Fact]
    public async Task Fails_AfterCutoffWhenNothingPublishedToday()
    {
        var checker = new ContentFreshnessChecker(new HttpClient(
            new StubHandler(PostsJson("2026-08-20T14:17:00"))));

        /* 11:01 local on the 21st, newest post is from the 20th */
        var result = await checker.CheckAsync("s", Config(), new DateTime(2026, 8, 21, 16, 1, 0, DateTimeKind.Utc));

        Assert.False(result.Success);
        Assert.Contains("no post published today", result.Message);
        Assert.Contains("1 day ago", result.Message);
    }

    [Fact]
    public async Task Fails_ExactlyAtCutoff()
    {
        var checker = new ContentFreshnessChecker(new HttpClient(
            new StubHandler(PostsJson("2026-08-20T14:17:00"))));

        /* 11:00:00 local exactly.  The cutoff is inclusive: at 11:00 the post
           is late, not still pending. */
        var result = await checker.CheckAsync("s", Config(), new DateTime(2026, 8, 21, 16, 0, 0, DateTimeKind.Utc));

        Assert.False(result.Success);
    }

    [Fact]
    public async Task PluralisesMultiDayGap()
    {
        var checker = new ContentFreshnessChecker(new HttpClient(
            new StubHandler(PostsJson("2026-08-18T14:17:00"))));

        var result = await checker.CheckAsync("s", Config(), new DateTime(2026, 8, 21, 16, 1, 0, DateTimeKind.Utc));

        Assert.False(result.Success);
        Assert.Contains("3 days ago", result.Message);
    }

    [Fact]
    public async Task UsesSiteTimeZoneForTheDayBoundary()
    {
        /* 03:00 UTC on the 21st is 22:00 on the 20th in Chicago.  Judged in UTC
           this post looks like "today"; judged in Chicago it is yesterday's, and
           Chicago is what the publishing schedule uses. */
        var checker = new ContentFreshnessChecker(new HttpClient(
            new StubHandler(PostsJson("2026-08-21T03:00:00"))));

        var result = await checker.CheckAsync("s", Config(), new DateTime(2026, 8, 21, 16, 1, 0, DateTimeKind.Utc));

        Assert.False(result.Success);
        Assert.Contains("no post published today", result.Message);
    }

    /* ---------- configuration and transport ---------- */

    [Fact]
    public async Task Passes_WhenDisabled()
    {
        var config = Config();
        config.Enabled = false;
        var checker = new ContentFreshnessChecker(new HttpClient(new StubHandler("[]")));

        var result = await checker.CheckAsync("s", config, DateTime.UtcNow);

        Assert.True(result.Success);
        Assert.Contains("disabled", result.Message);
    }

    [Fact]
    public async Task Passes_WhenNoUrlConfigured()
    {
        var config = Config();
        config.Url = "";
        var checker = new ContentFreshnessChecker(new HttpClient(new StubHandler("[]")));

        var result = await checker.CheckAsync("s", config, DateTime.UtcNow);

        Assert.True(result.Success);
        Assert.Contains("no url configured", result.Message);
    }

    [Fact]
    public async Task Fails_OnUnreadableCutoff()
    {
        var checker = new ContentFreshnessChecker(new HttpClient(new StubHandler("[]")));

        var result = await checker.CheckAsync("s", Config(cutoff: "elevenish"), DateTime.UtcNow);

        Assert.False(result.Success);
        Assert.Contains("expectPostByLocalTime", result.Message);
    }

    [Fact]
    public async Task Fails_OnHttpError()
    {
        var checker = new ContentFreshnessChecker(new HttpClient(
            new StubHandler("", System.Net.HttpStatusCode.ServiceUnavailable)));

        var result = await checker.CheckAsync("s", Config(), new DateTime(2026, 8, 21, 16, 1, 0, DateTimeKind.Utc));

        Assert.False(result.Success);
        Assert.Contains("HTTP 503", result.Message);
    }

    [Fact]
    public async Task ReportsCheckTypeDailyPost()
    {
        var checker = new ContentFreshnessChecker(new HttpClient(
            new StubHandler(PostsJson("2026-08-21T14:28:29"))));

        var result = await checker.CheckAsync("my-site", Config(), new DateTime(2026, 8, 21, 17, 0, 0, DateTimeKind.Utc));

        Assert.Equal("daily_post", result.CheckType);
        Assert.Equal("my-site", result.SiteName);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly string _body;
        private readonly System.Net.HttpStatusCode _status;

        public StubHandler(string body, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK)
        {
            _body = body;
            _status = status;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body)
            });
        }
    }
}
