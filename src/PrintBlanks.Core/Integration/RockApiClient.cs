using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PrintBlanks.Core;

public sealed record LabelSummary(int Id, string? Guid, string Name, LabelFormat Format, LabelType Type, bool IsSystem);

/// <summary>Thrown when the Rock REST call fails, with an operator-readable explanation
/// (bad credentials, a security gateway/WAF block, or an unexpected non-API response).</summary>
public sealed class RockApiException : Exception
{
    public RockApiException(string message) : base(message) { }
}

/// <summary>
/// Rock REST integration (spec §5). Sends Accept: application/json (the API's default
/// XML formatter errors on $select). Auth via /api/Auth/Login cookie or an API key.
/// Because the server may sit behind a WAF / reverse proxy / SSO portal, every response
/// is checked for being the JSON we asked for; anything else is reported clearly rather
/// than crashing the JSON parser.
/// </summary>
public sealed class RockApiClient : IDisposable
{
    private const StringComparison OIC = StringComparison.OrdinalIgnoreCase;

    private readonly HttpClient _http;
    private readonly string _server;

    public RockApiClient(string server, string? apiKey = null)
    {
        _server = NormalizeToHttps(server);
        var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.Add("Accept", "application/json");
        // An identifiable User-Agent: many WAFs block requests with an empty/library UA outright,
        // and an admin can allow-list this stable token instead of allow-listing a browser string.
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("PrintBlankNextGenLabels/4.0");
        if (!string.IsNullOrWhiteSpace(apiKey))
            _http.DefaultRequestHeaders.Add("Authorization-Token", apiKey);
    }

    /// <summary>
    /// Forces the Rock base address onto HTTPS (port 443). Credentials and label data must never
    /// travel unencrypted: a security audit of the previous version flagged that it sent
    /// credentials over plain HTTP on port 80. Whatever scheme the operator typed — or inherited
    /// from an older saved configuration — any <c>http://</c> is upgraded to <c>https://</c>, and a
    /// redundant plaintext <c>:80</c> port is dropped so the HTTPS default (443) is used.
    /// </summary>
    internal static string NormalizeToHttps(string server)
    {
        var s = (server ?? "").Trim().TrimEnd('/');

        // Strip any scheme the operator typed (http://, https://), then re-apply https.
        var schemeEnd = s.IndexOf("://", OIC);
        if (schemeEnd >= 0) s = s[(schemeEnd + 3)..];

        // A host written with the plaintext HTTP port is upgraded to the HTTPS default.
        if (s.EndsWith(":80")) s = s[..^3];

        return "https://" + s;
    }

    public async Task LoginAsync(string username, string password)
    {
        using var resp = await _http.PostAsJsonAsync($"{_server}/api/Auth/Login",
            new { Username = username, Password = password });
        if (resp.IsSuccessStatusCode) return;

        // A failed login is either Rock rejecting the credentials, or a gateway blocking us
        // before the request ever reached Rock — tell these apart so the message is useful.
        var body = await resp.Content.ReadAsStringAsync();
        var intercepted = DescribeInterception(resp, body);
        if (intercepted is not null) throw new RockApiException(intercepted);

        throw new RockApiException(
            $"Login failed (HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}). Check the username and password.");
    }

