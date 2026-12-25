// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NSec.Cryptography;
using SS14.Launcher.Models.Lupine;

namespace Gantry.ReleaseTool;

/// <summary>
/// The commands around the client list. Every list they write is read back and checked with the launcher's own code.
/// </summary>
public static class ClientListCommands
{
    public const string KeyVariable = "LUPINE_SIGNING_KEY";

    public static void Run(string command, Options options, TextWriter output, Func<string, string?> env)
    {
        var publicKey = LupineKey.Load(options.Require("public"))
                        ?? throw new ToolException("There is no public key in the launcher yet, only the placeholder. See \"Keys\" in RELEASING.md.");

        if (command == "check")
        {
            Check(options, publicKey, output);
            return;
        }

        using var key = ReadPrivateKey(env(KeyVariable), publicKey);
        var live = ReadLive(options, publicKey);
        var next = live?.Next() ?? ClientList.CreateFirst();
        var build = options.Get("build");

        switch (command)
        {
            case "add-build":
                if (!int.TryParse(options.Require("protocol"), CultureInfo.InvariantCulture, out var protocol))
                    throw new ToolException("--protocol is not a number.");

                next.Add(options.Require("build"), protocol, options.Get("fixes"), options.Require("zips"), key);
                break;

            case "withdraw":
                next.Withdraw(options.Require("build"), options.Get("replacement"));
                break;
        }

        var file = next.Sign(key);
        var written = ClientList.Read(file, publicKey);
        written.CheckFollows(live);

        if (command == "add-build")
            written.CheckZips(build!, options.Require("zips"), publicKey);
        else if (command == "withdraw" && written.WhatPlayersGet(build!) != options.Get("replacement"))
            throw new ToolException("The launcher would not do what was asked for. Nothing was written.");

        File.WriteAllBytes(options.Require("out"), file);
        written.Print(output);
    }

    private static void Check(Options options, PublicKey publicKey, TextWriter output)
    {
        var list = ClientList.Read(File.ReadAllBytes(options.Require("list")), publicKey);
        list.Print(output);

        if (options.Get("live") != null || options.Get("first") != null)
            list.CheckFollows(ReadLive(options, publicKey));

        if (options.Get("zips") is { } zips)
            list.CheckZips(options.Require("build"), zips, publicKey);

        if (options.Get("min-days") is { } minDays
            && list.Expires < DateTimeOffset.UtcNow.AddDays(int.Parse(minDays, CultureInfo.InvariantCulture)))
        {
            throw new ToolException(
                $"The client list expires on {list.Expires:yyyy-MM-dd}. Run the workflow \"Client Release\" with the action \"renew\".");
        }

        output.WriteLine("The list is fine.");
    }

    private static ClientList? ReadLive(Options options, PublicKey publicKey)
    {
        var path = options.Get("live");
        var first = options.Get("first") == "yes";

        // Without this, a failed download would start over at 1 and drop every build.
        if (path == null == !first)
            throw new ToolException("Give either the current list with --live, or --first yes if there has never been one.");

        return path == null ? null : ClientList.Read(File.ReadAllBytes(path), publicKey);
    }

    private static Key ReadPrivateKey(string? text, PublicKey publicKey)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ToolException(
                $"There is no signing key. Add the secret {KeyVariable} to the environment \"release\" on GitHub. See \"Keys\" in RELEASING.md.");
        }

        var pem = Encoding.UTF8.GetBytes(text.Replace("\r", "").Trim() + "\n");
        Key? key;
        try
        {
            // Never put the content into a message, it ends up in a log.
            if (!Key.TryImport(SignatureAlgorithm.Ed25519, pem, KeyBlobFormat.PkixPrivateKeyText, out key) || key == null)
                throw new ToolException($"{KeyVariable} is not a private key. It has to be the whole PRIVATE file, with the BEGIN and END lines.");
        }
        catch (FormatException)
        {
            throw new ToolException($"{KeyVariable} is not a private key. It has to be the whole PRIVATE file, with the BEGIN and END lines.");
        }

        if (key.PublicKey.Export(KeyBlobFormat.RawPublicKey).SequenceEqual(publicKey.Export(KeyBlobFormat.RawPublicKey)))
            return key;

        key.Dispose();
        throw new ToolException($"{KeyVariable} doesn't belong to the public key in the launcher, so players could not use the result.");
    }
}
