using System.Globalization;
using System.Text;

namespace PrintBlanks.Core;

/// <summary>Labelary preview (spec §10): POST ZPL, receive a PNG. 8dpmm = 203 dpi.</summary>
public static class Labelary
{
    private static readonly HttpClient Http = new();

    public static async Task<byte[]> RenderAsync(string zpl, double widthInches, double heightInches, int dpmm = 8)
    {
        var w = widthInches.ToString("0.##", CultureInfo.InvariantCulture);
        var h = heightInches.ToString("0.##", CultureInfo.InvariantCulture);
        var url = $"https://api.labelary.com/v1/printers/{dpmm}dpmm/labels/{w}x{h}/0/";

        // Labelary rate-limits to a few requests/second (HTTP 429). Wait and retry the same
        // label so a long list of previews reliably renders instead of surfacing a failure.
        const int maxAttempts = 5;
        var backoff = TimeSpan.FromSeconds(1.5);

        for (var attempt = 1; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(zpl, Encoding.UTF8, "application/x-www-form-urlencoded")
            };
            req.Headers.Accept.ParseAdd("image/png");

            var resp = await Http.SendAsync(req);
            if (resp.IsSuccessStatusCode)
                return await resp.Content.ReadAsByteArrayAsync();

            if ((int)resp.StatusCode == 429 && attempt < maxAttempts)
            {
                // Honor the server's Retry-After if it asks for longer than our 1.5s.
                var server = resp.Headers.RetryAfter?.Delta;
                await Task.Delay(server is { } d && d > backoff ? d : backoff);
                continue;
            }

            throw new InvalidOperationException($"Labelary {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}");
        }
    }
}
