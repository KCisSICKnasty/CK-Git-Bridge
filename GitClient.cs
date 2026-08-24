// CK Git Bridge - session backups from Creation Kit editors to Git repositories.
// Copyright (C) 2026 CK Git Bridge Contributors
// SPDX-License-Identifier: GPL-3.0-only
//
// This program is free software: you can redistribute it and/or modify it
// under the terms of version 3 of the GNU General Public License.
// This program is distributed without any warranty. See LICENSE.txt for details.

using System.Diagnostics;
using System.Text;

namespace CKGitBridge;

public sealed record GitResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Success => ExitCode == 0;
    public string Combined => string.Join(Environment.NewLine,
        new[] { StandardOutput.Trim(), StandardError.Trim() }.Where(x => x.Length > 0));
}

public sealed class GitClient
{
    private readonly Action<string> _log;

    public GitClient(Action<string>? log = null) => _log = log ?? (_ => { });

    public async Task EnsureRepositoryAsync(ProjectProfile profile, CancellationToken cancellationToken = default)
    {
        var gitVersion = await RunAsync(Environment.CurrentDirectory, ["--version"], cancellationToken);
        if (!gitVersion.Success)
            throw new InvalidOperationException("Git for Windows is required. Install it, then reopen CK Git Bridge.");

        ValidateRemote(profile.RemoteUrl);
        Directory.CreateDirectory(profile.RepositoryPath);
        var gitFolder = Path.Combine(profile.RepositoryPath, ".git");

        if (!Directory.Exists(gitFolder))
        {
            if (Directory.EnumerateFileSystemEntries(profile.RepositoryPath).Any())
                throw new InvalidOperationException("The repository folder is not empty and is not a Git repository. Choose an empty folder or an existing clone.");

            var cloned = false;
            if (!string.IsNullOrWhiteSpace(profile.RemoteUrl) &&
                await RemoteBranchExistsAsync(profile.RepositoryPath, profile.RemoteUrl, profile.BranchName, cancellationToken))
            {
                _log("Cloning the existing backup branch…");
                var clone = await RunAsync(profile.RepositoryPath,
                    ["clone", "--branch", profile.BranchName, "--single-branch", profile.RemoteUrl, "."], cancellationToken);
                if (!clone.Success) throw GitError("Could not clone the existing branch", clone);
                cloned = true;
            }

            if (!cloned)
            {
                _log("Creating the local backup repository…");
                var init = await RunAsync(profile.RepositoryPath, ["init", "-b", profile.BranchName], cancellationToken);
                if (!init.Success) throw GitError("Could not initialize the repository", init);
            }
        }

        var topLevel = await RunAsync(profile.RepositoryPath, ["rev-parse", "--show-toplevel"], cancellationToken);
        if (!topLevel.Success || !PathsEqual(topLevel.StandardOutput.Trim(), profile.RepositoryPath))
            throw new InvalidOperationException("The selected repository folder belongs to a different Git working tree.");

        if (!string.IsNullOrWhiteSpace(profile.GitAuthorName))
            await RequireSuccess(profile.RepositoryPath, ["config", "user.name", profile.GitAuthorName], "Could not save the Git author name", cancellationToken);
        if (!string.IsNullOrWhiteSpace(profile.GitAuthorEmail))
            await RequireSuccess(profile.RepositoryPath, ["config", "user.email", profile.GitAuthorEmail], "Could not save the Git author email", cancellationToken);

        var authorName = await RunAsync(profile.RepositoryPath, ["config", "user.name"], cancellationToken);
        var authorEmail = await RunAsync(profile.RepositoryPath, ["config", "user.email"], cancellationToken);
        if (!authorName.Success || string.IsNullOrWhiteSpace(authorName.StandardOutput) ||
            !authorEmail.Success || string.IsNullOrWhiteSpace(authorEmail.StandardOutput))
            throw new InvalidOperationException("Enter a Git display name and email in Project Settings before creating the first backup.");

        if (!string.IsNullOrWhiteSpace(profile.RemoteUrl))
            await ConfigureRemoteAsync(profile, cancellationToken);

        await SelectBranchAsync(profile, cancellationToken);

        if (profile.LfsPatterns.Count > 0)
        {
            var lfs = await RunAsync(profile.RepositoryPath, ["lfs", "version"], cancellationToken);
            if (lfs.Success)
                await RequireSuccess(profile.RepositoryPath, ["lfs", "install", "--local"], "Could not configure Git LFS", cancellationToken);
            else
                _log("Git LFS is not installed. Small files can still be backed up; large files will be blocked.");
        }

        await FastForwardIfSafeAsync(profile, cancellationToken);
    }

    public Task<GitResult> RunInRepositoryAsync(ProjectProfile profile, IReadOnlyList<string> args,
        CancellationToken cancellationToken = default) => RunAsync(profile.RepositoryPath, args, cancellationToken);

    public async Task<bool> IsLfsAvailableAsync(ProjectProfile profile, CancellationToken cancellationToken = default) =>
        (await RunAsync(profile.RepositoryPath, ["lfs", "version"], cancellationToken)).Success;

