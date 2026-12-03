using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace ForgeLauncher.Core.Query;

/// <summary>One-off A2S queries against a single server (details panel, direct connect).</summary>
public sealed class A2SClient
{
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(3);

    public async Task<(A2SInfo Info, int PingMs)> QueryInfoAsync(IPEndPoint endpoint, CancellationToken ct = default)
    {
        using var socket = CreateSocket(endpoint);
        var sw = Stopwatch.StartNew();
        var message = await RequestAsync(socket, A2SProtocol.BuildInfoRequest(), ct).ConfigureAwait(false);
        var ping = (int)sw.ElapsedMilliseconds;

        if (A2SProtocol.TryParseChallenge(message, out var challenge))
            message = await RequestAsync(socket, A2SProtocol.BuildInfoRequest(challenge), ct).ConfigureAwait(false);

        return (A2SProtocol.ParseInfo(message), ping);
    }

    public async Task<IReadOnlyList<KeyValuePair<byte[], byte[]>>> QueryRulesAsync(IPEndPoint endpoint, CancellationToken ct = default)
    {
        using var socket = CreateSocket(endpoint);
        var message = await RequestAsync(socket, A2SProtocol.BuildRulesRequest(), ct).ConfigureAwait(false);
        if (A2SProtocol.TryParseChallenge(message, out var challenge))
            message = await RequestAsync(socket, A2SProtocol.BuildRulesRequest(challenge), ct).ConfigureAwait(false);
        return A2SProtocol.ParseRules(message);
    }

    public async Task<IReadOnlyList<A2SPlayer>> QueryPlayersAsync(IPEndPoint endpoint, CancellationToken ct = default)
    {
        using var socket = CreateSocket(endpoint);
        var message = await RequestAsync(socket, A2SProtocol.BuildPlayersRequest(), ct).ConfigureAwait(false);
        if (A2SProtocol.TryParseChallenge(message, out var challenge))
            message = await RequestAsync(socket, A2SProtocol.BuildPlayersRequest(challenge), ct).ConfigureAwait(false);
        return A2SProtocol.ParsePlayers(message);
    }

    public async Task<DayZRules> QueryDayZRulesAsync(IPEndPoint endpoint, CancellationToken ct = default)
        => DayZRulesDecoder.Decode(await QueryRulesAsync(endpoint, ct).ConfigureAwait(false));

    private static Socket CreateSocket(IPEndPoint endpoint)
    {
        var socket = new Socket(endpoint.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        socket.Connect(endpoint);
        return socket;
    }

    private async Task<byte[]> RequestAsync(Socket socket, byte[] request, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);

        await socket.SendAsync(request, SocketFlags.None, timeout.Token).ConfigureAwait(false);

        var assembler = new SplitPacketAssembler();
        var buffer = new byte[65535];
        try
        {
            while (true)
            {
                var read = await socket.ReceiveAsync(buffer, SocketFlags.None, timeout.Token).ConfigureAwait(false);
                var message = assembler.Feed(buffer.AsSpan(0, read));
                if (message is not null) return message;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("Server did not respond");
        }
        catch (SocketException ex)
        {
            throw new TimeoutException($"Server unreachable ({ex.SocketErrorCode})");
        }
    }
}
