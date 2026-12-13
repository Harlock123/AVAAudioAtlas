using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace AudioAtlas.Core;

/// <summary>
/// Station logos, downloaded once per address into the cache folder. Logo addresses are community
/// supplied, so downloads only connect to public internet addresses (checked at every connection,
/// redirects included), take at most 1 MB and 10 seconds, and must start like an image. A logo that
/// can't be had is simply not shown.
/// </summary>
public sealed class Favicons
{
    public const int MaximumBytes = 1 << 20;

    private readonly HttpClient _http;
    private readonly string _folder;
    private readonly Dictionary<string, Task<byte[]?>> _pending = [];

    public Favicons(string folder, HttpClient? http = null)
    {
        _folder = folder;
        _http = http ?? CreateClient();
    }

    public static Favicons Default => new(Path.Combine(AtlasPaths.CacheFolder, "logos"));

    /// <summary>The logo's bytes (PNG, JPEG, GIF, WebP, BMP or ICO), from the cache or the network; null when there's none to be had.</summary>
    public Task<byte[]?> GetAsync(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !PlaylistFiles.IsUrl(url)) return Task.FromResult<byte[]?>(null);
        lock (_pending)
        {
            if (_pending.TryGetValue(url, out var running)) return running;
            var task = FetchAsync(url);
            _pending[url] = task;
            return task;
        }
    }

    private async Task<byte[]?> FetchAsync(string url)
    {
        var file = Path.Combine(_folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32]);
        try
        {
            if (File.Exists(file))
            {
                var cached = await File.ReadAllBytesAsync(file);
                return cached.Length == 0 ? null : LooksLikeImage(cached) ? cached : null; // empty: known to have none
            }
        }
        catch (IOException) { }

        byte[]? data = null;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.IsSuccessStatusCode && response.Content.Headers.ContentLength is null or <= MaximumBytes)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                var buffer = new MemoryStream();
                var chunk = new byte[16384];
                int n;
                while ((n = await stream.ReadAsync(chunk, timeout.Token)) > 0)
                {
                    buffer.Write(chunk, 0, n);
                    if (buffer.Length > MaximumBytes) break;
                }
                if (buffer.Length <= MaximumBytes && LooksLikeImage(buffer.GetBuffer().AsSpan(0, (int)buffer.Length))) data = buffer.ToArray();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            return null; // perhaps the network: try again next time
        }

        try
        {
            Directory.CreateDirectory(_folder);
            await File.WriteAllBytesAsync(file, data ?? []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return data;
    }

    /// <summary>PNG, JPEG, GIF, WebP, BMP or ICO, by their first bytes (an HTML error page is none of them).</summary>
    public static bool LooksLikeImage(ReadOnlySpan<byte> b) =>
        b.Length > 12 && (
            b.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])
            || b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])
            || b.StartsWith("GIF8"u8)
            || (b.StartsWith("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8))
            || b.StartsWith("BM"u8)
            || b.StartsWith((ReadOnlySpan<byte>)[0, 0, 1, 0]));

    /// <summary>True for an address on the public internet (not this computer, the local network, or reserved ranges).</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)) return false;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] is 0 or 10 or 127 or >= 224
                     || (b[0] == 100 && b[1] is >= 64 and <= 127)   // carrier-grade NAT
                     || (b[0] == 169 && b[1] == 254)                 // link-local
                     || (b[0] == 172 && b[1] is >= 16 and <= 31)
                     || (b[0] == 192 && b[1] == 168)
                     || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2)
                     || (b[0] == 198 && b[1] is 18 or 19)            // benchmarking (and fake-IP proxies)
                     || (b[0] == 198 && b[1] == 51 && b[2] == 100)
                     || (b[0] == 203 && b[1] == 0 && b[2] == 113));
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            return !(address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast
                     || (b[0] & 0xFE) == 0xFC                        // unique local
                     || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8)); // documentation
        }
        return false;
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(6),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            UseProxy = false, // the address check below must see where it really connects
            ConnectCallback = async (context, ct) =>
            {
                var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
                var target = addresses.FirstOrDefault(IsPublic) ?? throw new HttpRequestException($"{context.DnsEndPoint.Host} isn't on the public internet.");
                if (addresses.Any(a => !IsPublic(a))) throw new HttpRequestException($"{context.DnsEndPoint.Host} also points inside a private network.");
                var socket = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(target, context.DnsEndPoint.Port), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(AppInfo.Name, AppInfo.Version));
        return client;
    }
}
