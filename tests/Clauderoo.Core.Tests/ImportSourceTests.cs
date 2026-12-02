using System.Net;
using System.Text;

namespace Clauderoo.Core.Tests;

public class ImportSourceTests
{
    private const string Export = """{"version":1,"profiles":[]}""";

    /// <summary>Records every request's URI and headers; answers from a script keyed by request number.</summary>
    private sealed class Fake(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<(Uri Uri, Dictionary<string, string> Headers)> Seen { get; } = [];

        public Fake(Func<HttpRequestMessage, int, HttpResponseMessage> respond)
            : this((r, i, _) => Task.FromResult(respond(r, i))) { }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var h = request.Headers.ToDictionary(kv => kv.Key, kv => string.Join(",", kv.Value), StringComparer.OrdinalIgnoreCase);
            Seen.Add((request.RequestUri!, h));
            return respond(request, Seen.Count - 1, ct);
        }
    }

    private static HttpResponseMessage Ok(string body = Export) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Redirect(string location, HttpStatusCode code = HttpStatusCode.Found)
    {
        var r = new HttpResponseMessage(code);
        r.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return r;
    }

    /// <summary>A non-seekable stream of '{' bytes that counts how much was read (so no Content-Length).</summary>
    private sealed class Endless(long total) : Stream
    {
        public long Served { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, total - Served);
            buffer.AsSpan(offset, n).Fill((byte)' ');
            Served += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static readonly ImportHeader Key = new("x-api-key", "hunter2-VALUE");

    // --- Normalize / IsUrl / Mask ---

    [Theory]
    [InlineData("https://x.test/a.json", true)]
    [InlineData("HTTP://x.test/a.json", true)]
    [InlineData("Https://x.test/a.json", true)]
    [InlineData("ftp://x.test/a.json", false)]
    [InlineData(@"C:\exports\team.json", false)]
    [InlineData("team.json", false)]
    [InlineData("  https://x.test/a.json?sig=S", true)]
    [InlineData("\thttp://x.test/a.json", true)]
    public void IsUrl_HttpAndHttpsOnly(string arg, bool expected) => Assert.Equal(expected, ImportSource.IsUrl(arg));

    [Fact]
    public void Normalize_GitHubBlob_ToRaw()
    {
        var u = ImportSource.Normalize("https://github.com/acme/cfg/blob/main/teams/dev.json?token=abc");
        Assert.Equal("https://raw.githubusercontent.com/acme/cfg/main/teams/dev.json?token=abc", u.AbsoluteUri);
    }

    [Fact]
    public void Normalize_Gist_ToRaw()
    {
        var u = ImportSource.Normalize("https://gist.github.com/ivan/0123abcd?x=1");
        Assert.Equal("https://gist.githubusercontent.com/ivan/0123abcd/raw?x=1", u.AbsoluteUri);
    }

    [Fact]
    public void Normalize_OtherLinks_Unchanged()
    {
        Assert.Equal("https://example.test/a/b.json?sig=1",
            ImportSource.Normalize("https://example.test/a/b.json?sig=1").AbsoluteUri);
        Assert.Equal("https://github.com/acme/cfg",
            ImportSource.Normalize("https://github.com/acme/cfg").AbsoluteUri);
    }

    [Fact]
    public void Normalize_Http_Refused()
    {
        var e = Assert.Throws<ClauderooException>(() => ImportSource.Normalize("http://example.test/a.json"));
        Assert.Equal("Only https:// links are supported.", e.Message);
    }

    [Theory]
    [InlineData("https://")]
    [InlineData("https:// bad host/?sig=SECRET123")]
    [InlineData("ftp://x.test/a")]
    public void Normalize_Invalid_Refused_WithoutEcho(string arg)
    {
        var e = Assert.Throws<ClauderooException>(() => ImportSource.Normalize(arg));
        Assert.DoesNotContain("SECRET123", e.Message);
    }

    [Fact]
    public void Mask_HidesQueryAndFragment()
    {
        var u = new Uri("https://acct.blob.core.windows.net/cfg/team.json?sv=1&sig=SECRET123#frag");
        Assert.Equal("https://acct.blob.core.windows.net/cfg/team.json?…", ImportSource.Mask(u));
    }

    [Fact]
    public void Mask_NoQuery_Unchanged()
    {
        Assert.Equal("https://example.test/a/team.json", ImportSource.Mask(new Uri("https://example.test/a/team.json")));
        Assert.Equal("https://example.test/a/team.json", ImportSource.Mask(new Uri("https://example.test/a/team.json#x")));
    }

    [Fact]
    public void Mask_DropsUserInfo()
    {
        Assert.Equal("https://example.test/a.json", ImportSource.Mask(new Uri("https://me:pw@example.test/a.json")));
    }

    // --- Header ---

    [Fact]
    public void Header_ToString_HidesValue()
    {
        var s = Key.ToString();
        Assert.Contains("x-api-key", s);
        Assert.DoesNotContain("hunter2", s);
        Assert.DoesNotContain("hunter2", $"{Key}");
    }

    [Theory]
    [InlineData("")]
    [InlineData("x api")]
    [InlineData("x:api")]
    [InlineData("x-api\r\nHost")]
    [InlineData("Content-Length")]
    [InlineData("host")]
    [InlineData("TRANSFER-ENCODING")]
    public void ValidateHeaderName_RefusesBadAndForbidden(string name) =>
        Assert.Throws<ClauderooException>(() => ImportSource.ValidateHeaderName(name));

    [Theory]
    [InlineData("x-api-key")]
    [InlineData("Authorization")]
    [InlineData("X_Token.v2!")]
    public void ValidateHeaderName_AcceptsTokens(string name) => ImportSource.ValidateHeaderName(name);

    // --- Fetch ---

    [Fact]
    public async Task Fetch_ReturnsBody()
    {
        var fake = new Fake((_, _) => Ok());
        Assert.Equal(Export, await ImportSource.FetchAsync(new Uri("https://x.test/a.json"), null, fake));
    }

    [Fact]
    public async Task Fetch_SendsUserAgent_AndHeaderToOriginalHost()
    {
        var fake = new Fake((_, _) => Ok());
        await ImportSource.FetchAsync(new Uri("https://x.test/a.json"), Key, fake);
        var (_, h) = Assert.Single(fake.Seen);
        Assert.Equal($"clauderoo/{AppVersion.Current}", h["User-Agent"]);
        Assert.Equal("hunter2-VALUE", h["x-api-key"]);
    }

    [Fact]
    public async Task Fetch_NoHeader_SendsOnlyUserAgent()
    {
        var fake = new Fake((_, _) => Ok());
        await ImportSource.FetchAsync(new Uri("https://x.test/a.json"), null, fake);
        Assert.Equal(["User-Agent"], fake.Seen[0].Headers.Keys);
    }

    [Fact]
    public async Task Fetch_RedirectToOtherHost_DropsHeader()
    {
        var fake = new Fake((_, i) => i == 0 ? Redirect("https://cdn.test/b.json") : Ok());
        Assert.Equal(Export, await ImportSource.FetchAsync(new Uri("https://x.test/a.json"), Key, fake));
        Assert.Equal(2, fake.Seen.Count);
        Assert.True(fake.Seen[0].Headers.ContainsKey("x-api-key"));
        Assert.Equal(new Uri("https://cdn.test/b.json"), fake.Seen[1].Uri);
        Assert.False(fake.Seen[1].Headers.ContainsKey("x-api-key"));
        Assert.Equal($"clauderoo/{AppVersion.Current}", fake.Seen[1].Headers["User-Agent"]);
    }

    [Fact]
    public async Task Fetch_RedirectBackToOriginalHost_SendsHeaderAgain()
    {
        var fake = new Fake((_, i) => i switch
        {
            0 => Redirect("https://cdn.test/b.json", HttpStatusCode.MovedPermanently),
            1 => Redirect("https://X.TEST/c.json", HttpStatusCode.TemporaryRedirect),
            2 => Redirect("/d.json", HttpStatusCode.PermanentRedirect), // relative: stays on x.test
            _ => Ok(),
        });
        await ImportSource.FetchAsync(new Uri("https://x.test/a.json"), Key, fake);
        Assert.Equal(4, fake.Seen.Count);
        Assert.Equal(new Uri("https://x.test/d.json"), fake.Seen[3].Uri);
        foreach (var (uri, h) in fake.Seen)
        {
            var original = string.Equals(uri.Host, "x.test", StringComparison.OrdinalIgnoreCase);
            Assert.Equal(original, h.ContainsKey("x-api-key"));
        }
    }

    [Fact]
    public async Task Fetch_RedirectToHttp_Refused()
    {
        var fake = new Fake((_, i) => i == 0 ? Redirect("http://x.test/b.json") : Ok());
        var e = await Assert.ThrowsAsync<ClauderooException>(() =>
            ImportSource.FetchAsync(new Uri("https://x.test/a.json"), Key, fake));
        Assert.Single(fake.Seen);
        Assert.Contains("https", e.Message);
    }

    [Fact]
    public async Task Fetch_MoreThan5Redirects_Refused()
    {
        var fake = new Fake((_, i) => Redirect($"https://x.test/{i + 1}.json"));
        var e = await Assert.ThrowsAsync<ClauderooException>(() =>
            ImportSource.FetchAsync(new Uri("https://x.test/0.json"), null, fake));
        Assert.Equal(6, fake.Seen.Count); // the original plus 5 redirects followed
        Assert.Contains("redirect", e.Message);
    }

    [Fact]
    public async Task Fetch_5Redirects_Followed()
    {
        var fake = new Fake((_, i) => i < 5 ? Redirect($"https://x.test/{i + 1}.json") : Ok());
        Assert.Equal(Export, await ImportSource.FetchAsync(new Uri("https://x.test/0.json"), null, fake));
    }

    [Fact]
    public async Task Fetch_HttpError_Message()
    {
        var fake = new Fake((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound));
        var e = await Assert.ThrowsAsync<ClauderooException>(() =>
            ImportSource.FetchAsync(new Uri("https://x.test/a.json"), null, fake));
        Assert.Equal("The link returned 404 Not Found.", e.Message);
    }

    [Fact]
    public async Task Fetch_TooBig_ContentLength_Refused()
    {
        var fake = new Fake((_, _) =>
        {
            var r = Ok();
            r.Content.Headers.ContentLength = ProfileManager.MaxImportBytes + 1;
            return r;
        });
        var e = await Assert.ThrowsAsync<ClauderooException>(() =>
            ImportSource.FetchAsync(new Uri("https://x.test/a.json?sig=1"), null, fake));
        Assert.Equal("https://x.test/a.json?… is too big to be a clauderoo export (over 1 MB).", e.Message);
    }

    [Fact]
    public async Task Fetch_TooBig_NoContentLength_CutOff()
    {
        var stream = new Endless(2 * 1024 * 1024);
        var fake = new Fake((_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) });
        var e = await Assert.ThrowsAsync<ClauderooException>(() =>
            ImportSource.FetchAsync(new Uri("https://x.test/a.json"), null, fake));
        Assert.Equal("https://x.test/a.json is too big to be a clauderoo export (over 1 MB).", e.Message);
        Assert.True(stream.Served < 1.1 * 1024 * 1024, $"read {stream.Served} bytes");
    }

    [Fact]
    public async Task Fetch_ExactlyCap_Accepted()
    {
        var body = new string(' ', (int)ProfileManager.MaxImportBytes - 2) + "{}";
        var fake = new Fake((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(body))) });
        Assert.Equal(body, await ImportSource.FetchAsync(new Uri("https://x.test/a.json"), null, fake));
    }

    [Fact]
    public async Task Fetch_Timeout_Message()
    {
        var fake = new Fake(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Ok();
        });
        var e = await Assert.ThrowsAsync<ClauderooException>(() =>
            ImportSource.FetchAsync(new Uri("https://x.test/a.json?sig=SECRET123"), null, fake, TimeSpan.FromMilliseconds(100)));
        Assert.Equal("Couldn't download https://x.test/a.json?…: it took longer than 30 seconds.", e.Message);
    }

    [Fact]
    public async Task Fetch_CallerCancel_IsNotATimeout()
    {
        using var cts = new CancellationTokenSource();
        var fake = new Fake(async (_, _, ct) =>
        {
            cts.Cancel();
            await Task.Delay(Timeout.Infinite, ct);
            return Ok();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ImportSource.FetchAsync(new Uri("https://x.test/a.json"), null, fake, ct: cts.Token));
    }

    [Fact]
    public async Task Fetch_NetworkError_Message()
    {
        var fake = new Fake((_, _) => throw new HttpRequestException("No such host is known."));
        var e = await Assert.ThrowsAsync<ClauderooException>(() =>
            ImportSource.FetchAsync(new Uri("https://x.test/a.json"), null, fake));
        Assert.Equal("Couldn't download https://x.test/a.json: No such host is known.", e.Message);
    }

    [Fact]
    public async Task Errors_NeverContainQuery()
    {
        const string link = "https://x.test/a.json?sig=SECRET123&token=SECRET123&key=SECRET123";
        var url = ImportSource.Normalize(link);
        var failures = new List<Func<Task>>
        {
            // HTTP error
            () => ImportSource.FetchAsync(url, Key, new Fake((_, _) => new HttpResponseMessage(HttpStatusCode.Forbidden))),
            // too big, with and without Content-Length
            () => ImportSource.FetchAsync(url, Key, new Fake((_, _) =>
            {
                var r = Ok();
                r.Content.Headers.ContentLength = 5 * ProfileManager.MaxImportBytes;
                return r;
            })),
            () => ImportSource.FetchAsync(url, Key, new Fake((_, _) =>
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Endless(2 * 1024 * 1024)) })),
            // network error whose message echoes the link (and the header value)
            () => ImportSource.FetchAsync(url, Key, new Fake((r, _) =>
                throw new HttpRequestException($"failed {r.RequestUri} {r.RequestUri!.Query} hunter2-VALUE"))),
            // timeout
            () => ImportSource.FetchAsync(url, Key, new Fake(async (_, _, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return Ok();
            }), TimeSpan.FromMilliseconds(50)),
            // redirect to http, with the secret in the redirect target too
            () => ImportSource.FetchAsync(url, Key, new Fake((_, _) => Redirect("http://x.test/b?sig=SECRET123"))),
            // too many redirects
            () => ImportSource.FetchAsync(url, Key, new Fake((_, i) => Redirect($"https://x.test/{i}?sig=SECRET123"))),
            // redirect without a Location
            () => ImportSource.FetchAsync(url, Key, new Fake((_, _) => new HttpResponseMessage(HttpStatusCode.Found))),
        };
        Assert.Throws<ClauderooException>(() => ImportSource.Normalize("http://x.test/a.json?sig=SECRET123"));

        foreach (var f in failures)
        {
            var e = await Assert.ThrowsAsync<ClauderooException>(f);
            Assert.DoesNotContain("SECRET123", e.Message);
            Assert.DoesNotContain("hunter2", e.Message);
        }
    }

    // --- Fix round 1 ---

    [Theory]
    [InlineData("Authorization: Bearer SECRET-sk-123")]
    [InlineData("x-api-key SECRET123")]
    [InlineData(": SECRET123")]
    [InlineData("x-key	SECRET123")]
    public void ValidateHeaderName_DoesNotEchoWhatFollowsTheName(string name)
    {
        var e = Assert.Throws<ClauderooException>(() => ImportSource.ValidateHeaderName(name));
        Assert.DoesNotContain("SECRET", e.Message);
    }

    [Fact]
    public async Task Fetch_UnparseableLocation_IsTreatedAsNoLocation()
    {
        var fake = new Fake((_, _) =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.TryAddWithoutValidation("Location", "https://[::1/x?sig=SECRET123");
            return r;
        });
        var e = await Assert.ThrowsAsync<ClauderooException>(() =>
            ImportSource.FetchAsync(new Uri("https://x.test/a.json?sig=SECRET123"), Key, fake));
        Assert.DoesNotContain("SECRET123", e.Message);
        Assert.Contains("https://x.test/a.json?…", e.Message);
        // HttpHeaders.Location is null for an unparseable value, so this is the "without saying where" branch.
        Assert.Contains("redirected without saying where", e.Message);
        Assert.Null(e.InnerException);
        Assert.Single(fake.Seen);
    }

    [Fact]
    public async Task Fetch_UnexpectedException_IsAClauderooException_WithoutItsMessage()
    {
        var fake = new Fake((_, _) => throw new InvalidOperationException("boom SECRET123 hunter2-VALUE"));
        var e = await Assert.ThrowsAsync<ClauderooException>(() =>
            ImportSource.FetchAsync(new Uri("https://x.test/a.json?sig=SECRET123"), Key, fake));
        Assert.StartsWith("Couldn't download https://x.test/a.json?…: ", e.Message);
        Assert.DoesNotContain("SECRET123", e.Message);
        Assert.DoesNotContain("hunter2", e.Message);
        Assert.Null(e.InnerException);
    }

    [Fact]
    public async Task Fetch_HandlerThatFollowsRedirects_Refused()
    {
        using var auto1 = new HttpClientHandler();
        using var auto2 = new SocketsHttpHandler();
        var url = new Uri("https://x.test/a.json");
        await Assert.ThrowsAsync<ArgumentException>(() => ImportSource.FetchAsync(url, null, auto1));
        await Assert.ThrowsAsync<ArgumentException>(() => ImportSource.FetchAsync(url, null, auto2));
    }

    [Fact]
    public async Task Fetch_UserInfo_ScrubbedFromMessages()
    {
        var url = new Uri("https://me:PASSWORD9@x.test/a.json");
        var fake = new Fake((_, _) => throw new HttpRequestException("auth failed for me:PASSWORD9 (PASSWORD9)"));
        var e = await Assert.ThrowsAsync<ClauderooException>(() => ImportSource.FetchAsync(url, null, fake));
        Assert.DoesNotContain("PASSWORD9", e.Message);
        Assert.StartsWith("Couldn't download https://x.test/a.json: ", e.Message);
    }

    [Fact]
    public async Task Fetch_ShortQueryValues_ScrubbedFromMessages()
    {
        var url = new Uri("https://x.test/a.json?k=Q7&z=X");
        var fake = new Fake((_, _) => throw new HttpRequestException("rejected key Q7 and X, no such host"));
        var e = await Assert.ThrowsAsync<ClauderooException>(() => ImportSource.FetchAsync(url, null, fake));
        Assert.Equal("Couldn't download https://x.test/a.json?…: rejected key … and …, no such host", e.Message);
    }

    [Fact]
    public void Normalize_GistWithoutUser_ToRaw()
    {
        var u = ImportSource.Normalize("https://gist.github.com/0123abcd?x=1");
        Assert.Equal("https://gist.githubusercontent.com/0123abcd/raw?x=1", u.AbsoluteUri);
    }

    internal static HttpMessageHandler Answer(HttpStatusCode code) =>
        new Fake((_, _) => code == HttpStatusCode.OK ? Ok() : new HttpResponseMessage(code));
}

/// <summary>AppLog is process-wide; tests that start it share one collection.</summary>
[Collection("AppLog")]
public class ImportSourceLogTests
{
    private static readonly ImportHeader Key = new("x-api-key", "hunter2-VALUE");

    [Fact]
    public async Task AppLog_NeverContainsQueryOrHeaderValue()
    {
        using var home = new TempHome();
        AppLog.Start(home.Paths, "test");
        try
        {
            await ImportSource.FetchAsync(new Uri("https://x.test/a.json?sig=SECRET123"), Key, ImportSourceTests.Answer(HttpStatusCode.OK));
            await Assert.ThrowsAsync<ClauderooException>(() => ImportSource.FetchAsync(
                new Uri("https://x.test/a.json?sig=SECRET123"), Key,
                ImportSourceTests.Answer(HttpStatusCode.NotFound)));
        }
        finally { AppLog.Stop(); }
        var log = string.Concat(Directory.GetFiles(Path.Combine(home.Paths.Root, "logs")).Select(AtomicFile.ReadAllTextShared));
        Assert.Contains("https://x.test/a.json?…", log);
        Assert.DoesNotContain("SECRET123", log);
        Assert.DoesNotContain("hunter2", log);
    }
}
