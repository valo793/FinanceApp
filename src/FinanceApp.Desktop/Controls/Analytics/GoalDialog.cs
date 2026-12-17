using FinanceApp.Contracts.Analytics;
using FinanceApp.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Globalization.NumberFormatting;

namespace FinanceApp.Desktop.Controls.Analytics;

/// <summary>Goal and assumptions of the projections. Empty optional fields mean "not informed".</summary>
internal static class GoalDialog
{
    public static async Task<ProjectionSettingsDto?> EditAsync(FrameworkElement owner, ProjectionSettingsDto current)
    {
        var target = Field("Meta patrimonial (R$)", (double?)current.TargetAmount, "Ex.: 800.000");
        var date = new CalendarDatePicker
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Selecionar data", DateFormat = "{day.integer(2)} {month.abbreviated} {year.full}",
            MinDate = DateTimeOffset.Now.Date.AddDays(1), MaxDate = DateTimeOffset.Now.Date.AddYears(60),
            Date = current.TargetDate is { } day ? new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0))) : null
        };
        AutomationProperties.SetName(date, "Prazo da meta");
        var contribution = Field("Aporte mensal (R$)", (double?)current.MonthlyContribution, "Vazio: estimado pelo fluxo de caixa");
        var income = Field("Renda mensal desejada (R$)", (double?)current.DesiredMonthlyIncome, "Ex.: 4.000");
        var personal = Field("Meta de rentabilidade", current.PersonalReturnTarget * 100, "Ex.: 11");
        ToolTipService.SetToolTip(personal.Input, "Vira a referência Meta pessoal em Comparativos.");
        var withdrawal = Field("Retirada inicial", current.WithdrawalRate * 100);
        var inflation = Field("Inflação", current.InflationRate * 100);
        var pessimistic = Field("Pessimista", current.PessimisticRealReturn * 100);
        var middle = Field("Base", current.BaseRealReturn * 100);
        var optimistic = Field("Otimista", current.OptimisticRealReturn * 100);

        var body = Parts.Stack(16,
            Parts.Text("01 / META", "FaEyebrowText"),
            Parts.Columns(16, (1, target.Element), (1, Labelled("Prazo", date))),
            Parts.Columns(16, (1, contribution.Element), (1, income.Element)),
            Parts.Text("02 / PREMISSAS, EM % AO ANO", "FaEyebrowText"),
            Parts.Columns(16, (1, withdrawal.Element), (1, inflation.Element), (1, personal.Element)),
            Parts.Text("Retorno real por cenário, acima da inflação", "FaLabelText", 14),
            Parts.Columns(16, (1, pessimistic.Element), (1, middle.Element), (1, optimistic.Element)));

        ProjectionSettingsDto? result = null;
        var (dialog, frame) = DesignedDialog.Create(owner.XamlRoot, "PROJEÇÕES / AJUSTES", "Meta e premissas", "Salvar", body, 640);
        frame.PrimaryRequested += (_, e) =>
        {
            e.Error = Validate();
            e.Cancel = e.Error is not null;
            if (e.Cancel) return;
            result = new ProjectionSettingsDto(
                Amount(target), date.Date is { } chosen ? DateOnly.FromDateTime(chosen.Date) : null, Amount(contribution), Amount(income), Rate(personal),
                Rate(withdrawal)!.Value, Rate(inflation)!.Value, Rate(pessimistic)!.Value, Rate(middle)!.Value, Rate(optimistic)!.Value);
        };
        return await dialog.ShowSafelyAsync(owner) == ContentDialogResult.Primary ? result : null;

        // Same limits as the API, so the message shows next to the fields.
        string? Validate()
        {
            if (Amount(target) is <= 0) return "A meta precisa ser maior que zero.";
            if (Amount(income) is <= 0) return "A renda desejada precisa ser maior que zero.";
            if (Rate(personal) is <= -.5 or > 1) return "A meta de rentabilidade precisa estar entre −50% e 100% ao ano.";
            if (new[] { withdrawal, inflation, pessimistic, middle, optimistic }.Any(x => Rate(x) is null)) return "Preencha todas as premissas.";
            if (Rate(withdrawal) is <= 0 or > 1) return "A retirada precisa estar entre 0% e 100% ao ano.";
            if (Rate(inflation) is < -.1 or > 1) return "A inflação precisa estar entre −10% e 100% ao ano.";
            if (Rate(pessimistic) <= -.5 || Rate(optimistic) > 1 || Rate(pessimistic) > Rate(middle) || Rate(middle) > Rate(optimistic))
                return "Os retornos precisam crescer do cenário pessimista ao otimista.";
            return null;
        }
    }

    private sealed record NumberField(FrameworkElement Element, NumberBox Input);

    private static decimal? Amount(NumberField field) => double.IsNaN(field.Input.Value) ? null : Math.Round((decimal)field.Input.Value, 2);

    private static double? Rate(NumberField field) => double.IsNaN(field.Input.Value) ? null : Math.Round(field.Input.Value / 100, 6);

    private static NumberField Field(string label, double? value, string placeholder = "0,00")
    {
        var input = new NumberBox
        {
            Value = value is { } x ? Math.Round(x, 4) : double.NaN, PlaceholderText = placeholder, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
            NumberFormatter = new DecimalFormatter(["pt-BR"], "BR") { FractionDigits = 2, IsGrouped = true }
        };
        AutomationProperties.SetName(input, label);
        return new NumberField(Labelled(label, input), input);
    }

    private static StackPanel Labelled(string label, FrameworkElement input) => Parts.Stack(8, Parts.Text(label, "FaLabelText", 14), input);
}