    private async Task ConfigureRemoteAsync(ProjectProfile profile, CancellationToken cancellationToken)
    {
        var existing = await RunAsync(profile.RepositoryPath, ["remote", "get-url", "origin"], cancellationToken);
        if (!existing.Success)
        {
            await RequireSuccess(profile.RepositoryPath, ["remote", "add", "origin", profile.RemoteUrl],
                "Could not add the Git remote", cancellationToken);
        }
        else if (!existing.StandardOutput.Trim().Equals(profile.RemoteUrl.Trim(), StringComparison.Ordinal))
        {
            _log("Updating the repository remote to match this project…");
            await RequireSuccess(profile.RepositoryPath, ["remote", "set-url", "origin", profile.RemoteUrl],
                "Could not update the Git remote", cancellationToken);
        }
    }

    private async Task SelectBranchAsync(ProjectProfile profile, CancellationToken cancellationToken)
    {
        var current = await RunAsync(profile.RepositoryPath, ["branch", "--show-current"], cancellationToken);
        if (current.Success && current.StandardOutput.Trim().Equals(profile.BranchName, StringComparison.Ordinal)) return;

        var local = await RunAsync(profile.RepositoryPath,
            ["show-ref", "--verify", "--quiet", $"refs/heads/{profile.BranchName}"], cancellationToken);
        if (local.Success)
        {
            await RequireSuccess(profile.RepositoryPath, ["checkout", profile.BranchName], "Could not select the backup branch", cancellationToken);
            return;
        }

        var remoteExists = !string.IsNullOrWhiteSpace(profile.RemoteUrl) &&
            await RemoteBranchExistsAsync(profile.RepositoryPath, profile.RemoteUrl, profile.BranchName, cancellationToken);
        if (remoteExists)
        {
            await RequireSuccess(profile.RepositoryPath, ["fetch", "origin", profile.BranchName], "Could not fetch the backup branch", cancellationToken);
            await RequireSuccess(profile.RepositoryPath,
                ["checkout", "-b", profile.BranchName, "--track", $"origin/{profile.BranchName}"],
                "Could not select the remote backup branch", cancellationToken);
        }
        else
        {
            await RequireSuccess(profile.RepositoryPath, ["checkout", "-b", profile.BranchName],
                "Could not create the backup branch", cancellationToken);
        }
    }

    private async Task FastForwardIfSafeAsync(ProjectProfile profile, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(profile.RemoteUrl)) return;
        if (!await RemoteBranchExistsAsync(profile.RepositoryPath, profile.RemoteUrl, profile.BranchName, cancellationToken)) return;

        var status = await RunAsync(profile.RepositoryPath, ["status", "--porcelain"], cancellationToken);
        if (!status.Success || !string.IsNullOrWhiteSpace(status.StandardOutput))
        {
            _log("Local recovery files are present; remote fast-forward will be retried after they are committed.");
            return;
        }

        var fetch = await RunAsync(profile.RepositoryPath, ["fetch", "origin", profile.BranchName], cancellationToken);
        if (!fetch.Success) throw GitError("Could not fetch the remote backup branch", fetch);

        var head = await RunAsync(profile.RepositoryPath, ["rev-parse", "--verify", "HEAD"], cancellationToken);
        if (!head.Success) return;

        var counts = await RunAsync(profile.RepositoryPath,
            ["rev-list", "--left-right", "--count", $"HEAD...origin/{profile.BranchName}"], cancellationToken);
        if (!counts.Success) return;
        var parts = counts.StandardOutput.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !int.TryParse(parts[0], out var localOnly) || !int.TryParse(parts[1], out var remoteOnly)) return;

        if (localOnly > 0 && remoteOnly > 0)
            throw new InvalidOperationException("The local and remote backup histories have diverged. No files were changed. Resolve the repository history or choose a new branch.");
        if (remoteOnly > 0)
            await RequireSuccess(profile.RepositoryPath, ["merge", "--ff-only", $"origin/{profile.BranchName}"],
                "Could not fast-forward the local backup", cancellationToken);
    }

    private async Task<bool> RemoteBranchExistsAsync(string workDir, string remote, string branch, CancellationToken cancellationToken)
    {
        var result = await RunAsync(workDir, ["ls-remote", "--exit-code", "--heads", remote, branch], cancellationToken);
        return result.Success && !string.IsNullOrWhiteSpace(result.StandardOutput);
    }

    private async Task RequireSuccess(string workDir, IReadOnlyList<string> args, string message, CancellationToken cancellationToken)
    {
        var result = await RunAsync(workDir, args, cancellationToken);
        if (!result.Success) throw GitError(message, result);
    }

    private async Task<GitResult> RunAsync(string workDir, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        start.Environment["GCM_INTERACTIVE"] = "always";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";

        using var process = new Process { StartInfo = start };
        if (!process.Start()) return new GitResult(-1, "", "Git could not be started.");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            if (cancellationToken.IsCancellationRequested) throw;
            return new GitResult(-1, await stdout, "Git timed out. Sign in through the browser if prompted, then try again.");
        }

        return new GitResult(process.ExitCode, await stdout, await stderr);
    }

    private static void ValidateRemote(string remote)
    {
        if (string.IsNullOrWhiteSpace(remote)) return;
        if (Uri.TryCreate(remote, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
            !string.IsNullOrWhiteSpace(uri.UserInfo))
            throw new InvalidOperationException("The remote URL contains embedded credentials. Remove them and let Git Credential Manager handle sign-in securely.");
    }

    private static bool PathsEqual(string left, string right) =>
        Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar).Equals(
            Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

    private static InvalidOperationException GitError(string message, GitResult result)
    {
        var details = result.Combined;
        if (details.Length > 1000) details = details[..1000];
        return new InvalidOperationException(string.IsNullOrWhiteSpace(details) ? message : $"{message}: {details}");
    }
}
