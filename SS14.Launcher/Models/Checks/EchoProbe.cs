// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher.Models.Checks;

/// <summary>
/// The connection test that a server can offer in its <c>/info</c>. CONNECTION_CHECK.md describes both sides.
/// </summary>
/// <param name="SecondPort">Another port with the same test, to compare with. Null if there is none.</param>
public sealed record EchoOffer(int? SecondPort)
{
    /// <summary>
    /// Reads <c>"connection_test": { "version": 1, "second_port": 1213 }</c> from the server's <c>lupine</c> block.
    /// </summary>
    public static EchoOffer? Read(JsonElement lupine)
    {
        if (lupine.ValueKind != JsonValueKind.Object
            || !lupine.TryGetProperty("connection_test", out var test)
            || test.ValueKind != JsonValueKind.Object
            || !test.TryGetProperty("version", out var version)
            || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var number)
            || number != 1)
        {
            return null;
        }

        var hasPort = test.TryGetProperty("second_port", out var port) && port.ValueKind == JsonValueKind.Number;
        return new EchoOffer(hasPort && port.TryGetInt32(out var value) && value is > 0 and <= 65535 ? value : null);
    }
}

/// <summary>What came back from a server's connection test.</summary>
/// <param name="BusySeconds">How long the server's main thread has been stuck, at worst.</param>
public sealed record EchoResult(int Count, List<int> Milliseconds, double BusySeconds);

public static class EchoProbe
{
    internal const byte Question = 136;
    internal const byte Answer = 137;
    internal const byte Hello = 1;
    internal const byte Echo = 2;
    internal const int QuestionSize = 64;
    internal const int AnswerSize = 33;
    internal static ReadOnlySpan<byte> Magic => "GCT1"u8;

    private const int Hellos = 3;
    private const int Echoes = 20;
    private static readonly TimeSpan HelloWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan EchoInterval = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan LastWait = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// Says hello, and if somebody answers, asks twenty questions over three seconds.
    /// </summary>
    /// <param name="onlyHello">Enough to see whether a port can be reached.</param>
    /// <returns>Null if nobody answered the hello.</returns>
    public static async Task<EchoResult?> AskAsync(IPEndPoint server, bool onlyHello, CancellationToken cancel)
    {
        using var socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            await socket.ConnectAsync(server, cancel);
            if (await SayHelloAsync(socket, cancel) is not { } hello)
                return null;

            return onlyHello
                ? new EchoResult(1, [hello.Milliseconds], hello.Busy)
                : await AskManyAsync(socket, hello.Token, hello.Busy, cancel);
        }
        catch (SocketException)
        {
            return null;
        }
    }

    private static async Task<(byte[] Token, int Milliseconds, double Busy)?> SayHelloAsync(Socket socket, CancellationToken cancel)
    {
        var buffer = new byte[2048];
        for (var i = 0; i < Hellos; i++)
        {
            var nonce = RandomNumberGenerator.GetBytes(8);
            var start = Stopwatch.GetTimestamp();
            await socket.SendAsync(MakeQuestion(Hello, nonce, new byte[16], (ushort)i), cancel);

            using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            wait.CancelAfter(HelloWait);
            try
            {
                while (true)
                {
                    var length = await socket.ReceiveAsync(buffer, wait.Token);
                    if (Read(buffer.AsSpan(0, length), Hello, nonce) is { } answer)
                        return (answer.Token, (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds, answer.Busy);
                }
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
            }
        }

        return null;
    }

    private static async Task<EchoResult> AskManyAsync(Socket socket, byte[] token, double busy, CancellationToken cancel)
    {
        var nonce = RandomNumberGenerator.GetBytes(8);
        var sent = new long[Echoes];
        var times = new Dictionary<int, int>();

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var receive = ReceiveAsync();

        for (var i = 0; i < Echoes; i++)
        {
            Volatile.Write(ref sent[i], Stopwatch.GetTimestamp());
            await socket.SendAsync(MakeQuestion(Echo, nonce, token, (ushort)i), cancel);
            await Task.Delay(EchoInterval, cancel);
        }

        await Task.WhenAny(receive, Task.Delay(LastWait, cancel));
        await stop.CancelAsync();
        await receive;
        cancel.ThrowIfCancellationRequested();
        return new EchoResult(Echoes, times.Values.ToList(), busy);

        async Task ReceiveAsync()
        {
            var buffer = new byte[2048];
            try
            {
                while (times.Count < Echoes)
                {
                    var length = await socket.ReceiveAsync(buffer, stop.Token);
                    if (Read(buffer.AsSpan(0, length), Echo, nonce) is not { } answer || answer.Number >= Echoes)
                        continue;

                    times.TryAdd(answer.Number, (int)Stopwatch.GetElapsedTime(Volatile.Read(ref sent[answer.Number])).TotalMilliseconds);
                    busy = Math.Max(busy, answer.Busy);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException)
            {
            }
        }
    }

    internal static byte[] MakeQuestion(byte kind, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> token, ushort number)
    {
        // The rest stays empty. It is there so that no answer is longer than its question.
        var payload = new byte[QuestionSize];
        Magic.CopyTo(payload);
        payload[4] = kind;
        nonce.CopyTo(payload.AsSpan(5));
        token.CopyTo(payload.AsSpan(13));
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(29), number);
        return GamePortProbe.MakePacket(Question, payload);
    }

    private static (byte[] Token, ushort Number, double Busy)? Read(ReadOnlySpan<byte> packet, byte kind, ReadOnlySpan<byte> nonce)
    {
        var payload = GamePortProbe.GetPayload(packet, Answer);
        if (payload.Length != AnswerSize
            || !payload[..4].SequenceEqual(Magic)
            || payload[4] != kind
            || !payload.Slice(5, 8).SequenceEqual(nonce))
        {
            return null;
        }

        return (
            payload.Slice(13, 16).ToArray(),
            BinaryPrimitives.ReadUInt16LittleEndian(payload[29..]),
            BinaryPrimitives.ReadUInt16LittleEndian(payload[31..]) / 10.0);
    }
}
