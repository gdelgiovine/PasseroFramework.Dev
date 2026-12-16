using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Passero.Framework.Controls;

internal static class Program
{
    private static int Main()
    {
        try
        {
            RunAsync().GetAwaiter().GetResult();
            Console.WriteLine("PASS: media pinned HTTP transport (loopback only)");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL: media pinned HTTP transport: " + ex);
            return 1;
        }
    }

    private static async Task RunAsync()
    {
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                // This host must never resolve. The transport is tested directly,
                // using loopback solely inside this isolated test. Production
                // DownloadAsync rejects loopback before calling the transport.
                var uri = new Uri("http://media-pinning.invalid:" + port + "/media?case=local");
                Task<string> receive = ReceiveAsync(listener, deadline.Token);
                using (deadline.Token.Register(() => listener.Stop()))
                using (var transfer = await SecureMediaDownload.SendPinnedAsync(uri, IPAddress.Loopback, deadline.Token))
                {
                    if (transfer.Response.StatusCode != HttpStatusCode.Redirect)
                        throw new InvalidOperationException("Transport followed a redirect or returned an unexpected status.");
                    string request = await receive;
                    if (!request.StartsWith("GET /media?case=local HTTP/1.1\r\n", StringComparison.Ordinal))
                        throw new InvalidOperationException("Original HTTP request path was not preserved.");
                    if (request.IndexOf("\r\nHost: media-pinning.invalid:" + port + "\r\n", StringComparison.OrdinalIgnoreCase) < 0)
                        throw new InvalidOperationException("Original Host header was not preserved.");
                    if (request.IndexOf("\r\nAuthorization:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        request.IndexOf("\r\nCookie:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        request.IndexOf("\r\nProxy-Authorization:", StringComparison.OrdinalIgnoreCase) >= 0)
                        throw new InvalidOperationException("Unexpected credentials were sent.");
                    Console.WriteLine("PASS: exact IP connection, original Host, no credentials, no automatic redirect");
                }
            }
            finally { listener.Stop(); }
        }
    }

    private static async Task<string> ReceiveAsync(TcpListener listener, CancellationToken token)
    {
        using (var peer = await listener.AcceptTcpClientAsync())
        using (token.Register(() => peer.Close()))
        using (var stream = peer.GetStream())
        {
            var request = new StringBuilder();
            var buffer = new byte[1024];
            while (true)
            {
                int count = await stream.ReadAsync(buffer, 0, buffer.Length, token);
                if (count == 0) throw new EndOfStreamException();
                request.Append(Encoding.ASCII.GetString(buffer, 0, count));
                if (request.Length > 16384) throw new InvalidDataException("Unexpected request size.");
                if (request.ToString().Contains("\r\n\r\n")) break;
            }
            byte[] response = Encoding.ASCII.GetBytes("HTTP/1.1 302 Found\r\nLocation: http://redirect-must-not-resolve.invalid/\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(response, 0, response.Length, token);
            return request.ToString();
        }
    }
}
