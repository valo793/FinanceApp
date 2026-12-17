using FinanceApp.Application.Abstractions;

namespace FinanceApp.Infrastructure.Services;

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    public DateOnly Today(string timezone = "America/Sao_Paulo") => ((IClock)this).DateOf(UtcNow, timezone);
}
