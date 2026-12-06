using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace AkisLink.Core.Engine;

public sealed record NetworkDoctorReport(
    bool HttpsOk,
    long AvgLatencyMs,
    long MinLatencyMs,
    long MaxLatencyMs,
    long JitterMs,
    bool UdpOk,
    long UdpLatencyMs,
    string UdpDetail,
    string HttpsDetail);

/// <summary>
/// Built-in Network Doctor: measures multi-sample HTTPS latency + jitter and runs an RFC 5389
/// STUN UDP Binding probe (zero dependencies) to verify gaming & voice UDP reachability.
/// </summary>
public static class NetworkDoctor
{
    private const ushort StunBindingRequest = 0x0001;
    private const ushort StunBindingSuccess = 0x0101;
    private const uint StunMagicCookie = 0x2112A442;
    private const ushort AttrMappedAddress = 0x0001;
    private const ushort AttrXorMappedAddress = 0x0020;

    public static byte[] BuildStunBindingRequest(out byte[] transactionId)
    {
        transactionId = RandomNumberGenerator.GetBytes(12);
        byte[] packet = new byte[20];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0, 2), StunBindingRequest);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), 0);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4, 4), StunMagicCookie);
        transactionId.CopyTo(packet.AsSpan(8, 12));
        return packet;
    }

    public static bool TryParseStunBindingResponse(ReadOnlySpan<byte> response, ReadOnlySpan<byte> expectedTxId, out string mappedEndpoint)
    {
        mappedEndpoint = "";
        if (response.Length < 20) return false;
        ushort msgType = BinaryPrimitives.ReadUInt16BigEndian(response.Slice(0, 2));
        ushort msgLen = BinaryPrimitives.ReadUInt16BigEndian(response.Slice(2, 2));
        uint cookie = BinaryPrimitives.ReadUInt32BigEndian(response.Slice(4, 4));
        if (msgType != StunBindingSuccess || cookie != StunMagicCookie) return false;
        if (!response.Slice(8, 12).SequenceEqual(expectedTxId)) return false;
        if (20 + msgLen > response.Length) return false;

        int pos = 20;
        int end = 20 + msgLen;
        while (pos + 4 <= end)
        {
            ushort attrType = BinaryPrimitives.ReadUInt16BigEndian(response.Slice(pos, 2));
            ushort attrLen = BinaryPrimitives.ReadUInt16BigEndian(response.Slice(pos + 2, 2));
            pos += 4;
            if (pos + attrLen > end) break;
            var val = response.Slice(pos, attrLen);
            if (attrType == AttrXorMappedAddress && attrLen >= 8)
            {
                byte family = val[1];
                ushort xPort = BinaryPrimitives.ReadUInt16BigEndian(val.Slice(2, 2));
                int port = xPort ^ (int)(StunMagicCookie >> 16);
                if (family == 0x01 && attrLen >= 8)
                {
                    uint xIp = BinaryPrimitives.ReadUInt32BigEndian(val.Slice(4, 4));
                    byte[] ipBytes = new byte[4];
                    BinaryPrimitives.WriteUInt32BigEndian(ipBytes, xIp ^ StunMagicCookie);
                    mappedEndpoint = $"{new IPAddress(ipBytes)}:{port}";
                    return true;
                }
                if (family == 0x02 && attrLen >= 20)
                {
                    byte[] mask = new byte[16];
                    BinaryPrimitives.WriteUInt32BigEndian(mask.AsSpan(0, 4), StunMagicCookie);
                    expectedTxId.CopyTo(mask.AsSpan(4, 12));
                    byte[] ipBytes = new byte[16];
                    for (int i = 0; i < 16; i++) ipBytes[i] = (byte)(val[4 + i] ^ mask[i]);
                    mappedEndpoint = $"[{new IPAddress(ipBytes)}]:{port}";
                    return true;
                }
            }
            else if (attrType == AttrMappedAddress && attrLen >= 8)
            {
                byte family = val[1];
                int port = BinaryPrimitives.ReadUInt16BigEndian(val.Slice(2, 2));
                if (family == 0x01 && attrLen >= 8)
                {
                    mappedEndpoint = $"{new IPAddress(val.Slice(4, 4))}:{port}";
                    return true;
                }
            }
            pos += (attrLen + 3) & ~3; // 4-byte STUN attribute alignment
        }
        return true; // Valid STUN success even without a parsed address attribute
    }

    public static async Task<(bool Ok, long LatencyMs, string Detail)> ProbeStunUdpAsync(
        string host,
        int port,
        int timeoutMs = 2500,
        CancellationToken ct = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);
            var token = timeoutCts.Token;

            var addresses = await Dns.GetHostAddressesAsync(host, token).ConfigureAwait(false);
            var targetIp = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                           ?? addresses.FirstOrDefault();
            if (targetIp == null) return (false, -1, "DNS_FAILED");

            using var udp = new UdpClient(targetIp.AddressFamily);
            byte[] req = BuildStunBindingRequest(out byte[] txId);
            var ep = new IPEndPoint(targetIp, port);

            var sw = Stopwatch.StartNew();
            await udp.SendAsync(req, ep, token).ConfigureAwait(false);
            var recv = await udp.ReceiveAsync(token).ConfigureAwait(false);
            sw.Stop();

            if (TryParseStunBindingResponse(recv.Buffer, txId, out string mapped))
            {
                return (true, sw.ElapsedMilliseconds, string.IsNullOrEmpty(mapped) ? "STUN OK" : $"UDP OK ({(mapped.Contains(':') && mapped.StartsWith('[') ? "IPv6" : "IPv4")})");
            }
            return (false, -1, "STUN_INVALID_REPLY");
        }
        catch (OperationCanceledException)
        {
            return (false, -1, "UDP_TIMEOUT");
        }
        catch (Exception ex)
        {
            return (false, -1, ex.GetType().Name);
        }
    }

    public static async Task<NetworkDoctorReport> RunFullCheckAsync(string? httpProxyHostPort = null, CancellationToken ct = default)
    {
        var samples = new List<long>(3);
        string httpsDetail = "";
        using var handler = new SocketsHttpHandler
        {
            UseProxy = !string.IsNullOrWhiteSpace(httpProxyHostPort),
            Proxy = !string.IsNullOrWhiteSpace(httpProxyHostPort) ? new WebProxy($"http://{httpProxyHostPort}") : null,
            ConnectTimeout = TimeSpan.FromSeconds(4)
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };

        // Warm up DNS + TLS once so cold handshake latency does not distort steady-state jitter across the 3 samples.
        try
        {
            using var warm = await http.GetAsync("https://www.gstatic.com/generate_204", ct).ConfigureAwait(false);
        }
        catch { }

        for (int i = 0; i < 3; i++)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                using var resp = await http.GetAsync("https://www.gstatic.com/generate_204", ct).ConfigureAwait(false);
                sw.Stop();
                if ((int)resp.StatusCode == 204)
                {
                    samples.Add(sw.ElapsedMilliseconds);
                }
                else
                {
                    httpsDetail = $"HTTP {(int)resp.StatusCode}";
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                httpsDetail = ex.GetType().Name;
            }
        }

        bool httpsOk = samples.Count > 0;
        long avg = httpsOk ? (long)samples.Average() : -1;
        long min = httpsOk ? samples.Min() : -1;
        long max = httpsOk ? samples.Max() : -1;
        long jitter = 0;
        if (samples.Count >= 2)
        {
            long sumDiff = 0;
            for (int i = 1; i < samples.Count; i++) sumDiff += Math.Abs(samples[i] - samples[i - 1]);
            jitter = sumDiff / (samples.Count - 1);
        }
        if (httpsOk) httpsDetail = $"{samples.Count}/3 passed";

        // UDP check applies to TUN mode (HTTP System Proxy mode only carries TCP/HTTP)
        if (!string.IsNullOrWhiteSpace(httpProxyHostPort))
        {
            return new NetworkDoctorReport(httpsOk, avg, min, max, jitter, false, -1, "TCP-only (System Proxy mode)", httpsDetail);
        }

        var udp = await ProbeStunUdpAsync("stun.cloudflare.com", 3478, 2500, ct).ConfigureAwait(false);
        if (!udp.Ok)
        {
            udp = await ProbeStunUdpAsync("stun.l.google.com", 19302, 2500, ct).ConfigureAwait(false);
        }

        return new NetworkDoctorReport(httpsOk, avg, min, max, jitter, udp.Ok, udp.LatencyMs, udp.Detail, httpsDetail);
    }
}
