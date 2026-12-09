using Microsoft.UI.Xaml.Data;
using System.Globalization;

namespace FinanceApp.Desktop.Converters;

public sealed class DisplayValueConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (parameter?.ToString() == "AccountType") return value?.ToString() switch
        {
            "checking" => "CONTA CORRENTE", "savings" => "POUPANÇA",
            "credit_card" => "CARTÃO DE CRÉDITO", "investment" => "INVESTIMENTO",
            "wallet" => "CARTEIRA", var other => other ?? "CONTA"
        };
        return value is decimal amount ? amount.ToString("N2", CultureInfo.GetCultureInfo("pt-BR")) : value?.ToString() ?? "—";
    }
    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
