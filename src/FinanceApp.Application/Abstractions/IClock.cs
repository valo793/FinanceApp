namespace FinanceApp.Application.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
    DateOnly Today(string timezone = "America/Sao_Paulo");

    /// <summary>The calendar day of an instant where the person lives: 22:30 in São Paulo is still the same day.</summary>
    DateOnly DateOf(DateTimeOffset instant, string timezone = "America/Sao_Paulo") =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById(timezone)).DateTime);
}
