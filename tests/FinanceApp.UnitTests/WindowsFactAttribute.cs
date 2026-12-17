using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>A test that needs Windows (for example DPAPI); reported as skipped on any other system.</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
            Skip = "Needs Windows (DPAPI).";
    }
}
