using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using VigilanceSentinel.Models;

namespace VigilanceSentinel.Services;

/// <summary>
/// Checks that today's post actually went out.
///
/// Triggering wp-cron proves the endpoint responds; it does not prove anything
/// was published.  A scheduled post whose cron event has been lost stays in
/// "future" status indefinitely while wp-cron.php keeps returning HTTP 200, so
/// a site on a daily cadence can miss a day with every other check reporting
/// success.
///
/// The check is calendar-day based rather than a rolling age window.  Before
/// the configured cutoff it always passes, because the day's post is not due
/// yet.  From the cutoff onwards it fails until something has been published on
/// the current local date.  A rolling window would drift with the previous
/// day's publish time and could stay quiet through a whole missed morning.
///
/// It needs no credentials.  The WordPress REST API exposes published posts
/// anonymously and refuses anonymous requests for scheduled ones, so nothing
/// here can read the publishing calendar.
///
/// It reports the outcome rather than the cause, so it also catches an empty
/// queue, a post left as a draft, and a post that was deleted.  It cannot tell
/// those apart; all of them mean nothing went out, which is the condition worth
/// an alert.
/// </summary>
public sealed class ContentFreshnessChecker
{
    private readonly HttpClient _httpClient;

    public ContentFreshnessChecker(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<CheckResult> CheckAsync(string siteName, ContentFreshnessConfig config)
    {
        return await CheckAsync(siteName, config, DateTime.UtcNow);
    }

    /// <summary>
    /// Overload taking the current UTC time so day-boundary and cutoff
    /// behaviour can be tested without waiting for the clock.
    /// </summary>
    internal async Task<CheckResult> CheckAsync(string siteName, ContentFreshnessConfig config, DateTime nowUtc)
    {
        var result = new CheckResult
        {
            SiteName = siteName,
            CheckType = "daily_post"
        };

        if (!config.Enabled)
        {
            result.Success = true;
            result.Message = "daily post check disabled in config";
            return result;
        }

        if (string.IsNullOrWhiteSpace(config.Url))
        {
            result.Success = true;
            result.Message = "daily post check skipped: no url configured";
            return result;
        }

        if (!TryResolveTimeZone(config.TimeZone, out var timeZone, out var timeZoneError))
        {
            result.Success = false;
            result.Message = timeZoneError;
            return result;
        }

        if (!TimeOnly.TryParse(config.ExpectPostByLocalTime, CultureInfo.InvariantCulture, out var cutoff))
        {
            result.Success = false;
            result.Message =
                $"daily post check misconfigured: could not read expectPostByLocalTime '{config.ExpectPostByLocalTime}' (expected HH:mm)";
            return result;
        }

        var nowLocal = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, timeZone);
        var cutoffLocal = nowLocal.Date.Add(cutoff.ToTimeSpan());

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(config.TimeoutSeconds));

            var stopwatch = Stopwatch.StartNew();
            using var response = await _httpClient.GetAsync(config.Url, cts.Token);
            stopwatch.Stop();

            result.StatusCode = (int)response.StatusCode;
            result.ResponseTimeMs = stopwatch.ElapsedMilliseconds;

            if (!response.IsSuccessStatusCode)
            {
                result.Success = false;
                result.Message = $"daily post query returned HTTP {result.StatusCode}";
                return result;
            }

            var body = await response.Content.ReadAsStringAsync(cts.Token);

            if (!TryReadNewestPost(body, out var publishedUtc, out var title, out var postId, out var parseError))
            {
                result.Success = false;
                result.Message = $"daily post response could not be read: {parseError}";
                return result;
            }

            var publishedLocal = TimeZoneInfo.ConvertTimeFromUtc(publishedUtc, timeZone);
            var describedAs = Describe(publishedLocal, title, postId);

            if (publishedLocal.Date == nowLocal.Date)
            {
                result.Success = true;
                result.Message = $"today's post is out: {describedAs}";
                return result;
            }

            if (nowLocal < cutoffLocal)
            {
                var wait = cutoffLocal - nowLocal;
                result.Success = true;
                result.Message =
                    $"nothing published today yet, due by {cutoff:HH\\:mm} ({wait.TotalMinutes:F0} min away); newest is {describedAs}";
                return result;
            }

