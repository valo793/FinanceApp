using System.Diagnostics;
using System.Text;

namespace FinanceApp.Infrastructure.FinanceSync;

public sealed class GitUnavailableException(string message) : Exception(message);

/// <summary>
/// The sync repository seen through the git CLI, from a private working copy. Every command runs without the
/// user's or the system's git configuration (no hooks templates, signing, credential helpers or line-ending conversion of
/// theirs) and never prompts. The URL may not carry credentials; staging uses a local path or bare repository.
/// </summary>
public sealed class GitSyncTarget
{
    private readonly string _url, _branch, _file, _workDir, _config;

    public GitSyncTarget(string url, string branch, string file, string workDir)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !uri.IsFile && !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("The sync repository URL must not contain credentials.");
        (_url, _branch, _file, _workDir) = (url, branch, file, Path.GetFullPath(workDir));
        _config = Path.Combine(Path.GetDirectoryName(_workDir)!, Path.GetFileName(_workDir) + ".gitconfig");
    }

    /// <summary>Brings the working copy to the remote branch and returns the published file, or null when there is none.</summary>
    public async Task<byte[]?> FetchAsync(CancellationToken ct)
    {
        if (!Directory.Exists(Path.Combine(_workDir, ".git")))
        {
            Directory.CreateDirectory(_workDir);
            await GitAsync(ct, "init", "-q", "-b", _branch);
            await GitAsync(ct, "remote", "add", "origin", _url);
        }
        await GitAsync(ct, "fetch", "-q", "origin");
        var remote = await GitAsync(ct, allowFailure: true, "rev-parse", "-q", "--verify", $"refs/remotes/origin/{_branch}");
        if (remote.Code == 0)
        {
            await GitAsync(ct, "checkout", "-q", "-B", _branch, $"refs/remotes/origin/{_branch}");
            await GitAsync(ct, "reset", "-q", "--hard", $"refs/remotes/origin/{_branch}");
        }
        else if ((await GitAsync(ct, allowFailure: true, "rev-parse", "-q", "--verify", "HEAD")).Code == 0)
        {
            // An earlier push to the still empty remote failed: start again from nothing, not on top of it.
            foreach (var file in Directory.EnumerateFiles(_workDir, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal); // git keeps its objects read-only
            Directory.Delete(_workDir, recursive: true);
            return await FetchAsync(ct);
        }
        var path = Path.Combine(_workDir, _file);
        return remote.Code == 0 && File.Exists(path) ? await File.ReadAllBytesAsync(path, ct) : null;
    }

    /// <summary>Commits the file and pushes; false when the remote moved meanwhile (fetch again and retry).</summary>
    public async Task<bool> PushAsync(byte[] content, long revision, CancellationToken ct)
    {
        await File.WriteAllBytesAsync(Path.Combine(_workDir, _file), content, ct);
        await GitAsync(ct, "add", "--", _file);
        await GitAsync(ct, "commit", "-q", "-m", $"snapshot revision {revision}");
        var push = await GitAsync(ct, allowFailure: true, "push", "-q", "origin", $"HEAD:refs/heads/{_branch}");
        return push.Code == 0;
    }

    private Task<(int Code, string Output)> GitAsync(CancellationToken ct, params string[] args) => GitAsync(ct, false, args);

    private async Task<(int Code, string Output)> GitAsync(CancellationToken ct, bool allowFailure, params string[] args)
    {
        if (!File.Exists(_config))
            await File.WriteAllTextAsync(_config, "[user]\n\tname = finance-sync\n\temail = finance-sync@localhost\n[core]\n\tautocrlf = false\n[commit]\n\tgpgsign = false\n", ct);
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(_workDir);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        start.Environment["GIT_CONFIG_GLOBAL"] = _config;
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";

        using var process = Process.Start(start) ?? throw new GitUnavailableException("git did not start");
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new GitUnavailableException($"git {args[0]} timed out");
        }
        if (process.ExitCode != 0 && !allowFailure)
            throw new GitUnavailableException($"git {args[0]} failed ({process.ExitCode}): {FirstLine(await error)}");
        return (process.ExitCode, await output);
    }

    private static string FirstLine(string text) => text.Split('\n', 2)[0].Trim();
}
