using System.Diagnostics;
using System.Text;

namespace FinanceApp.Infrastructure.FinanceSync;

public sealed class GitUnavailableException(string message) : Exception(message);

/// <summary>The work directory belongs to another repository or user: nothing is fetched or pushed until an operator clears it.</summary>
public sealed class SyncBindingException(string message) : Exception(message);

/// <summary>What the remote branch holds at the published path.</summary>
public sealed record RemoteFile(byte[] Content, bool IsRegularFile);

/// <summary>
/// The sync repository seen through the git CLI, from a private bare repository: nothing of the remote is ever
/// checked out, so no remote entry (a symbolic link, say) can redirect a write on disk. The file is read with
/// cat-file and published as a new blob, tree and commit on top of the fetched branch. The work directory is
/// bound to one URL and one user; a different configuration is refused. Every command runs without the user's or
/// the system's git configuration and never prompts. The URL may not carry credentials.
/// </summary>
public sealed class GitSyncTarget
{
    private const string Regular = "100644";
    private readonly string _url, _branch, _file, _workDir, _config, _user;

    public GitSyncTarget(string url, string branch, string file, string workDir, Guid userId)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !uri.IsFile && !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("The sync repository URL must not contain credentials.");
        if (string.IsNullOrWhiteSpace(file) || Path.IsPathRooted(file) || file.Replace('\\', '/').Split('/').Any(x => x is "" or "." or ".."))
            throw new InvalidOperationException("The sync file path must be a plain relative path.");
        (_url, _branch, _file, _workDir, _user) = (url, branch, file.Replace('\\', '/'), Path.GetFullPath(workDir), userId.ToString("D"));
        _config = Path.Combine(Path.GetDirectoryName(_workDir)!, Path.GetFileName(_workDir) + ".gitconfig");
    }

    private string Remote => $"refs/remotes/origin/{_branch}";

    /// <summary>Fetches the remote branch; returns the published file, or null when there is none.</summary>
    public async Task<RemoteFile?> FetchAsync(CancellationToken ct)
    {
        await BindAsync(ct);
        await GitAsync(ct, "fetch", "-q", "--prune", "origin");
        if (!await HasRemoteBranchAsync(ct))
            return null;
        var entry = (await GitAsync(ct, "ls-tree", Remote, "--", _file)).Output.Trim();
        if (entry.Length == 0)
            return null;
        // "<mode> <type> <object>\t<path>"
        var fields = entry.Split('\t')[0].Split(' ');
        var regular = fields is [Regular, "blob", _];
        var content = (await GitAsync(ct, "cat-file", "blob", fields[2])).Bytes;
        return new RemoteFile(content, regular);
    }

    /// <summary>Commits the file on top of the fetched branch and pushes; false when the remote moved meanwhile.</summary>
    public async Task<bool> PushAsync(byte[] content, long revision, CancellationToken ct)
    {
        await BindAsync(ct);
        var parent = await HasRemoteBranchAsync(ct) ? (await GitAsync(ct, "rev-parse", Remote)).Output.Trim() : null;
        var blob = (await GitAsync(ct, null, content, false, "hash-object", "-w", "--stdin")).Output.Trim();
        var index = Path.Combine(_workDir, $"publish-{Guid.NewGuid():N}.index");
        try
        {
            var env = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = index };
            await GitAsync(ct, env, null, false, parent is null ? ["read-tree", "--empty"] : ["read-tree", parent]);
            await GitAsync(ct, env, null, false, "update-index", "--add", "--cacheinfo", $"{Regular},{blob},{_file}");
            var tree = (await GitAsync(ct, env, null, false, "write-tree")).Output.Trim();
            string[] commit = parent is null
                ? ["commit-tree", tree, "-m", $"snapshot revision {revision}"]
                : ["commit-tree", tree, "-p", parent, "-m", $"snapshot revision {revision}"];
            var id = (await GitAsync(ct, commit)).Output.Trim();
            // Never forced: a push that is not a fast-forward of what was fetched is refused by the remote.
            var push = await GitAsync(ct, null, null, true, "push", "-q", "origin", $"{id}:refs/heads/{_branch}");
            return push.Code == 0;
        }
        finally
        {
            File.Delete(index);
        }
    }

    /// <summary>Creates the bare work repository bound to this URL and user, or checks that it is bound to them.</summary>
    private async Task BindAsync(CancellationToken ct)
    {
        if (!Directory.Exists(_workDir) || !Directory.EnumerateFileSystemEntries(_workDir).Any())
        {
            Directory.CreateDirectory(_workDir);
            await GitAsync(ct, "init", "-q", "--bare");
            await GitAsync(ct, "config", "financesync.user", _user);
            await GitAsync(ct, "remote", "add", "origin", _url);
            return;
        }
        var bare = await GitAsync(ct, null, null, true, "rev-parse", "--is-bare-repository");
        var user = await GitAsync(ct, null, null, true, "config", "--get", "financesync.user");
        var origin = await GitAsync(ct, null, null, true, "remote", "get-url", "origin");
        if (bare.Output.Trim() != "true" || user.Output.Trim() != _user || origin.Output.Trim() != _url)
            throw new SyncBindingException("The sync work directory is bound to another repository or user; clear it to rebind.");
    }

    private async Task<bool> HasRemoteBranchAsync(CancellationToken ct) =>
        (await GitAsync(ct, null, null, true, "rev-parse", "-q", "--verify", Remote)).Code == 0;

    private Task<(int Code, string Output, byte[] Bytes)> GitAsync(CancellationToken ct, params string[] args) => GitAsync(ct, null, null, false, args);

    private async Task<(int Code, string Output, byte[] Bytes)> GitAsync(CancellationToken ct, IReadOnlyDictionary<string, string>? env,
        byte[]? input, bool allowFailure, params string[] args)
    {
        if (!File.Exists(_config))
            await File.WriteAllTextAsync(_config, "[user]\n\tname = finance-sync\n\temail = finance-sync@localhost\n[core]\n\tautocrlf = false\n\tsymlinks = false\n[commit]\n\tgpgsign = false\n", ct);
        var start = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = input is not null, UseShellExecute = false,
        };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(_workDir);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        start.Environment["GIT_CONFIG_GLOBAL"] = _config;
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (var (name, value) in env ?? new Dictionary<string, string>())
            start.Environment[name] = value;

        using var process = Process.Start(start) ?? throw new GitUnavailableException("git did not start");
        using var stdout = new MemoryStream();
        var output = process.StandardOutput.BaseStream.CopyToAsync(stdout, ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        if (input is not null)
        {
            await process.StandardInput.BaseStream.WriteAsync(input, ct);
            process.StandardInput.Close();
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            await output;
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new GitUnavailableException($"git {args[0]} timed out");
        }
        if (process.ExitCode != 0 && !allowFailure)
            throw new GitUnavailableException($"git {args[0]} failed ({process.ExitCode}): {FirstLine(await error)}");
        var bytes = stdout.ToArray();
        return (process.ExitCode, Encoding.UTF8.GetString(bytes), bytes);
    }

    private static string FirstLine(string text) => text.Split('\n', 2)[0].Trim();
}