            var behind = (nowLocal.Date - publishedLocal.Date).Days;
            var dayWord = behind == 1 ? "day" : "days";

            result.Success = false;
            result.Message =
                $"no post published today, and it is past {cutoff:HH\\:mm}; "
                + $"newest is {describedAs}, {behind} {dayWord} ago";
        }
        catch (TaskCanceledException)
        {
            result.Success = false;
            result.Message = $"daily post query timed out after {config.TimeoutSeconds}s";
        }
        catch (HttpRequestException ex)
        {
            result.Success = false;
            result.Message = $"daily post query failed: {ex.Message}";
        }

        return result;
    }

    /// <summary>
    /// Resolves a time zone by identifier.  .NET accepts IANA identifiers such
    /// as "America/Chicago" on Windows as well as Linux, so one configuration
    /// value works on both.  An empty value means UTC.
    /// </summary>
    internal static bool TryResolveTimeZone(string id, out TimeZoneInfo timeZone, out string error)
    {
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(id))
        {
            timeZone = TimeZoneInfo.Utc;
            return true;
        }

        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            timeZone = TimeZoneInfo.Utc;
            error = $"daily post check misconfigured: unknown timeZone '{id}'";
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            timeZone = TimeZoneInfo.Utc;
            error = $"daily post check misconfigured: corrupt time zone data for '{id}'";
            return false;
        }
    }

    /// <summary>
    /// Reads the newest published post from a WordPress REST posts response.
    ///
    /// The response is expected to be an array ordered newest first, so the
    /// caller should request per_page=1.  Only the first element is read.
    ///
    /// "date_gmt" is used rather than "date" because WordPress emits both
    /// without a timezone designator; "date" is site-local and would be read as
    /// the monitoring machine's local time instead.
    /// </summary>
    internal static bool TryReadNewestPost(
        string json,
        out DateTime publishedUtc,
        out string? title,
        out long postId,
        out string error)
    {
        publishedUtc = default;
        title = null;
        postId = 0;
        error = string.Empty;

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            error = $"invalid JSON ({ex.Message})";
            return false;
        }

        using (document)
        {
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Array)
            {
                error = $"expected a JSON array of posts but received {root.ValueKind}";
                return false;
            }

            if (root.GetArrayLength() == 0)
            {
                error = "the site reports no published posts";
                return false;
            }

            var post = root[0];

            if (post.ValueKind != JsonValueKind.Object)
            {
                error = "the first array element is not a post object";
                return false;
            }

            if (!post.TryGetProperty("date_gmt", out var dateElement)
                || dateElement.ValueKind != JsonValueKind.String)
            {
                error = "the response has no date_gmt field; add date_gmt to the _fields parameter";
                return false;
            }

            var raw = dateElement.GetString();

            /* WordPress emits date_gmt without a designator, for example
               2026-08-21T14:28:29.  Parsing as UTC keeps the comparison correct
               wherever the monitor runs. */
            if (!DateTime.TryParse(
                    raw,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                    out publishedUtc))
            {
                error = $"could not parse date_gmt value '{raw}'";
                return false;
            }

            if (post.TryGetProperty("id", out var idElement)
                && idElement.ValueKind == JsonValueKind.Number
                && idElement.TryGetInt64(out var parsedId))
            {
                postId = parsedId;
            }

            if (post.TryGetProperty("title", out var titleElement))
            {
                if (titleElement.ValueKind == JsonValueKind.String)
                {
                    title = titleElement.GetString();
                }
                else if (titleElement.ValueKind == JsonValueKind.Object
                         && titleElement.TryGetProperty("rendered", out var rendered)
                         && rendered.ValueKind == JsonValueKind.String)
                {
                    title = rendered.GetString();
                }
            }

            return true;
        }
    }

    private static string Describe(DateTime publishedLocal, string? title, long postId)
    {
        var stamp = publishedLocal.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        if (string.IsNullOrWhiteSpace(title))
        {
            return postId > 0 ? $"post {postId} at {stamp}" : stamp;
        }

        var trimmed = title.Trim();
        if (trimmed.Length > 80)
        {
            trimmed = string.Concat(trimmed.AsSpan(0, 77), "...");
        }

        return postId > 0 ? $"post {postId} \"{trimmed}\" at {stamp}" : $"\"{trimmed}\" at {stamp}";
    }
}
