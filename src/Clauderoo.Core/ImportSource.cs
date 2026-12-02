using System.Text.RegularExpressions;

namespace Clauderoo.Core;

/// <summary>
/// The one optional header sent with an import download (an API key or a SAS-style token).
/// <see cref="ToString"/> leaves the value out, so it never ends up in a message or a log line.
/// </summary>
public sealed record ImportHeader(string Name, string Value)
{
    public override string ToString() => $"ImportHeader {{ Name = {Name} }}";
}

/// <summary>
/// Downloads a shared export from an https link. Only https, GitHub/gist page links become their raw form, the body is
/// capped at <see cref="ProfileManager.MaxImportBytes"/> while streaming, redirects (at most 5, all https) are followed by
/// hand, and the optional header goes only to the original link's host. Messages and log lines only ever show
/// <see cref="Mask"/>ed links, and never the header's value.
/// </summary>
public static class ImportSource
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    public const int MaxRedirects = 5;

    private static readonly string[] ForbiddenHeaders = ["Content-Length", "Host", "Transfer-Encoding"];

    /// <summary>True when the argument is an http(s) link rather than a file path.</summary>
    public static bool IsUrl(string arg)
    {
        arg = arg.TrimStart(); // " https://…?sig=…" is still a link, never a file path whose "not found" echoes the query
        return arg.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Parses an https link and rewrites GitHub file pages and gists to their raw download, keeping the query.
    /// Refuses http:// and anything that isn't a valid https link, without echoing the link (its query may be a key).
    /// </summary>
    public static Uri Normalize(string arg)
    {
        arg = arg.Trim();
        if (arg.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            throw new ClauderooException("Only https:// links are supported.");
        if (!Uri.TryCreate(arg, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(u.Host))
            throw new ClauderooException("That isn't a valid https:// link.");

        var segs = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) && segs.Length >= 5 && segs[2] == "blob")
        {
            // github.com/{o}/{r}/blob/{ref}/{path} -> raw.githubusercontent.com/{o}/{r}/{ref}/{path}
            var path = string.Join('/', segs[..2].Concat(segs[3..]));
            return new Uri($"https://raw.githubusercontent.com/{path}{u.Query}");
        }
        if (u.Host.Equals("gist.github.com", StringComparison.OrdinalIgnoreCase) && segs.Length is 1 or 2)
            return new Uri($"https://gist.githubusercontent.com/{string.Join('/', segs)}/raw{u.Query}"); // {user}/{id} or {id}
        return u;
    }

    /// <summary>Scheme, host and path, then "?…" if there is a query; the fragment and any user info are dropped.</summary>
    public static string Mask(Uri u)
    {
        var shown = u.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
        return u.Query.Length > 0 ? shown + "?…" : shown;
    }

    /// <summary>Refuses a header name that isn't an HTTP token, and the ones that would break the request.</summary>
    public static void ValidateHeaderName(string name)
    {
        if (name.Length == 0 || !name.All(IsTokenChar))
        {
            // Only the part before the first non-token character: "Authorization: Bearer sk-…" must not echo the key.
            var shown = new string(name.TakeWhile(IsTokenChar).ToArray());
            throw new ClauderooException(shown.Length > 0
                ? $"\"{shown}…\" isn't a valid header name."
                : "That isn't a valid header name.");
        }
        if (ForbiddenHeaders.Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new ClauderooException($"The {name} header can't be set.");
    }

    // RFC 9110 token: visible ASCII except delimiters.
    private static bool IsTokenChar(char c) =>
        c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'
            or '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-' or '.' or '^' or '_' or '`' or '|' or '~';

    /// <summary>
    /// Downloads the link and returns its text. Throws <see cref="ClauderooException"/> with a masked link on any failure;
    /// a cancellation by <paramref name="ct"/> is rethrown as is.
    /// </summary>
    /// <param name="handler">For tests only; the caller keeps it. Leave it null in real use. A handler that follows
    /// redirects itself is refused (<see cref="ArgumentException"/>), since that would bypass the per-hop checks.</param>
    public static async Task<string> FetchAsync(Uri url, ImportHeader? header, HttpMessageHandler? handler = null,
        TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (handler is HttpClientHandler { AllowAutoRedirect: true } or SocketsHttpHandler { AllowAutoRedirect: true })
            throw new ArgumentException("The handler must not follow redirects itself.", nameof(handler));
        var masked = Mask(url);
        if (url.Scheme != Uri.UriSchemeHttps) throw new ClauderooException("Only https:// links are supported.");
        if (header is not null)
        {
            ValidateHeaderName(header.Name);
            if (header.Value.Any(c => c is '\r' or '\n' or '\0'))
                throw new ClauderooException($"The value for header {header.Name} can't contain line breaks.");
        }

        var visited = new List<Uri> { url };
        try
        {
            using var owned = handler is null ? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false } : null;
            using var http = new HttpClient(handler ?? owned!, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timer.CancelAfter(timeout ?? DefaultTimeout);
            AppLog.Info($"Import: downloading {masked}");
            try
            {
                return await FetchCore(http, url, header, masked, visited, timer.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && timer.IsCancellationRequested)
            {
                throw new ClauderooException($"Couldn't download {masked}: it took longer than 30 seconds.");
            }
            catch (Exception e) when (e is HttpRequestException or IOException)
            {
                throw new ClauderooException($"Couldn't download {masked}: {Scrub(e.Message, visited, header)}");
            }
            catch (Exception e) when (e is not ClauderooException && !(e is OperationCanceledException && ct.IsCancellationRequested))
            {
                // Anything else: say what kind of failure, never its message (it isn't ours to vouch for), no inner exception.
                throw new ClauderooException($"Couldn't download {masked}: something unexpected went wrong ({e.GetType().Name}).");
            }
        }
        catch (ClauderooException e)
        {
            AppLog.Warn($"Import: {Scrub(e.Message, visited, header)}");
            throw;
        }
    }

    private static async Task<string> FetchCore(HttpClient http, Uri url, ImportHeader? header, string masked,
        List<Uri> visited, CancellationToken ct)
    {
        var current = url;
        for (var hop = 0; ; hop++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, current);
            req.Headers.TryAddWithoutValidation("User-Agent", $"clauderoo/{AppVersion.Current}");
            // Decided per request against the original link, so a redirect to another host never carries it.
            if (header is not null && SameHost(current, url) && !req.Headers.TryAddWithoutValidation(header.Name, header.Value))
                throw new ClauderooException($"The {header.Name} header can't be sent with a download.");

            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var code = (int)resp.StatusCode;
            if (code is 301 or 302 or 303 or 307 or 308)
            {
                if (hop >= MaxRedirects)
                    throw new ClauderooException($"Couldn't download {masked}: it redirected more than {MaxRedirects} times.");
                if (resp.Headers.Location is not { } location)
                    throw new ClauderooException($"Couldn't download {masked}: it redirected without saying where.");
                Uri? next;
                // Headers.Location is null for a value that isn't a URI (handled above), so this catch only guards the rare
                // relative value that parses but can't be joined to the current link.
                try { next = location.IsAbsoluteUri ? location : new Uri(current, location); }
                catch (UriFormatException) { next = null; }
                if (next is null || !next.IsAbsoluteUri)
                    throw new ClauderooException($"Couldn't download {masked}: it redirected to a link that isn't valid.");
                visited.Add(next);
                if (next.Scheme != Uri.UriSchemeHttps)
                    throw new ClauderooException($"Couldn't download {masked}: it redirected to a link that isn't https://.");
                AppLog.Info($"Import: redirected to {Mask(next)}");
                current = next;
                continue;
            }
            if (!resp.IsSuccessStatusCode)
            {
                var reason = string.IsNullOrWhiteSpace(resp.ReasonPhrase) ? resp.StatusCode.ToString() : resp.ReasonPhrase;
                throw new ClauderooException($"The link returned {code} {Scrub(reason, visited, header)}.");
            }
            return await ReadCapped(resp, masked, ct).ConfigureAwait(false);
        }
    }

    private static string SafeUnescape(string s)
    {
        try { return Uri.UnescapeDataString(s); }
        catch (UriFormatException) { return s; }
    }

    private static bool SameHost(Uri a, Uri b) =>
        string.Equals(a.IdnHost, b.IdnHost, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port;

    /// <summary>Reads at most MaxImportBytes + 1 bytes, whatever Content-Length says (or doesn't).</summary>
    private static async Task<string> ReadCapped(HttpResponseMessage resp, string masked, CancellationToken ct)
    {
        var max = ProfileManager.MaxImportBytes;
        var tooBig = $"{masked} is too big to be a clauderoo export (over 1 MB).";
        if (resp.Content.Headers.ContentLength > max) throw new ClauderooException(tooBig);

        await using var body = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var want = (int)Math.Min(chunk.Length, max + 1 - buffer.Length);
            var n = await body.ReadAsync(chunk.AsMemory(0, want), ct).ConfigureAwait(false);
            if (n == 0) break;
            buffer.Write(chunk, 0, n);
            if (buffer.Length > max) throw new ClauderooException(tooBig);
        }
        buffer.Position = 0;
        using var reader = new StreamReader(buffer, detectEncodingFromByteOrderMarks: true); // like File.ReadAllText
        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Takes every visited link's query and the header value out of a message we didn't write ourselves.</summary>
    private static string Scrub(string message, IEnumerable<Uri> visited, ImportHeader? header)
    {
        foreach (var u in visited)
        {
            foreach (var whole in new[] { u.OriginalString, u.AbsoluteUri, u.ToString() }.Distinct().OrderByDescending(s => s.Length))
                message = message.Replace(whole, Mask(u), StringComparison.OrdinalIgnoreCase);
            var parts = new List<string>();
            if (u.UserInfo.Length > 0) parts.AddRange([u.UserInfo, .. u.UserInfo.Split(':')]); // whole, and user and password apart
            if (u.Query.Length > 1)
            {
                var q = u.Query[1..];
                parts.Add(q);
                parts.AddRange(q.Split('&').Select(p => p[(p.IndexOf('=') + 1)..])); // each value, whatever its length
            }
            foreach (var part in parts.SelectMany(p => new[] { p, SafeUnescape(p) }).Where(p => p.Length > 0)
                         .Distinct().OrderByDescending(p => p.Length))
            {
                message = part.Length >= 4
                    ? message.Replace(part, "…", StringComparison.OrdinalIgnoreCase)
                    // A short value only where it stands alone, so "o" doesn't turn "No such host" into "N… such h…st".
                    : Regex.Replace(message, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(part)}(?![\p{{L}}\p{{N}}])", "…", RegexOptions.IgnoreCase);
            }
        }
        if (header is { Value.Length: > 0 }) message = message.Replace(header.Value, "…", StringComparison.Ordinal);
        return message;
    }
}
