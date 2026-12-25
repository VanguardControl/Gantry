// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NSec.Cryptography;
using SS14.Launcher.Models.Lupine;

namespace Gantry.ReleaseTool;

/// <summary>
/// Makes a key pair on the PC of the person who will keep it. The private key goes into one file and is never printed.
/// </summary>
public static class KeyMaker
{
    private static readonly string[] SyncedFolders = ["OneDrive", "Dropbox", "Google Drive", "iCloud", "Nextcloud"];

    /// <param name="kind">"client" or "launcher".</param>
    /// <param name="folder">An existing folder outside of any repository, best on an encrypted stick.</param>
    /// <param name="output">Where the public key and the instructions are printed.</param>
    /// <param name="env">Looks up an environment variable.</param>
    public static void Run(string kind, string folder, TextWriter output, Func<string, string?> env)
    {
        if (kind is not ("client" or "launcher"))
            throw new ToolException($"\"{kind}\" is not a kind of key. Use \"client\" or \"launcher\".");

        if (!string.IsNullOrEmpty(env("CI")) || !string.IsNullOrEmpty(env("GITHUB_ACTIONS")))
            throw new ToolException("Keys are never made on a build server. Run this on your own PC.");

        folder = CheckFolder(folder);

        var privatePath = Path.Combine(folder, $"gantry-{kind}-PRIVATE.pem");
        var publicPath = Path.Combine(folder, $"gantry-{kind}-public.pem");
        if (File.Exists(privatePath) || File.Exists(publicPath))
            throw new ToolException($"There is already a {kind} key in {folder}. An existing key is never overwritten.");

        WritePair(privatePath, publicPath);

        output.WriteLine($"""

            The {kind} key pair is made and tested.

            PUBLIC KEY (everybody may see it):

            {File.ReadAllText(publicPath).Trim()}

            Files:
              {publicPath}
              {privatePath}   <- SECRET

            """);
        output.WriteLine(kind == "client" ? ClientSteps : LauncherSteps);
        output.WriteLine(Never);
    }

    private static string CheckFolder(string folder)
    {
        folder = Path.GetFullPath(folder);
        if (!Directory.Exists(folder))
            throw new ToolException($"The folder {folder} doesn't exist. If it is on a stick, plug it in first.");

        // A link could lead into a repository.
        var target = Directory.ResolveLinkTarget(folder, true)?.FullName ?? folder;
        foreach (var path in new[] { folder, target })
        {
            for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            {
                if (Path.Exists(Path.Combine(dir.FullName, ".git")))
                    throw new ToolException($"{dir.FullName} is a git repository. A private key must never be in one. Choose another folder.");

                if (SyncedFolders.Any(s => dir.Name.StartsWith(s, StringComparison.OrdinalIgnoreCase)))
                    throw new ToolException($"{dir.FullName} is copied to the internet. A private key must never be there. Choose another folder.");
            }
        }

        return folder;
    }

    private static void WritePair(string privatePath, string publicPath)
    {
        var parameters = new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextArchiving };
        using var key = Key.Create(SignatureAlgorithm.Ed25519, parameters);

        var secret = key.Export(KeyBlobFormat.PkixPrivateKeyText);
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

            using var file = new FileStream(privatePath, options);
            file.Write(secret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }

        File.WriteAllBytes(publicPath, key.PublicKey.Export(KeyBlobFormat.PkixPublicKeyText));

        // Read both files back, the public one the way the launcher does.
        var stored = File.ReadAllBytes(privatePath);
        try
        {
            using var again = Key.Import(SignatureAlgorithm.Ed25519, stored, KeyBlobFormat.PkixPrivateKeyText);
            var signature = Convert.ToHexString(SignatureAlgorithm.Ed25519.Sign(again, "test"u8));
            if (LupineKey.Load(publicPath) is not { } readBack || !LupineKey.Verify(readBack, "test"u8, signature))
                throw new ToolException("The key files don't work together. Delete both and start again.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(stored);
        }
    }

    private const string ClientSteps = """
        WHAT TO DO NOW
          1. Copy the PRIVATE file to a second encrypted stick and hand it to the second person.
             Two people keep it, in two places.
          2. On GitHub open Gantry > Settings > Environments > release. Check that it asks for a reviewer.
             Add an environment secret named LUPINE_SIGNING_KEY and paste the whole PRIVATE file,
             with the BEGIN and END lines.
          3. Open a pull request that replaces the content of SS14.Launcher/lupine_signing_key
             with the PUBLIC key above.
          4. If the PRIVATE file is on this PC and not on a stick, delete it and empty the trash.

        """;

    private const string LauncherSteps = """
        WHAT TO DO NOW
          1. Copy the PRIVATE file to a second encrypted stick and hand it to the second person.
             Two people keep it, in two places.
          2. Don't put it on GitHub, not even as a secret. New versions are signed on your own PC. Whoever has
             this key can run programs on every player's PC, so it is the more dangerous of the two.
          3. Open a pull request that replaces the content of SS14.Launcher/launcher_signing_key
             with the PUBLIC key above.
          4. If the PRIVATE file is on this PC and not on a stick, delete it and empty the trash.

        """;

    private const string Never = """
        NEVER
          - send the PRIVATE file by mail or chat, or put it in cloud storage
          - paste it into an issue, a pull request, a log, a screenshot or an AI chat
          - put it into a folder of a repository, not even for a moment
          - use the client key for launcher updates, or the other way round

        If somebody else may have seen it: tell the other person at once, delete the secret on GitHub
        and make a new pair. Players need a new launcher after that, because the old one trusts the old key.
        """;
}
