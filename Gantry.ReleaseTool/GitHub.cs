// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace Gantry.ReleaseTool;

/// <summary>What signing needs from GitHub. Tests put in their own.</summary>
public interface IGitHub
{
    /// <summary>The files of a release, and whether it is still a draft.</summary>
    (bool IsDraft, IReadOnlyList<string> Files) ReadRelease(string tag);

    void Download(string tag, IEnumerable<string> files, string folder);

    /// <summary>
    /// Checks that our release workflow made this file from this tag, on a machine of GitHub, and returns the commit.
    /// </summary>
    string VerifyOrigin(string file, string tag);

    /// <summary>The commit that a tag points to now.</summary>
    string ReadCommit(string tag);

    bool IsOnMaster(string commit);

    void Upload(string tag, string file);

    void CreateDraft(string tag, string title, string notes, string file);

    /// <summary>A file at its public address, or null if there is none.</summary>
    byte[]? Fetch(string url);
}

/// <summary>
/// Uses GitHub's own program <c>gh</c>, so that the tool never sees a password or a token.
/// </summary>
public sealed class GitHubCli(string program, string? downloads = null) : IGitHub
{
    private const string Repository = "VanguardControl/Gantry";
    private const string Workflow = $"{Repository}/.github/workflows/publish-release.yml";

    public (bool IsDraft, IReadOnlyList<string> Files) ReadRelease(string tag)
    {
        var release = JsonNode.Parse(Run("release", "view", tag, "--repo", Repository, "--json", "isDraft,assets"))!;
        return ((bool)release["isDraft"]!, release["assets"]!.AsArray().Select(a => (string)a!["name"]!).ToList());
    }

    public void Download(string tag, IEnumerable<string> files, string folder)
    {
        Run(["release", "download", tag, "--repo", Repository, "--dir", folder, .. files.SelectMany(f => new[] { "--pattern", f })]);
    }

    public string VerifyOrigin(string file, string tag)
    {
        var verified = JsonNode.Parse(Run(
            "attestation", "verify", file, "--repo", Repository, "--signer-workflow", Workflow,
            "--source-ref", $"refs/tags/{tag}", "--deny-self-hosted-runners", "--format", "json"))!.AsArray();

        // From the certificate, which the workflow itself can't influence.
        var commits = verified
            .Select(v => (string?)v?["verificationResult"]?["signature"]?["certificate"]?["sourceRepositoryDigest"])
            .Distinct()
            .ToList();

        return commits is [{ Length: 40 } commit]
            ? commit
            : throw new ToolException($"GitHub doesn't name one commit for {Path.GetFileName(file)}.");
    }

    public string ReadCommit(string tag) => ReadString(Run("api", $"repos/{Repository}/commits/{tag}"), "sha");

    public bool IsOnMaster(string commit)
    {
        return ReadString(Run("api", $"repos/{Repository}/compare/{commit}...master"), "status") is "ahead" or "identical";
    }

    public void Upload(string tag, string file) => Run("release", "upload", tag, file, "--repo", Repository);

    public void CreateDraft(string tag, string title, string notes, string file)
    {
        Run("release", "create", tag, file, "--repo", Repository, "--draft", "--prerelease", "--title", title, "--notes", notes);
    }

    public byte[]? Fetch(string url)
    {
        if (downloads != null)
            url = url.Replace($"https://github.com/{Repository}/releases/download", downloads);

        try
        {
            using var http = new HttpClient();
            using var response = http.GetAsync(url).GetAwaiter().GetResult();
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;

            response.EnsureSuccessStatusCode();
            return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        }
        catch (HttpRequestException e)
        {
            throw new ToolException($"{url} could not be downloaded: {e.Message}");
        }
    }

    private static string ReadString(string json, string name) => (string)JsonNode.Parse(json)![name]!;

    private string Run(params string[] arguments)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        try
        {
            using var process = Process.Start(start)!;
            var error = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
                throw new ToolException($"\"gh {string.Join(' ', arguments.Take(3))}\" failed: {error.GetAwaiter().GetResult().Trim()}");

            return output;
        }
        catch (Win32Exception)
        {
            throw new ToolException("GitHub's program gh wasn't found. Install it from https://cli.github.com and run \"gh auth login\".");
        }
    }
}
