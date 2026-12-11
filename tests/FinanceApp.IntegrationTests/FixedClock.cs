using FinanceApp.Application.Abstractions;

namespace FinanceApp.IntegrationTests;

internal sealed class FixedClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = now;
    public DateOnly Today(string timezone = "America/Sao_Paulo") => DateOnly.FromDateTime(UtcNow.UtcDateTime);
}
