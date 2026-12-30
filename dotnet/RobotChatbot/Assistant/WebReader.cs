// Reads a web page for her: only sites listed in memory.md. A Discourse forum
// (such as GHI's) is read through its JSON pages, which give clean lists of
// the latest topics and their posts; any other page is reduced to its text.

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Chatbot;

internal sealed partial class WebReader {
    private const int MaxDownload = 1024 * 1024;
    private const int MaxText = 4000;

    private readonly Func<IReadOnlyList<Uri>> allowed;
    private readonly Clock clock;
    private readonly HttpClient http;

    public WebReader(Func<IReadOnlyList<Uri>> allowed, Clock clock) {
        this.allowed = allowed;
        this.clock = clock;
        // Redirects are followed by hand, so that they cannot leave the allowed sites
        this.http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All }) {
            Timeout = TimeSpan.FromSeconds(15),
        };
        this.http.DefaultRequestHeaders.UserAgent.ParseAdd("EndpointAssistant/1.0");
    }

    public async Task<string> ReadAsync(string address, CancellationToken stop) {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || !this.IsAllowed(uri)) {
            return "Not allowed: only sites listed in memory.md can be opened. Listed: " + string.Join(" ", this.allowed());
        }
        try {
            var path = uri.AbsolutePath.TrimEnd('/');
            if (path is "" or "/latest" && await this.TryJsonAsync(new Uri(uri, "/latest.json"), stop) is { } latest) {
                using (latest) {
                    return this.Topics(latest.RootElement, uri);
                }
            }
            if (path.StartsWith("/t/", StringComparison.Ordinal) && await this.TryJsonAsync(new Uri(uri, path + ".json"), stop) is { } topic) {
                using (topic) {
                    return this.Posts(topic.RootElement);
                }
            }
            return Cut(PlainText(await this.GetAsync(uri, stop)), MaxText);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or OperationCanceledException && !stop.IsCancellationRequested) {
            return $"The page could not be read: {e.Message}";
        }
    }

    private bool IsAllowed(Uri uri) => (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
        this.allowed().Any(link => string.Equals(link.Host, uri.Host, StringComparison.OrdinalIgnoreCase));

    private async Task<string> GetAsync(Uri uri, CancellationToken stop) {
        for (var redirects = 0; redirects < 4; redirects++) {
            using var response = await this.http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, stop);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location) {
                uri = new Uri(uri, location);
                if (!this.IsAllowed(uri)) {
                    throw new InvalidDataException("the site sends visitors to a site that is not listed");
                }
                continue;
            }
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(stop);
            var buffer = new byte[MaxDownload];
            var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, stop);
            return Encoding.UTF8.GetString(buffer, 0, length);
        }
        throw new InvalidDataException("too many redirects");
    }

    private async Task<JsonDocument?> TryJsonAsync(Uri uri, CancellationToken stop) {
        try {
            return JsonDocument.Parse(await this.GetAsync(uri, stop));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException) {
            return null;   // not that kind of site
        }
    }

    private static string Field(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private string When(string utc) => DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var time)
        ? this.clock.Local(time).ToString("dddd yyyy-MM-dd", CultureInfo.InvariantCulture) : "unknown";

    private string Topics(JsonElement root, Uri site) {
        if (!root.TryGetProperty("topic_list", out var list) || !list.TryGetProperty("topics", out var topics)) {
            return "The site has no list of topics.";
        }
        var result = new StringBuilder($"Latest forum topics, newest activity first (today is {this.clock.Today:yyyy-MM-dd}):\n");
        var newest = topics.EnumerateArray()
            .Where(t => !(t.TryGetProperty("pinned", out var pinned) && pinned.ValueKind == JsonValueKind.True))
            .OrderByDescending(t => Field(t, "last_posted_at"), StringComparer.Ordinal)
            .Take(8);
        foreach (var t in newest) {
            var replies = t.TryGetProperty("posts_count", out var count) ? Math.Max(0, count.GetInt32() - 1) : 0;
            var id = t.TryGetProperty("id", out var number) ? number.GetInt64() : 0;
            result.Append($"- \"{Field(t, "title")}\": started {this.When(Field(t, "created_at"))}, {replies} replies, ")
                  .Append($"last post {this.When(Field(t, "last_posted_at"))} by {Field(t, "last_poster_username")}. ")
                  .Append($"Link: {new Uri(site, $"/t/{Field(t, "slug")}/{id}")}\n");
        }
        return result.ToString();
    }

    private string Posts(JsonElement root) {
        if (!root.TryGetProperty("post_stream", out var stream) || !stream.TryGetProperty("posts", out var posts)) {
            return "The topic has no posts.";
        }
        var all = posts.EnumerateArray().ToList();
        var chosen = all.Count <= 6 ? all : all.Take(1).Concat(all.TakeLast(5)).ToList();
        var result = new StringBuilder($"Forum topic \"{Field(root, "title")}\":\n");
        foreach (var p in chosen) {
            result.Append($"- {Field(p, "username")}, {this.When(Field(p, "created_at"))}: {Cut(PlainText(Field(p, "cooked")), 700)}\n");
        }
        return result.ToString();
    }

    private static string PlainText(string html) {
        var text = HiddenPattern().Replace(html, " ");
        text = WebUtility.HtmlDecode(TagPattern().Replace(text, " "));
        return SpacePattern().Replace(text, " ").Trim();
    }

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length] + "...";

    [GeneratedRegex(@"<(script|style|head|nav|footer)\b.*?</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex HiddenPattern();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacePattern();
}