    public async Task<List<LabelSummary>> ListLabelsAsync()
    {
        using var resp = await _http.GetAsync(
            $"{_server}/api/CheckInLabels?$select=Id,Guid,Name,LabelFormat,LabelType,IsSystem");
        var json = await ReadApiJsonAsync(resp);
        using var doc = JsonDocument.Parse(json);
        var list = new List<LabelSummary>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            list.Add(new LabelSummary(
                e.GetProperty("Id").GetInt32(),
                e.TryGetProperty("Guid", out var g) ? g.GetString() : null,
                e.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "",
                (LabelFormat)(e.TryGetProperty("LabelFormat", out var lf) ? lf.GetInt32() : 0),
                (LabelType)(e.TryGetProperty("LabelType", out var lt) ? lt.GetInt32() : 0),
                e.TryGetProperty("IsSystem", out var s) && s.GetBoolean()));
        }
        return list;
    }

    /// <summary>Returns the label's Content (DesignedLabelBag JSON or raw ZPL).</summary>
    public async Task<string> GetLabelAsync(int id)
    {
        using var resp = await _http.GetAsync($"{_server}/api/CheckInLabels/{id}");
        var json = await ReadApiJsonAsync(resp);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("Content").GetString()
               ?? throw new RockApiException("The server returned a label with no Content.");
    }

    // Reads a response we expect to be API JSON. Anything that isn't — an HTML challenge/error
    // page, a login redirect, a proxy notice — is reported instead of being fed to the parser.
    private async Task<string> ReadApiJsonAsync(HttpResponseMessage resp)
    {
        var body = await resp.Content.ReadAsStringAsync();

        var intercepted = DescribeInterception(resp, body);
        if (intercepted is not null) throw new RockApiException(intercepted);

        // JSON-shaped but an error status: Rock's own error, surface it plainly.
        if (!resp.IsSuccessStatusCode)
            throw new RockApiException($"The server returned HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}.");

        return body;
    }

    // --- Vendor-agnostic interception detection ---------------------------------------------
    // The unifying signal: we asked an API for JSON, so "anything that isn't the JSON we asked
    // for" means something answered in Rock's place (a WAF, proxy, CDN, or sign-in portal).
    // Returns an operator-readable message, or null when the response is genuine API JSON.

    private static string? DescribeInterception(HttpResponseMessage resp, string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;   // no page to interpret (e.g. a bare 401)

        var contentType = resp.Content.Headers.ContentType?.MediaType ?? "";
        var looksJson = contentType.Contains("json", OIC) || (contentType.Length == 0 && LooksLikeJson(body));
        if (looksJson) return null;                         // Rock answered (success or its own error)

        // Non-JSON: an intermediary, an error page, or a login/SSO redirect we followed.
        var gateway = DetectGateway(resp);
        var code = (int)resp.StatusCode;
        var blockish = gateway is not null || HasChallengeMarkers(body)
                       || code is 401 or 403 or 429 || code >= 500;

        if (blockish)
        {
            var who = gateway is not null ? $"a security gateway ({gateway})" : "a security gateway or proxy";
            return $"The request was blocked or challenged by {who} between this app and the Rock server " +
                   $"(HTTP {code}). This usually can't be bypassed from the app — ask your Rock administrator " +
                   $"to allow this app through the firewall, or connect to Rock on your internal network.";
        }

        return $"The server returned a web page instead of API data (HTTP {code}). " +
               $"Check the server address, or whether a sign-in / SSO page is in the way.";
    }

    // Name the gateway from well-known fingerprint headers, when we recognize one. Detection of
    // an interception never depends on this — an unrecognized vendor is still caught by shape.
    private static string? DetectGateway(HttpResponseMessage resp)
    {
        bool Has(string name) => resp.Headers.Contains(name);
        var server = resp.Headers.TryGetValues("Server", out var sv) ? string.Join(" ", sv) : "";

        if (Has("CF-RAY") || Has("CF-Mitigated") || server.Contains("cloudflare", OIC)) return "Cloudflare";
        if (Has("X-Sucuri-ID") || Has("X-Sucuri-Cache") || server.Contains("Sucuri", OIC)) return "Sucuri";
        if (Has("X-Iinfo") || Has("X-CDN")) return "Imperva Incapsula";
        if (Has("X-Akamai-Transformed") || server.Contains("AkamaiGHost", OIC) || server.Contains("akamai", OIC)) return "Akamai";
        if (resp.Headers.Any(h => h.Key.StartsWith("x-amzn-waf", OIC))) return "AWS WAF";
        if (server.Contains("awselb", OIC)) return "AWS Elastic Load Balancing";
        if (server.Contains("BigIP", OIC) || server.Contains("big-ip", OIC) || server.Contains("F5", OIC)) return "F5 BIG-IP";
        if (server.Contains("barracuda", OIC)) return "Barracuda";
        if (server.Contains("mod_security", OIC) || server.Contains("modsecurity", OIC)) return "ModSecurity";
        if (server.Contains("AzureFD", OIC) || Has("X-Azure-Ref")) return "Azure Front Door";
        if (server.Contains("fastly", OIC)) return "Fastly";
        return null;
    }

    // Generic block/challenge phrases shared across WAF and proxy error pages (not vendor-specific).
    private static readonly string[] ChallengeMarkers =
    {
        "access denied", "request blocked", "attention required", "unusual traffic",
        "web application firewall", "/cdn-cgi/", "captcha", "are you human",
        "security check", "ray id", "incident id", "request unsuccessful",
        "support id", "reference #", "blocked for security", "403 forbidden"
    };

    private static bool HasChallengeMarkers(string body)
    {
        var head = body.Length > 4096 ? body[..4096] : body;   // these appear at the top; scan the head
        return ChallengeMarkers.Any(m => head.Contains(m, OIC));
    }

    private static bool LooksLikeJson(string body)
    {
        var t = body.TrimStart();
        return t.Length > 0 && (t[0] == '{' || t[0] == '[');
    }

    public void Dispose() => _http.Dispose();
}
