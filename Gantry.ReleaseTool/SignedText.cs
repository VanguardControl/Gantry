// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using NSec.Cryptography;

namespace Gantry.ReleaseTool;

/// <summary>
/// The file format that the client list and the launcher information share, and the reading of private keys.
/// </summary>
public static class SignedText
{
    public static byte[] Sign(string text, Key key)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            sig = Convert.ToHexString(SignatureAlgorithm.Ed25519.Sign(key, Encoding.UTF8.GetBytes(text))),
            manifest = text
        });
    }

    /// <param name="pem">The whole PRIVATE file.</param>
    /// <param name="publicKey">The key it has to belong to.</param>
    /// <param name="name">What to call it in messages. Never the content, because messages end up in logs.</param>
    public static Key ReadPrivateKey(string pem, PublicKey publicKey, string name)
    {
        Key? key;
        try
        {
            var bytes = Encoding.UTF8.GetBytes(pem.Replace("\r", "").Trim() + "\n");
            if (!Key.TryImport(SignatureAlgorithm.Ed25519, bytes, KeyBlobFormat.PkixPrivateKeyText, out key) || key == null)
                throw NotAKey();
        }
        catch (FormatException)
        {
            throw NotAKey();
        }

        if (key.PublicKey.Export(KeyBlobFormat.RawPublicKey).SequenceEqual(publicKey.Export(KeyBlobFormat.RawPublicKey)))
            return key;

        key.Dispose();
        throw new ToolException($"{name} doesn't belong to the public key in the launcher, so players could not use the result.");

        ToolException NotAKey()
            => new($"{name} is not a private key. It has to be the whole PRIVATE file, with the BEGIN and END lines.");
    }
}
