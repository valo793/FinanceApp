namespace FinanceApp.Desktop.Services;

/// <summary>Folder of everything the app keeps on this device.</summary>
public static class AppData
{
    public static string Folder { get; } =
#if DEBUG
        FixtureHandler.Folder is { } fixture ? Path.Combine(fixture, "appdata") :
#endif
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinanceApp");
}
