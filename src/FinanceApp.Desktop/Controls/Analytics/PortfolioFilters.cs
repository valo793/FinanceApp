using FinanceApp.Contracts.Analytics;
using FinanceApp.Desktop.Controls.Charts;
using FinanceApp.Desktop.Services;
using Microsoft.UI.Xaml;

namespace FinanceApp.Desktop.Controls.Analytics;

internal static class Periods
{
    public static FilterPill<int> Pill(string eyebrow, Action changed)
    {
        var pill = new FilterPill<int>(eyebrow, "Período", "12 meses", 12, changed);
        pill.SetOptions(
        [
            new("12 meses", 12, Range(12)), new("24 meses", 24, Range(24)), new("6 meses", 6, Range(6)),
            new("3 meses", 3, Range(3)), new("Mês atual", 1, Range(1)), new("Tudo", 0, "Desde o início")
        ]);
        return pill;
    }

    private static string Range(int months)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        static string To(DateOnly date) => AnalyticsText.Month(date, year: true);
        return months == 1 ? To(today) : $"{To(today.AddMonths(1 - months))} a {To(today)}";
    }
}

/// <summary>Filters of the portfolio screens. The options come from the API and always cover the whole portfolio.</summary>
internal sealed class PortfolioFilters
{
    private readonly FilterPill<string?> _type, _institution;
    private readonly FilterPill<Guid?> _asset;

    public PortfolioFilters(Action changed)
    {
        const string eyebrow = "FILTRO / CARTEIRA";
        Period = Periods.Pill(eyebrow, changed);
        _type = new(eyebrow, "Classe", "Todas", null, changed);
        _institution = new(eyebrow, "Instituição", "Todas", null, changed);
        _asset = new(eyebrow, "Ativo", "Todos", null, changed);
    }

    public FilterPill<int> Period { get; }

    public FrameworkElement[] Elements => [Period.Element, _type.Element, _institution.Element, _asset.Element];

    public PortfolioQuery Query => new(Period.Value, _type.Value, _institution.Value, _asset.Value);

    public bool IsFiltered => _type.Value is not null || _institution.Value is not null || _asset.Value is not null;

    public void Save(IDictionary<string, string> state)
    {
        Put(state, "data.period", Period.Saved);
        Put(state, "data.class", _type.Saved);
        Put(state, "data.institution", _institution.Saved);
        Put(state, "data.asset", _asset.Saved);
    }

    public void Load(IReadOnlyDictionary<string, string> state)
    {
        Period.Load(state.GetValueOrDefault("data.period") ?? "12");
        _type.Load(state.GetValueOrDefault("data.class"));
        _institution.Load(state.GetValueOrDefault("data.institution"));
        _asset.Load(state.GetValueOrDefault("data.asset"));
    }

    private static void Put(IDictionary<string, string> state, string key, string? value) { if (value is not null) state[key] = value; }

    public void SetOptions(PortfolioFiltersDto filters)
    {
        string Names(Func<AssetOptionDto, bool> match)
        {
            var names = filters.Assets.Where(match).Select(x => x.Name).ToList();
            return names.Count > 2 ? $"{names.Count} ativos" : string.Join(" · ", names);
        }

        _type.SetOptions([new("Todas", null), .. filters.AssetTypes.Select(type => new FilterOption<string?>(AnalyticsText.AssetType(type), type, Names(x => x.AssetType == type)))]);
        _institution.SetOptions([new("Todas", null), .. filters.Institutions.Select(name => new FilterOption<string?>(name, name, Names(x => x.Institution == name)))]);
        _asset.SetOptions([new("Todos", null), .. filters.Assets.Select(x => new FilterOption<Guid?>(x.Name, x.InvestmentId, AnalyticsText.AssetType(x.AssetType)))]);
    }
}
