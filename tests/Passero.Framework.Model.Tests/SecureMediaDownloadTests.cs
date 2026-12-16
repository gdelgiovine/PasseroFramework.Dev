using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Passero.Framework.Controls;
using Xunit;

namespace Passero.Framework.Model.Tests;

public sealed class SecureMediaDownloadTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "passero-media-test-" + Guid.NewGuid().ToString("N"));
    private static readonly IPAddress PublicAddress = IPAddress.Parse("93.184.216.34");
    private static readonly byte[] Png = { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 1, 2, 3 };
    private static readonly byte[] Mp4 = { 0, 0, 0, 12, 102, 116, 121, 112, 105, 115, 111, 109 };

    public SecureMediaDownloadTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, recursive: true);

    private SecureMediaDownload Create(Func<Uri, IPAddress, CancellationToken, Task<SecureMediaDownload.PinnedResponse>> send,
        string[]? hosts = null, long maxBytes = 1024, int redirects = 3,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null, TimeSpan? timeout = null)
        => new(hosts ?? Array.Empty<string>(), maxBytes, redirects, timeout ?? TimeSpan.FromSeconds(5),
            resolve ?? ((_, _) => Task.FromResult(new[] { PublicAddress })), send);

    private static HttpResponseMessage Reply(byte[] data, string mime = "image/png", long? length = null,
        bool unknownLength = false)
    {
        HttpContent content = unknownLength
            ? new StreamContent(new NonSeekableStream(data))
            : new ByteArrayContent(data);
        content.Headers.ContentType = new MediaTypeHeaderValue(mime);
        if (!unknownLength) content.Headers.ContentLength = length ?? data.Length;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static SecureMediaDownload.PinnedResponse Wrap(HttpResponseMessage response)
        => new(response);

    private sealed class NonSeekableStream : MemoryStream
    {
        public NonSeekableStream(byte[] bytes) : base(bytes) { }
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("10.2.3.4")]
    [InlineData("100.100.100.200")]
    [InlineData("169.254.169.254")]
    [InlineData("172.31.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("192.0.2.1")]
    [InlineData("198.18.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("168.63.129.16")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("64:ff9b::a00:1")]
    [InlineData("2001:db8::1")]
    [InlineData("2002:7f00:1::1")]
    public void SpecialUseAddressesAreRejected(string address)
        => Assert.False(SecureMediaDownload.IsPublicAddress(IPAddress.Parse(address)));

    [Theory]
    [InlineData("93.184.216.34")]
    [InlineData("2606:4700:4700::1111")]
    public void PublicAddressesPassAddressClassification(string address)
        => Assert.True(SecureMediaDownload.IsPublicAddress(IPAddress.Parse(address)));

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("ftp://media.example.com/image.png")]
    [InlineData("http://user:password@media.example.com/image.png")]
    [InlineData("http://127.0.0.1/image.png")]
    [InlineData("http://2130706433/image.png")]
    [InlineData("http://[::1]/image.png")]
    [InlineData("https://media.example.com:8443/image.png")]
    [InlineData("http://server/image.png")]
    [InlineData("http://host.local/image.png")]
    public async Task InvalidUrlsNeverReachTransport(string url)
    {
        int calls = 0;
        var downloader = Create((_, _, _) => { calls++; throw new InvalidOperationException(); });
        await Assert.ThrowsAsync<InvalidDataException>(() => downloader.DownloadAsync(url, directory, true, true));
        Assert.Equal(0, calls);
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task MixedDnsAnswersAreRejectedBeforeAnyRequest()
    {
        var downloader = Create((_, _, _) => throw new InvalidOperationException("unexpected request"),
            resolve: (_, _) => Task.FromResult(new[] { PublicAddress, IPAddress.Parse("10.0.0.8") }));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, true));
    }

    [Fact]
    public async Task SingleRequestReceivesPinnedAddressAndWritesCanonicalExtension()
    {
        int calls = 0, resolutions = 0;
        var downloader = Create((uri, address, _) =>
        {
            calls++;
            Assert.Equal("media.example.com", uri.Host);
            Assert.Equal(PublicAddress, address);
            return Task.FromResult(Wrap(Reply(Png, unknownLength: true)));
        }, resolve: (_, _) => { resolutions++; return Task.FromResult(new[] { PublicAddress }); });
        var result = await downloader.DownloadAsync("https://media.example.com/photo.aspx?name=evil", directory, true, false);
        Assert.Equal(1, calls);
        Assert.Equal(1, resolutions);
        Assert.True(result.IsImage);
        Assert.Equal("photo.png", result.FileName);
        Assert.Equal("image/png", result.ContentType);
        Assert.Equal(Png.LongLength, result.Length);
        Assert.Equal(".png", Path.GetExtension(result.Path));
        Assert.Equal(Png, File.ReadAllBytes(result.Path));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task VideoIsClassifiedFromWebResponseAndNotThePreviousFile()
    {
        var downloader = Create((_, _, _) => Task.FromResult(Wrap(Reply(Mp4, "video/mp4"))));
        var result = await downloader.DownloadAsync("https://media.example.com/clip.bin", directory, false, true);
        Assert.False(result.IsImage);
        Assert.Equal("video/mp4", result.ContentType);
        Assert.Equal(".mp4", Path.GetExtension(result.Path));
        Assert.Equal(Mp4.LongLength, result.Length);
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("image/svg+xml")]
    [InlineData("application/octet-stream")]
    [InlineData("video/mp4")]
    public async Task InvalidMimeOrDisallowedMediaLeavesNoFile(string mime)
    {
        var downloader = Create((_, _, _) => Task.FromResult(Wrap(Reply(Png, mime))));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, false));
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task MimeSpoofingIsRejected()
    {
        var downloader = Create((_, _, _) => Task.FromResult(Wrap(Reply(System.Text.Encoding.UTF8.GetBytes("<html>not an image</html>")))));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, true));
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SizeLimitAppliesWithOrWithoutContentLength(bool unknownLength)
    {
        var downloader = Create((_, _, _) => Task.FromResult(Wrap(Reply(Png, unknownLength: unknownLength))), maxBytes: 8);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, true));
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task TruncatedResponseIsRejected()
    {
        var downloader = Create((_, _, _) => Task.FromResult(Wrap(Reply(Png, length: Png.Length + 20))));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, true));
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task CompressedResponseIsRejected()
    {
        var downloader = Create((_, _, _) =>
        {
            var response = Reply(Png);
            response.Content.Headers.ContentEncoding.Add("gzip");
            return Task.FromResult(Wrap(response));
        });
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, true));
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task RedirectRevalidatesDnsAndPinsNewAddress()
    {
        var calls = new List<string>();
        var otherAddress = IPAddress.Parse("8.8.8.8");
        var downloader = Create((uri, address, _) =>
        {
            calls.Add(uri.Host);
            if (calls.Count == 1)
            {
                Assert.Equal(PublicAddress, address);
                var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = new Uri("https://cdn.example.com/image.png");
                return Task.FromResult(Wrap(redirect));
            }
            Assert.Equal(otherAddress, address);
            return Task.FromResult(Wrap(Reply(Png)));
        }, resolve: (host, _) => Task.FromResult(new[] { host == "media.example.com" ? PublicAddress : otherAddress }));
        await downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, true);
        Assert.Equal(new[] { "media.example.com", "cdn.example.com" }, calls);
    }

    [Theory]
    [InlineData("https://169.254.169.254/image.png")]
    [InlineData("http://media.example.com/image.png")]
    [InlineData("https://unlisted.example.com/image.png")]
    public async Task RedirectToForbiddenDestinationNeverSendsSecondRequest(string location)
    {
        int calls = 0;
        var downloader = Create((_, _, _) =>
        {
            calls++;
            var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
            redirect.Headers.Location = new Uri(location);
            return Task.FromResult(Wrap(redirect));
        }, hosts: new[] { "media.example.com" });
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, true));
        Assert.Equal(1, calls);
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task RedirectToPrivateDnsAnswerRejected()
    {
        int calls = 0;
        var downloader = Create((_, _, _) =>
        {
            calls++;
            var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
            redirect.Headers.Location = new Uri("https://cdn.example.com/photo.png");
            return Task.FromResult(Wrap(redirect));
        }, resolve: (host, _) => Task.FromResult(new[] { host == "media.example.com" ? PublicAddress : IPAddress.Parse("10.0.0.1") }));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, true));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task RedirectLimitPreventsUnboundedRequests()
    {
        int calls = 0;
        var downloader = Create((_, _, _) =>
        {
            calls++;
            var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
            redirect.Headers.Location = new Uri("/again", UriKind.Relative);
            return Task.FromResult(Wrap(redirect));
        }, redirects: 2);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, true));
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task DeadlineCancelsSlowRequest()
    {
        var downloader = Create(async (_, _, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), token);
            return Wrap(Reply(Png));
        }, timeout: TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, true));
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task ResponseOwnerDisposedAfterSuccess()
    {
        var owner = new DisposableMarker();
        var downloader = Create((_, _, _) => Task.FromResult(new SecureMediaDownload.PinnedResponse(Reply(Png), owner)));
        await downloader.DownloadAsync("https://media.example.com/photo.png", directory, true, true);
        Assert.True(owner.Disposed);
    }

    private sealed class DisposableMarker : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }
}
