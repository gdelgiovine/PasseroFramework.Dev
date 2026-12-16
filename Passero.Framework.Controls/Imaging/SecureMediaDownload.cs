using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Passero.Framework.Controls
{
    // Independent from Wisej: the form only owns the final preview and its lifetime.
    internal sealed class SecureMediaDownload
    {
        internal const long DefaultMaxBytes = 64L * 1024 * 1024;
        internal const int DefaultMaxRedirects = 3;
        internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
        private const int SniffBytes = 4096;

        private readonly long maxBytes;
        private readonly int maxRedirects;
        private readonly TimeSpan timeout;
        private readonly HashSet<string> allowedHosts;
        private readonly Func<string, CancellationToken, Task<IPAddress[]>> resolve;
        private readonly Func<Uri, IPAddress, CancellationToken, Task<PinnedResponse>> send;

        internal SecureMediaDownload(IEnumerable<string> hosts, long maxBytes, int maxRedirects,
            TimeSpan timeout, Func<string, CancellationToken, Task<IPAddress[]>> resolve,
            Func<Uri, IPAddress, CancellationToken, Task<PinnedResponse>> send)
        {
            if (maxBytes <= 0 || maxRedirects < 0 || timeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(maxBytes));
            this.maxBytes = maxBytes;
            this.maxRedirects = maxRedirects;
            this.timeout = timeout;
            this.resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
            this.send = send ?? throw new ArgumentNullException(nameof(send));
            allowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string host in hosts ?? Enumerable.Empty<string>())
            {
                string value = host.Trim().TrimEnd('.');
                if (value.Length == 0) continue;
                if (Uri.CheckHostName(value) == UriHostNameType.Unknown)
                    throw new ArgumentException("Invalid configured media download host.");
                allowedHosts.Add(NormalizeHost(new UriBuilder("https", value).Uri));
            }
        }

        internal static SecureMediaDownload CreateDefault()
        {
            // Trusted host configuration, not a value supplied by the request or the form.
            string configured = Environment.GetEnvironmentVariable("PASSERO_MEDIA_DOWNLOAD_ALLOWED_HOSTS");
            return new SecureMediaDownload((configured ?? "").Split(new[] { ',', ';' },
                StringSplitOptions.RemoveEmptyEntries), DefaultMaxBytes, DefaultMaxRedirects,
                DefaultTimeout, ResolveHostAsync, SendPinnedAsync);
        }

        internal static string NormalizeHost(Uri uri)
        {
            return uri.IdnHost.Trim('[', ']').TrimEnd('.');
        }

        private Uri ValidateUri(string value)
        {
            Uri uri;
            if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || !Uri.TryCreate(value, UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                !string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort ||
                string.IsNullOrEmpty(uri.Host) || uri.HostNameType == UriHostNameType.Unknown || uri.IsLoopback)
                throw new InvalidDataException("Media URL is not permitted.");
            string host = NormalizeHost(uri);
            if (host.IndexOf('%') >= 0 ||
                (uri.HostNameType == UriHostNameType.Dns && host.IndexOf('.') < 0) ||
                host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
                (allowedHosts.Count != 0 && !allowedHosts.Contains(host)))
                throw new InvalidDataException("Media destination is not permitted.");
            return uri;
        }

        internal static bool IsPublicAddress(IPAddress address)
        {
            if (address == null) return false;
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            if (IPAddress.IsLoopback(address)) return false;
            byte[] b = address.GetAddressBytes();
            if (b.Length == 4)
            {
                // Non-routable, special-use, test, multicast and cloud platform addresses.
                return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224 ||
                    (b[0] == 100 && b[1] >= 64 && b[1] <= 127) ||
                    (b[0] == 169 && b[1] == 254) ||
                    (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                    (b[0] == 192 && ((b[1] == 0 && (b[2] == 0 || b[2] == 2)) ||
                        (b[1] == 88 && b[2] == 99) || b[1] == 168)) ||
                    (b[0] == 198 && (b[1] == 18 || b[1] == 19 ||
                        (b[1] == 51 && b[2] == 100))) ||
                    (b[0] == 203 && b[1] == 0 && b[2] == 113) ||
                    (b[0] == 168 && b[1] == 63 && b[2] == 129 && b[3] == 16));
            }
            // Only global-unicast IPv6; exclude special assignment / transition
            // and documentation prefixes. No scoped, mapped-private or NAT64 addresses.
            return b.Length == 16 && address.ScopeId == 0 &&
                (b[0] & 0xe0) == 0x20 &&
                !(b[0] == 0x20 && b[1] == 0x01 &&
                    (b[2] < 2 || (b[2] == 0x0d && b[3] == 0xb8))) &&
                !(b[0] == 0x20 && b[1] == 0x02) &&
                !(b[0] == 0x3f && b[1] == 0xff);
        }

        private static bool IsLocalInterfaceAddress(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                foreach (var item in adapter.GetIPProperties().UnicastAddresses)
                {
                    var local = item.Address;
                    if (local.IsIPv4MappedToIPv6) local = local.MapToIPv4();
                    if (address.Equals(local)) return true;
                }
            return false;
        }

        private static async Task<T> AwaitWithCancellation<T>(Task<T> task, CancellationToken token)
        {
            if (task.IsCompleted) return await task.ConfigureAwait(false);
            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(() => cancelled.TrySetResult(true)))
            {
                if (await Task.WhenAny(task, cancelled.Task).ConfigureAwait(false) != task)
                {
                    // Observe a DNS failure even if the operation was abandoned on timeout.
                    _ = task.ContinueWith(t => { var ignored = t.Exception; },
                        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                    token.ThrowIfCancellationRequested();
                }
            }
            return await task.ConfigureAwait(false);
        }

        private static Task<IPAddress[]> ResolveHostAsync(string host, CancellationToken token)
        {
            return AwaitWithCancellation(Dns.GetHostAddressesAsync(host), token);
        }

        private async Task<IPAddress> ValidateDestinationAsync(Uri uri, CancellationToken token)
        {
            string host = NormalizeHost(uri);
            IPAddress literal;
            IPAddress[] addresses = IPAddress.TryParse(host, out literal)
                ? new[] { literal }
                : await resolve(host, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (addresses == null || addresses.Length == 0 || addresses.Length > 32 ||
                addresses.Any(a => !IsPublicAddress(a) || IsLocalInterfaceAddress(a)))
                throw new InvalidDataException("Media destination address is not permitted.");
            // Every answer has been checked. The transport must connect to this exact
            // address, never resolve the original DNS name a second time.
            return addresses[0].IsIPv4MappedToIPv6 ? addresses[0].MapToIPv4() : addresses[0];
        }

        internal sealed class PinnedResponse : IDisposable
        {
            internal HttpResponseMessage Response { get; }
            private readonly IDisposable owner;
            internal PinnedResponse(HttpResponseMessage response, IDisposable owner = null)
            {
                Response = response ?? throw new ArgumentNullException(nameof(response));
                this.owner = owner;
            }
            public void Dispose()
            {
                try { Response.Dispose(); }
                finally { owner?.Dispose(); }
            }
        }

        internal static Uri GetPinnedRequestUri(Uri uri, IPAddress address)
        {
            return new UriBuilder(uri) { Host = address.ToString(), Fragment = "" }.Uri;
        }

        // Separate client per hop, no cookies, credentials, proxy, decompression or
        // automatic redirect. Use the original hostname for HTTP and TLS validation.
        internal static async Task<PinnedResponse> SendPinnedAsync(Uri uri, IPAddress address, CancellationToken token)
        {
#if NETFRAMEWORK
            // System.Net.Http on .NET Framework delegates to HttpWebRequest:
            // request URI controls ServicePoint/DNS, Host controls remote TLS name.
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                UseDefaultCredentials = false,
                AutomaticDecompression = DecompressionMethods.None,
                MaxResponseHeadersLength = 32
            };
            handler.ServerCertificateCustomValidationCallback = (request, cert, chain, errors) =>
                errors == SslPolicyErrors.None;
            Uri requestUri = GetPinnedRequestUri(uri, address);
#else
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                AutomaticDecompression = DecompressionMethods.None,
                MaxResponseHeadersLength = 32,
                ConnectCallback = async (context, cancellation) =>
                {
                    // Never connect using context.DnsEndPoint.Host.
                    if (context.DnsEndPoint.Port != uri.Port)
                        throw new InvalidDataException("Unexpected media destination port.");
                    var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    try
                    {
                        await socket.ConnectAsync(new IPEndPoint(address, uri.Port), cancellation).ConfigureAwait(false);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch { socket.Dispose(); throw; }
                }
            };
            handler.SslOptions.RemoteCertificateValidationCallback = (sender, cert, chain, errors) =>
                errors == SslPolicyErrors.None;
            Uri requestUri = uri;
#endif
            var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            try
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, requestUri))
                {
                    request.Version = HttpVersion.Version11;
#if !NETFRAMEWORK
                    request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
#endif
                    request.Headers.Host = uri.Authority;
                    request.Headers.ConnectionClose = true;
                    request.Headers.AcceptEncoding.ParseAdd("identity");
                    var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                        .ConfigureAwait(false);
                    return new PinnedResponse(response, client);
                }
            }
            catch { client.Dispose(); throw; }
        }

        internal sealed class Result
        {
            internal string FileName { get; }
            internal string Path { get; }
            internal string ContentType { get; }
            internal long Length { get; }
            internal bool IsImage { get; }
            internal Result(string fileName, string path, string contentType, long length, bool isImage)
            {
                FileName = fileName; Path = path; ContentType = contentType; Length = length; IsImage = isImage;
            }
        }

        internal async Task<Result> DownloadAsync(string url, string outputDirectory, bool allowImage, bool allowVideo,
            CancellationToken cancellation = default(CancellationToken))
        {
            if (!allowImage && !allowVideo) throw new InvalidDataException("No permitted media type.");
            if (!Directory.Exists(outputDirectory)) throw new DirectoryNotFoundException("Media directory unavailable.");
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                deadline.CancelAfter(timeout);
                var token = deadline.Token;
                Uri uri = ValidateUri(url);
                for (int hop = 0; ; hop++)
                {
                    var address = await ValidateDestinationAsync(uri, token).ConfigureAwait(false);
                    using (var transfer = await send(uri, address, token).ConfigureAwait(false))
                    using (token.Register(() => DisposeQuietly(transfer)))
                    {
                        token.ThrowIfCancellationRequested();
                        var response = transfer.Response;
                        int status = (int)response.StatusCode;
                        if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                        {
                            if (hop >= maxRedirects || response.Headers.Location == null)
                                throw new InvalidDataException("Media redirect limit exceeded or location missing.");
                            Uri next = ValidateUri(new Uri(uri, response.Headers.Location).AbsoluteUri);
                            if (uri.Scheme == Uri.UriSchemeHttps && next.Scheme != Uri.UriSchemeHttps)
                                throw new InvalidDataException("Media HTTPS downgrade is not permitted.");
                            uri = next;
                            continue;
                        }
                        if (response.StatusCode != HttpStatusCode.OK || response.Content == null)
                            throw new InvalidDataException("Unexpected media HTTP response.");
                        return await SaveAsync(uri, response, outputDirectory, allowImage, allowVideo, token)
                            .ConfigureAwait(false);
                    }
                }
            }
        }

        private async Task<Result> SaveAsync(Uri uri, HttpResponseMessage response, string directory,
            bool allowImage, bool allowVideo, CancellationToken token)
        {
            var headers = response.Content.Headers;
            string mime = headers.ContentType?.MediaType?.ToLowerInvariant();
            string extension = GetExtension(mime);
            bool image = mime != null && mime.StartsWith("image/", StringComparison.Ordinal);
            if (extension == null || (image ? !allowImage : !allowVideo) ||
                headers.ContentRange != null ||
                headers.ContentEncoding.Any(x => !string.Equals(x, "identity", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Unsupported media content.");
            long? declared = headers.ContentLength;
            if (declared.HasValue && (declared.Value <= 0 || declared.Value > maxBytes))
                throw new InvalidDataException("Media size limit exceeded or empty response.");

            string staging = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "passero-media-" + Guid.NewGuid().ToString("N") + ".download");
            string final = System.IO.Path.Combine(directory, Guid.NewGuid().ToString("N") + extension);
            bool createdStaging = false;
            bool createdFinal = false;
            try
            {
                long total = 0;
                var prefix = new byte[SniffBytes];
                int prefixLength = 0;
                using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (token.Register(() => DisposeQuietly(input)))
                using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {
                    createdStaging = true;
                    var buffer = new byte[81920];
                    while (true)
                    {
                        token.ThrowIfCancellationRequested();
                        int count = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
                        if (count == 0) break;
                        if (count > maxBytes - total) throw new InvalidDataException("Media size limit exceeded.");
                        int take = Math.Min(count, prefix.Length - prefixLength);
                        if (take > 0) { Buffer.BlockCopy(buffer, 0, prefix, prefixLength, take); prefixLength += take; }
                        total += count;
                        await output.WriteAsync(buffer, 0, count, token).ConfigureAwait(false);
                    }
                }
                token.ThrowIfCancellationRequested();
                if (total == 0 || (declared.HasValue && declared.Value != total) ||
                    !MatchesSignature(mime, prefix, prefixLength))
                    throw new InvalidDataException("Media content does not match the declared format or length.");
                // Only expose the canonical extension after size, type and signature checks.
                // CreateNew avoids overwriting any file, even if a random name collides.
                using (var input = new FileStream(staging, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
                using (var output = new FileStream(final, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {
                    createdFinal = true;
                    await input.CopyToAsync(output, 81920, token).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                var result = new Result(GetSafeDisplayName(uri, extension), final, mime, total, image);
                createdFinal = false; // ownership transfers to the form/caller
                return result;
            }
            finally
            {
                if (createdStaging) DeleteTemporary(staging);
                if (createdFinal) DeleteTemporary(final);
            }
        }

        private static string GetSafeDisplayName(Uri uri, string extension)
        {
            // Preserve a useful remote name for the caller, never for a physical
            // output path. Ignore the remote extension and URL query entirely.
            string segment = Uri.UnescapeDataString(uri.Segments.LastOrDefault() ?? "");
            string leaf = segment.Replace('\\', '/').Split('/').LastOrDefault() ?? "";
            int dot = leaf.LastIndexOf('.');
            string name = dot > 0 ? leaf.Substring(0, dot) : leaf;
            string safe = new string(name.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_')
                .Take(100).ToArray());
            return (safe.Length == 0 ? "media" : safe) + extension;
        }

        internal static void DeleteTemporary(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { File.Delete(path); }
            catch (IOException) { System.Diagnostics.Trace.TraceWarning("Passero media temporary file cleanup failed."); }
            catch (UnauthorizedAccessException) { System.Diagnostics.Trace.TraceWarning("Passero media temporary file cleanup denied."); }
        }

        private static void DisposeQuietly(IDisposable value)
        {
            try { value.Dispose(); }
            catch (Exception) { System.Diagnostics.Trace.TraceWarning("Passero media cancellation cleanup failed."); }
        }

        private static string GetExtension(string mime)
        {
            switch (mime)
            {
                case "image/jpeg": return ".jpg";
                case "image/png": return ".png";
                case "image/gif": return ".gif";
                case "image/bmp": return ".bmp";
                case "image/webp": return ".webp";
                case "video/mp4": return ".mp4";
                case "video/webm": return ".webm";
                case "video/quicktime": return ".mov";
                default: return null;
            }
        }

        private static bool Has(byte[] b, int n, int offset, params byte[] expected)
        {
            if (offset < 0 || n - offset < expected.Length) return false;
            for (int i = 0; i < expected.Length; i++)
                if (b[offset + i] != expected[i]) return false;
            return true;
        }

        internal static bool MatchesSignature(string mime, byte[] b, int n)
        {
            switch (mime)
            {
                case "image/jpeg": return Has(b, n, 0, 0xff, 0xd8, 0xff);
                case "image/png": return Has(b, n, 0, 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a);
                case "image/gif": return Has(b, n, 0, 71, 73, 70, 56, 55, 97) || Has(b, n, 0, 71, 73, 70, 56, 57, 97);
                case "image/bmp": return Has(b, n, 0, 66, 77);
                case "image/webp": return Has(b, n, 0, 82, 73, 70, 70) && Has(b, n, 8, 87, 69, 66, 80);
                case "video/mp4":
                case "video/quicktime": return n >= 12 && Has(b, n, 4, 102, 116, 121, 112);
                case "video/webm":
                    if (!Has(b, n, 0, 0x1a, 0x45, 0xdf, 0xa3)) return false;
                    for (int i = 4; i < n - 6; i++)
                        if (Has(b, n, i, 0x42, 0x82, 0x84, 119, 101, 98, 109)) return true;
                    return false;
                default: return false;
            }
        }
    }
}
