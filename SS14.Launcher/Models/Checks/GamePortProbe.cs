// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher.Models.Checks;

/// <summary>
/// Asks the game's port for an answer, in a way that every server of this engine understands and that never becomes a join.
/// </summary>
/// <remarks>
/// <para>The question is the first packet of a join, with a wrong name for the game. The server's network library turns that down at
/// once, before any login, and that refusal is the proof that the port can be reached.</para>
/// <para>Each question that arrives counts as a try in the server's limit, which may be as low as three. So there are at most two, and the
/// second one only goes out if the first got no answer.</para>
/// </remarks>
public static partial class GamePortProbe
{
    public const int MaxQuestions = 2;
    private static readonly TimeSpan WaitForAnswer = TimeSpan.FromSeconds(2.2);

    private const byte Connect = 131;
    private const byte Disconnect = 135;
    private const int HeaderSize = 5;

    // Long enough that the usual refusal is not longer than the question.
    private const string WrongGame = "Gantry connection check, not a join";

    /// <param name="identifier">Eight bytes that the server can write into its log. Without them it gets random ones.</param>
    public static async Task<PortResult> AskAsync(IPEndPoint server, CancellationToken cancel, byte[]? identifier = null)
    {
        using var socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        var question = MakeQuestion(identifier);
        var answer = new byte[2048];
        var sent = 0;
        var wasRefused = false;

        try
        {
            // Only packets from this address get in, and "nobody is listening" is reported to us.
            await socket.ConnectAsync(server, cancel);

            while (sent < MaxQuestions)
            {
                sent++;
                await socket.SendAsync(question, cancel);

                using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                wait.CancelAfter(WaitForAnswer);
                try
                {
                    while (true)
                    {
                        var length = await socket.ReceiveAsync(answer, wait.Token);
                        if (Read(answer.AsSpan(0, length)) is { } result)
                            return result with { Questions = sent };
                    }
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                    // No answer to this one.
                }
                catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionRefused or SocketError.ConnectionReset)
                {
                    wasRefused = true;
                }
            }
        }
        catch (SocketException)
        {
            // This PC has no way to send there, for example without IPv6.
        }

        return new PortResult(wasRefused ? PortState.Refused : PortState.Silent, sent);
    }

    internal static byte[] MakeQuestion(byte[]? identifier = null)
    {
        var name = Encoding.UTF8.GetBytes(WrongGame);
        var payload = new byte[1 + name.Length + 8 + 4];
        payload[0] = (byte)name.Length;
        name.CopyTo(payload, 1);

        // The game puts a hash of the network card there.
        var place = payload.AsSpan(1 + name.Length, 8);
        if (identifier == null)
            RandomNumberGenerator.Fill(place);
        else
            identifier.CopyTo(place);

        return MakePacket(Connect, payload);
    }

    internal static byte[] MakePacket(byte type, ReadOnlySpan<byte> payload)
    {
        var packet = new byte[HeaderSize + payload.Length];
        packet[0] = type;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(3), (ushort)(payload.Length * 8));
        payload.CopyTo(packet.AsSpan(HeaderSize));
        return packet;
    }

    /// <returns>Null if the packet isn't one of the network library.</returns>
    internal static ReadOnlySpan<byte> GetPayload(ReadOnlySpan<byte> packet, byte type)
    {
        if (packet.Length < HeaderSize || packet[0] != type)
            return default;

        var length = (BinaryPrimitives.ReadUInt16LittleEndian(packet[3..]) + 7) / 8;
        return packet.Length < HeaderSize + length ? default : packet.Slice(HeaderSize, length);
    }

    private static PortResult? Read(ReadOnlySpan<byte> packet)
    {
        var payload = GetPayload(packet, Disconnect);
        if (payload.IsEmpty)
            return null;

        // The length of the text comes first, seven bits per byte.
        var start = 0;
        while (start < payload.Length && start < 5 && (payload[start] & 0x80) != 0)
        {
            start++;
        }

        var text = Encoding.UTF8.GetString(payload[Math.Min(start + 1, payload.Length)..]);
        if (text.StartsWith("Server full", StringComparison.Ordinal))
            return new PortResult(PortState.Full, 0);

        if (text.StartsWith("Too many connections from your network", StringComparison.Ordinal))
            return new PortResult(PortState.TooManyFromNetwork, 0);

        if (text.Contains("too many connection attempts", StringComparison.Ordinal))
        {
            var minutes = WaitRegex().Match(text) is { Success: true } match && int.TryParse(match.Groups[1].Value, out var wait) ? wait : 0;
            return new PortResult(PortState.TooManyTries, 0, minutes);
        }

        // Usually "Wrong application identifier!". Any refusal proves the same.
        return new PortResult(PortState.Answered, 0);
    }

    [GeneratedRegex("wait ([0-9]{1,5}) minute")]
    private static partial Regex WaitRegex();
}
