using System.Text.Json;

namespace FinanceApp.Desktop.Services;

/// <summary>One asset class of the portfolio in the rebalancing planner. <see cref="Target"/> is a percentage (0–100).</summary>
public sealed record RebalanceClass(string Name, decimal Value, double Target);

/// <summary>One line of the plan. <see cref="Action"/> is APORTAR, FALTA INVESTIR or EXCESSO.</summary>
public sealed record RebalanceStep(string ClassName, string Action, decimal Value);

/// <summary>
/// Rules of the rebalancing planner, with no UI: classes come only from the person's own assets, so the planner
/// never shows a figure that is not theirs. No WinUI dependencies: the unit tests compile this file directly.
/// </summary>
public static class RebalancePlanner
{
    public const string Aportar = "APORTAR", FaltaInvestir = "FALTA INVESTIR", Excesso = "EXCESSO";

    /// <summary>The class an asset type belongs to. Older entries stored display names, so those map too.</summary>
    public static string ClassOf(string? assetType) => assetType?.Trim().ToLowerInvariant() switch
    {
        "cdb" or "lca" or "lci" or "tesouro" or "renda fixa" => "Renda fixa",
        "stock" or "ações" or "ações br" or "ações eua" or "internacional" => "Ações",
        "fii" or "fiis" => "FIIs",
        "crypto" or "cripto" => "Cripto",
        "fund" or "outros fundos" => "Fundos",
        _ => "Outros"
    };

    /// <summary>
    /// The classes the person holds, largest first. A class without a saved target starts at its exact current
    /// share (the screen rounds it), so the targets add up to 100 and an untouched plan only spreads the contribution.
    /// </summary>
    public static IReadOnlyList<RebalanceClass> Classes(
        IEnumerable<(string? AssetType, decimal Value)> positions, IReadOnlyDictionary<string, double>? targets = null)
    {
        var groups = positions
            .Where(p => p.Value > 0)
            .GroupBy(p => ClassOf(p.AssetType))
            .Select(g => (Name: g.Key, Value: g.Sum(p => p.Value)))
            .OrderByDescending(g => g.Value)
            .ToList();
        var total = groups.Sum(g => g.Value);
        return groups
            .Select(g => new RebalanceClass(g.Name, g.Value,
                targets is not null && targets.TryGetValue(g.Name, out var saved)
                    ? saved
                    : (double)(g.Value / total * 100)))
            .ToList();
    }

    /// <summary>Sum of the targets; the plan reads best when it is 100.</summary>
    public static double TargetSum(IEnumerable<RebalanceClass> classes) => Math.Round(classes.Sum(c => c.Target), 1);

    /// <summary>
    /// Where a contribution should go to move the portfolio towards the targets: first what the contribution
    /// covers (APORTAR), then what is still missing (FALTA INVESTIR), then classes above their target (EXCESSO).
    /// </summary>
    public static IReadOnlyList<RebalanceStep> Plan(IReadOnlyList<RebalanceClass> classes, decimal contribution)
    {
        if (classes.Count == 0) return [];
        var projected = classes.Sum(c => c.Value) + Math.Max(0, contribution);
        decimal Deficit(RebalanceClass c) => projected * (decimal)(c.Target / 100.0) - c.Value;

        // Greedy: each cent goes to the class furthest below its target.
        var allocated = classes.ToDictionary(c => c.Name, _ => 0m);
        var remaining = Math.Max(0, contribution);
        while (remaining > 0.01m)
        {
            var next = classes
                .Select(c => (Class: c, Gap: Deficit(c) - allocated[c.Name]))
                .Where(x => x.Gap > 0)
                .OrderByDescending(x => x.Gap)
                .FirstOrDefault();
            if (next.Class is null)
            {
                // Every target is met (targets add up to less than 100): the rest goes to the largest target.
                allocated[classes.OrderByDescending(c => c.Target).First().Name] += remaining;
                break;
            }
            var amount = Math.Min(remaining, Math.Max(0.01m, next.Gap));
            allocated[next.Class.Name] += amount;
            remaining -= amount;
        }

        var ordered = classes.OrderByDescending(Deficit).ToList();
        var steps = new List<RebalanceStep>();
        steps.AddRange(ordered.Where(c => allocated[c.Name] > 0).Select(c => new RebalanceStep(c.Name, Aportar, allocated[c.Name])));
        steps.AddRange(ordered.Where(c => Deficit(c) - allocated[c.Name] > 0.01m)
            .Select(c => new RebalanceStep(c.Name, FaltaInvestir, Deficit(c) - allocated[c.Name])));
        steps.AddRange(ordered.Where(c => Deficit(c) < -0.01m).Select(c => new RebalanceStep(c.Name, Excesso, -Deficit(c))));
        return steps;
    }
}

/// <summary>
/// The planner's targets, kept on this device per user (file named by a hash of the token's subject, like the
/// Studio layouts). Holds class names and percentages only: no amounts.
/// </summary>
public sealed class RebalanceTargets(string folder, Func<string?> token)
{
    private string? FilePath => TokenSubject.FolderKey(token(), "rebalance") is { } key
        ? Path.Combine(folder, "rebalance", key + ".json")
        : null;

    public IReadOnlyDictionary<string, double> Load()
    {
        try
        {
            if (FilePath is { } path && File.Exists(path))
                return JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // An unreadable file only means the targets start from the current shares again.
        }
        return new Dictionary<string, double>();
    }

    public void Save(IEnumerable<RebalanceClass> classes)
    {
        if (FilePath is not { } path) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(classes.ToDictionary(c => c.Name, c => c.Target)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not saving targets never blocks the planner.
        }
    }
}
