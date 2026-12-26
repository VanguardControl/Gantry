// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SS14.Launcher.Models.Checks;

namespace SS14.Launcher.Tests;

/// <summary>
/// A server on this PC with real sockets and faults on demand. The web port and the game port have the same number, as usual.
/// </summary>
internal sealed class FakeGameServer : IDisposable
{
    public const string WrongGame = "Wrong application identifier!";

    private readonly CancellationTokenSource _stop = new();
    private readonly TcpListener _web;
    private readonly Socket _game;
    private readonly Socket? _second;
    private readonly byte[] _token = RandomNumberGenerator.GetBytes(16);

    /// <summary>False lets the web port take connections and never answer.</summary>
    public bool AnswersWeb { get; init; } = true;

    public string Status { get; init; } = "200 OK";
    public string? Info { get; init; }
    public TimeSpan StatusDelay { get; init; }
    public TimeSpan ClockOff { get; init; }

    /// <summary>False cuts every request for the file channel off, as some security programs do.</summary>
    public bool AnswersFiles { get; init; } = true;

    public string FilesStatus { get; init; } = "400 Bad Request";

    /// <summary>What the game port answers to the first packet of a join. Null keeps it silent.</summary>
    public string? Refusal { get; init; } = WrongGame;

    /// <summary>Whether the server has the connection test, on both ports.</summary>
    public bool HasEcho { get; init; }

    /// <summary>Whether the game port stays silent for the connection test too.</summary>
    public bool IsGamePortDead { get; init; }

    /// <summary>Every packet whose number divides evenly by this is lost. 0 loses none.</summary>
    public int LoseEvery { get; init; }

    public ushort BusyTenths { get; init; }

    public readonly ConcurrentQueue<string> Requests = new();
    public readonly ConcurrentQueue<byte[]> Questions = new();
    public readonly ConcurrentQueue<int> AnswerSizes = new();

    public int Port { get; }
    public string Address => $"ss14://127.0.0.1:{Port}";
    public string WebAddress => $"http://127.0.0.1:{Port}/";

    /// <param name="hasWeb">False leaves the web port closed.</param>
    /// <param name="hasGame">False leaves the game port closed.</param>
    public FakeGameServer(bool hasWeb = true, bool hasGame = true)
    {
        (_web, _game) = Bind();
        Port = ((IPEndPoint)_web.LocalEndpoint).Port;

        _second = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _second.Bind(new IPEndPoint(IPAddress.Loopback, 0));

        if (hasWeb)
            _ = AcceptAsync();
        else
            _web.Stop();

        if (hasGame)
            _ = AnswerAsync(_game, isSecond: false);
        else
            _game.Dispose();

        _ = AnswerAsync(_second, isSecond: true);
    }

    private static (TcpListener, Socket) Bind()
    {
        while (true)
        {
            var web = new TcpListener(IPAddress.Loopback, 0);
            web.Start();
            var game = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                game.Bind(web.LocalEndpoint);
                return (web, game);
            }
            catch (SocketException)
            {
                game.Dispose();
                web.Stop();
            }
        }
    }

    // ---- Web ----

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _web.AcceptTcpClientAsync(_stop.Token);
                _ = ServeAsync(client);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                var buffer = new byte[8192];
                var length = 0;
                while (!Encoding.ASCII.GetString(buffer, 0, length).Contains("\r\n\r\n"))
                {
                    var read = await stream.ReadAsync(buffer.AsMemory(length), _stop.Token);
                    if (read == 0)
                        return;
                    length += read;
                }

                var request = Encoding.ASCII.GetString(buffer, 0, length);
                var path = request.Split(' ')[1];
                Requests.Enqueue(path);
                if (!AnswersWeb)
                    await Task.Delay(Timeout.Infinite, _stop.Token);

                var status = Status;
                var body = "{}";
                switch (path)
                {
                    case "/rt_transfer_init":
                        if (!AnswersFiles)
                            return;
                        status = FilesStatus;
                        break;

                    case "/status":
                        await Task.Delay(StatusDelay, _stop.Token);
                        break;

                    case "/info":
                        body = Info ?? MakeInfo();
                        break;
                }

                var answer = $"HTTP/1.1 {status}\r\nDate: {DateTimeOffset.UtcNow + ClockOff:R}\r\nContent-Type: application/json\r\n"
                             + $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
                await stream.WriteAsync(Encoding.UTF8.GetBytes(answer), _stop.Token);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or System.IO.IOException or SocketException or ObjectDisposedException)
        {
        }
    }

    private string MakeInfo()
    {
        var test = HasEcho
            ? $$"""
              , "connection_test": { "version": 1, "second_port": {{((IPEndPoint)_second!.LocalEndPoint!).Port}} }
              """
            : "";
        return $$"""
            { "auth": { "mode": 0, "public_key": "" }, "build": { "engine_version": "299.2.4", "version": "1", "fork_id": "test" },
              "lupine": { "build": "lupine-299.2.4-1", "protocol": 1, "min_protocol": 1 {{test}} } }
            """;
    }

    // ---- The game port ----

    private async Task AnswerAsync(Socket socket, bool isSecond)
    {
        var buffer = new byte[2048];
        var count = 0;
        while (true)
        {
            try
            {
                var received = await socket.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0), _stop.Token);
                var question = buffer.AsSpan(0, received.ReceivedBytes).ToArray();
                if (!isSecond)
                    Questions.Enqueue(question);

                count++;
                if ((!isSecond && IsGamePortDead) || (LoseEvery > 0 && count % LoseEvery == 0))
                    continue;

                if (Answer(question, isSecond) is not { } answer)
                    continue;

                AnswerSizes.Enqueue(answer.Length - question.Length);
                await socket.SendToAsync(answer, received.RemoteEndPoint, _stop.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                // Windows reports here that an earlier asker is gone.
            }
        }
    }

    private byte[]? Answer(byte[] question, bool isSecond)
    {
        // The first packet of a join, and the refusal, as in NetPeer.Internal.cs of the engine.
        if (question[0] == 131)
        {
            if (isSecond || Refusal == null)
                return null;

            var text = Encoding.UTF8.GetBytes(Refusal);
            List<byte> payload = [];
            var length = text.Length;
            while (length >= 0x80)
            {
                payload.Add((byte)(length | 0x80));
                length >>= 7;
            }

            payload.Add((byte)length);
            return GamePortProbe.MakePacket(135, payload.Concat(text).ToArray());
        }

        if (question[0] != EchoProbe.Question || !HasEcho)
            return null;

        var asked = GamePortProbe.GetPayload(question, EchoProbe.Question);
        if (asked[4] == EchoProbe.Echo && !asked.Slice(13, 16).SequenceEqual(_token))
            return null;

        var answer = asked[..EchoProbe.AnswerSize].ToArray();
        _token.CopyTo(answer, 13);
        answer[31] = (byte)BusyTenths;
        answer[32] = (byte)(BusyTenths >> 8);
        return GamePortProbe.MakePacket(EchoProbe.Answer, answer);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _web.Stop();
        _game.Dispose();
        _second?.Dispose();
        _stop.Dispose();
    }
}
