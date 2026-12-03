using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace ForgeLauncher.Core.Query;

public sealed record PingResult(IPEndPoint Endpoint, int PingMs, A2SInfo Info);

/// <summary>
/// Pings thousands of servers quickly from one UDP socket: sends A2S_INFO at a fixed rate,
/// answers challenges, and reports each reply as it arrives.
/// </summary>
public sealed class A2SPinger
{
    /// <summary>Requests sent per second. Too high and home routers start dropping replies.</summary>
    public int RatePerSecond { get; init; } = 400;

    /// <summary>How long to keep listening after the last request is sent.</summary>
    public TimeSpan ReplyTimeout { get; init; } = TimeSpan.FromSeconds(2.5);

    private sealed class Pending
    {
        public long SentTicks;
        public int? PingMs;
        public bool Done;
    }

    public async Task PingAllAsync(
        IReadOnlyList<IPEndPoint> endpoints,
        Action<PingResult> onResult,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (endpoints.Count == 0) return;

        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Any, 0));
        socket.ReceiveBufferSize = 4 * 1024 * 1024;
        if (OperatingSystem.IsWindows())
        {
            // SIO_UDP_CONNRESET off: otherwise one dead server's ICMP reply breaks ReceiveFrom on Windows.
            const int sioUdpConnReset = unchecked((int)0x9800000C);
            socket.IOControl(sioUdpConnReset, new byte[] { 0, 0, 0, 0 }, null);
        }

        var pending = new ConcurrentDictionary<IPEndPoint, Pending>();
        using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var receiveTask = Task.Run(() => ReceiveLoopAsync(socket, pending, onResult, receiveCts.Token), CancellationToken.None);

        var request = A2SProtocol.BuildInfoRequest();
        var batch = Math.Max(1, RatePerSecond / 50); // send in 20ms slices
        var sent = 0;
        try
        {
            foreach (var ep in endpoints)
            {
                ct.ThrowIfCancellationRequested();
                if (ep.AddressFamily != AddressFamily.InterNetwork) continue;
                if (!pending.TryAdd(ep, new Pending { SentTicks = Stopwatch.GetTimestamp() })) continue;

                try
                {
                    await socket.SendToAsync(request, SocketFlags.None, ep, ct).ConfigureAwait(false);
                }
                catch (SocketException)
                {
                    // Unroutable address etc. Skip it.
                }

                sent++;
                if (sent % batch == 0)
                {
                    progress?.Report(sent / (double)endpoints.Count);
                    await Task.Delay(20, ct).ConfigureAwait(false);
                }
            }

            progress?.Report(1.0);
            await Task.Delay(ReplyTimeout, ct).ConfigureAwait(false);
        }
        finally
        {
            receiveCts.Cancel();
            try { await receiveTask.ConfigureAwait(false); } catch { /* shutting down */ }
        }
    }

    private static async Task ReceiveLoopAsync(
        Socket socket,
        ConcurrentDictionary<IPEndPoint, Pending> pending,
        Action<PingResult> onResult,
        CancellationToken ct)
    {
        var buffer = new byte[65535];
        EndPoint any = new IPEndPoint(IPAddress.Any, 0);

        while (!ct.IsCancellationRequested)
        {
            SocketReceiveFromResult result;
            try
            {
                result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, any, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException)
            {
                continue;
            }

            if (result.RemoteEndPoint is not IPEndPoint from) continue;
            if (!pending.TryGetValue(from, out var state) || state.Done) continue;

            var now = Stopwatch.GetTimestamp();
            state.PingMs ??= (int)Stopwatch.GetElapsedTime(state.SentTicks, now).TotalMilliseconds;

            var data = buffer.AsSpan(0, result.ReceivedBytes);
            if (data.Length < 5 || data[0] != 0xFF || data[1] != 0xFF || data[2] != 0xFF || data[3] != 0xFF)
                continue; // split info replies are rare; ignore them here

            var message = data[4..];
            if (A2SProtocol.TryParseChallenge(message, out var challenge))
            {
                try
                {
                    await socket.SendToAsync(A2SProtocol.BuildInfoRequest(challenge), SocketFlags.None, from, ct)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is SocketException or OperationCanceledException)
                {
                }
                continue;
            }

            if (message[0] != A2SProtocol.InfoResponse) continue;

            A2SInfo info;
            try
            {
                info = A2SProtocol.ParseInfo(message);
            }
            catch (A2SException)
            {
                continue;
            }

            state.Done = true;
            try
            {
                onResult(new PingResult(from, state.PingMs ?? 0, info));
            }
            catch
            {
                // Never let a consumer bug kill the receive loop.
            }
        }
    }
}
