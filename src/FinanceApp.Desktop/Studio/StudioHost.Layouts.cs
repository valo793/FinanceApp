using System.Collections.Immutable;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Studio;

/// <summary>
/// Saved layouts of the tab: the protected factory layout and the person's own, one of them active, one of them the
/// favourite that opens first. Saving while on the factory layout creates a layout of the person's own.
/// </summary>
internal sealed partial class StudioHost
{
    private StudioDocument _document = null!;

    /// <summary>Reads the person's layouts of this tab; the favourite, or else the last active one, comes first.</summary>
    private DashboardLayout LoadSaved()
    {
        _document = LayoutStore.Load(Screen, out _);
        return LayoutOf(_document.FavoriteLayoutId ?? _document.ActiveLayoutId);
    }

    public IReadOnlyList<DashboardLayout> Layouts => [_factory, .. _document.Layouts];

    public string? FavoriteId => _document.FavoriteLayoutId;

    private DashboardLayout LayoutOf(string id) => _document.Layouts.FirstOrDefault(x => x.Id == id) ?? _factory;

    private bool Persist(StudioDocument document)
    {
        if (!LayoutStore.Save(document))
        {
            if (App.Host.Services.GetService(typeof(Services.InfoBarService)) is Services.InfoBarService toasts) toasts.Error("Não foi possível gravar o layout neste computador.");
            return false;
        }
        _document = document;
        return true;
    }

    private static string NewLayoutId() => "l" + Guid.NewGuid().ToString("N")[..10];

    private string UniqueName(string name)
    {
        var taken = Layouts.Select(x => x.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (!taken.Contains(name)) return name;
        for (var n = 2; ; n++) if (!taken.Contains($"{name} {n}")) return $"{name} {n}";
    }

    private StudioDocument Upsert(DashboardLayout layout) =>
        _document with
        {
            Layouts = _document.Layouts.Any(x => x.Id == layout.Id) ? _document.Layouts.Select(x => x.Id == layout.Id ? layout : x).ToImmutableList() : _document.Layouts.Add(layout),
            ActiveLayoutId = layout.Id
        };

    /// <summary>Saves the working layout. The factory layout is never changed: it becomes a layout of the person's own.</summary>
    public Task<bool> SaveAsync()
    {
        if (!IsEditing) return Task.FromResult(true);
        var layout = _history.Current;
        var created = layout.IsFactory;
        if (created) layout = layout with { Id = NewLayoutId(), Name = UniqueName("Meu layout") };
        if (!Persist(Upsert(layout))) return Task.FromResult(false);
        _saved = layout;
        if (created) _history.Reset(layout);
        else _history.Seal();
        Changed?.Invoke();
        Toast(created ? $"Layout salvo como “{layout.Name}”. O padrão do FinanceApp continua disponível." : $"Layout “{layout.Name}” salvo.");
        return Task.FromResult(true);
    }

    /// <summary>Opens another layout of the tab; unsaved changes are saved or dropped first, as the person chooses.</summary>
    public async Task SwitchAsync(string id)
    {
        if (id == Working.Id && !IsDirty) return;
        if (IsDirty)
        {
            var choice = await AskUnsavedAsync();
            if (choice == Unsaved.KeepEditing) return;
            if (choice == Unsaved.Save && !await SaveAsync()) return;
        }
        var layout = LayoutOf(id);
        Persist(_document with { ActiveLayoutId = layout.Id });
        _saved = layout;
        _history.Reset(layout);
        Show(layout, animate: true);
    }

    /// <summary>A copy of what is on screen, as a new layout of the person's own, opened at once.</summary>
    public void SaveAsNew()
    {
        var layout = Working with { Id = NewLayoutId(), Name = UniqueName(Working.IsFactory ? "Meu layout" : $"Cópia de {Working.Name}") };
        if (!Persist(Upsert(layout))) return;
        _saved = layout;
        _history.Reset(layout);
        Show(layout, animate: false);
    }

    public async Task RenameAsync()
    {
        if (Working.IsFactory || XamlRoot is null) return;
        var box = new TextBox { Text = Working.Name, MaxLength = 60, SelectionStart = 0, SelectionLength = Working.Name.Length };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, "Nome do layout");
        var (dialog, frame) = DesignedDialog.Create(XamlRoot, "DASHBOARD STUDIO", "Renomear layout", "Renomear", box);
        frame.PrimaryRequested += (_, e) => { if (string.IsNullOrWhiteSpace(box.Text)) e.Cancel = true; };
        if (await Services.ContentDialogExtensions.ShowSafelyAsync(dialog, XamlRoot) != ContentDialogResult.Primary) return;
        Rename(box.Text.Trim());
    }

    private void Rename(string name)
    {
        var saved = _document.Layouts.FirstOrDefault(x => x.Id == Working.Id);
        if (saved is null || !Persist(Upsert(saved with { Name = name }))) return;
        _saved = _saved with { Name = name };
        var dirty = IsDirty;
        var working = Working with { Name = name };
        _history.Reset(_saved);
        if (dirty) _history.Push(working, "Alterações");
        Changed?.Invoke();
    }

    /// <summary>The layout that opens first on this tab; choosing the favourite again clears it.</summary>
    public void ToggleFavorite()
    {
        var id = Working.Id;
        Persist(_document with { FavoriteLayoutId = _document.FavoriteLayoutId == id ? null : id });
        Changed?.Invoke();
    }

    public async Task DeleteAsync()
    {
        if (Working.IsFactory || XamlRoot is null) return;
        var name = Working.Name;
        if (!await DesignedDialog.ConfirmAsync(XamlRoot, "DASHBOARD STUDIO", $"Excluir “{name}”?",
                "O layout sai deste computador. Seus dados financeiros não mudam, e o padrão do FinanceApp continua disponível.", "Excluir")) return;
        var id = Working.Id;
        if (!Persist(_document with
            {
                Layouts = _document.Layouts.RemoveAll(x => x.Id == id), ActiveLayoutId = DashboardLayout.FactoryId,
                FavoriteLayoutId = _document.FavoriteLayoutId == id ? null : _document.FavoriteLayoutId
            })) return;
        _saved = _factory;
        _history.Reset(_factory);
        Show(_factory, animate: true);
        Toast($"Layout “{name}” excluído.");
    }

    /// <summary>The chosen widgets go back to the factory: place, size and look. Copies and added widgets only lose their formatting.</summary>
    public void RestoreWidgets()
    {
        var restored = _selection.Select(Working.Find).OfType<WidgetPlacement>().Select(w =>
            _factory.Find(w.Id) is { } original ? original : w with { Style = Bag.Of(w.Style.Where(x => !StyleCatalog.IsFormatting(x.Key))) }).ToList();
        if (restored.Count == 0) return;
        var next = Working.Replace(restored);
        Commit(next with { Widgets = LayoutEngine.Resolve(next.Widgets, _selection) }, restored.Count == 1 ? "Restaurar widget" : "Restaurar widgets");
    }

    // ───────────────────────── import and export ─────────────────────────

    public async Task ExportAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = $"layout-{Screen}-{Slug(Working.Name)}" };
            picker.FileTypeChoices.Add("Layout do FinanceApp", [".json"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            await Windows.Storage.FileIO.WriteTextAsync(file, LayoutJson.Export(Screen, Working));
            Toast($"Layout exportado: {file.Name}. Ele não leva valores nem dados da sua conta.");
        }
        catch (Exception ex) { Error($"Não foi possível exportar: {ex.Message}"); }
    }

    public async Task ImportAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.FileTypeFilter.Add(".json");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;
            var properties = await file.GetBasicPropertiesAsync();
            if (properties.Size > 1_000_000) { Error("O arquivo é grande demais para ser um layout."); return; }
            await ImportTextAsync(await Windows.Storage.FileIO.ReadTextAsync(file));
        }
        catch (Exception ex) { Error($"Não foi possível importar: {ex.Message}"); }
    }

    /// <summary>Shows what the file holds and what was left out, and adds its layouts only when the person confirms.</summary>
    private async Task ImportTextAsync(string json)
    {
        var read = LayoutJson.Read(json, Screen);
        if (read.Document is not { } incoming) { Error(read.Error ?? "Layout inválido."); return; }
        if (incoming.Layouts.Count == 0) { Error("O arquivo não tem nenhum layout."); return; }
        if (XamlRoot is null) return;

        var lines = new StackPanel { Spacing = 8 };
        foreach (var layout in incoming.Layouts)
        {
            var shown = layout.Widgets.Count(x => !x.Hidden);
            var theme = StyleCatalog.DashboardThemes.GetValueOrDefault(layout.Theme)?.Name ?? "FinanceApp";
            var text = Parts.Text($"“{layout.Name}” · {shown} widgets visíveis" + (layout.Widgets.Count > shown ? $", {layout.Widgets.Count - shown} ocultos" : "") + $" · tema {theme}", "FaBodyText", 15, "FaInkBrush");
            text.TextWrapping = TextWrapping.Wrap;
            lines.Children.Add(text);
        }
        foreach (var note in read.Notes)
        {
            var text = Parts.Text(note, "FaMutedText", 13.5, "FaAmberBrush");
            text.TextWrapping = TextWrapping.Wrap;
            lines.Children.Add(text);
        }
        var info = Parts.Text("Os layouts entram como novos, ao lado dos seus; nada é substituído. Só a aparência muda: valores e filtros vêm da sua conta.", "FaMutedText", 13.5);
        info.TextWrapping = TextWrapping.Wrap;
        lines.Children.Add(info);
        var (dialog, _) = DesignedDialog.Create(XamlRoot, "IMPORTAR LAYOUT", $"Importar para {Screens.Name(Screen)}?", "Importar", lines);
        if (await Services.ContentDialogExtensions.ShowSafelyAsync(dialog, XamlRoot) != ContentDialogResult.Primary) return;

        if (IsDirty)
        {
            var choice = await AskUnsavedAsync();
            if (choice == Unsaved.KeepEditing) return;
            if (choice == Unsaved.Save && !await SaveAsync()) return;
        }
        var added = incoming.Layouts.Select(x => x with { Id = NewLayoutId(), Name = UniqueName(x.Name) }).ToList();
        var document = _document;
        foreach (var layout in added) document = document with { Layouts = document.Layouts.Add(layout) };
        if (!Persist(document with { ActiveLayoutId = added[0].Id })) return;
        if (!IsEditing) Unlock();
        _saved = added[0];
        _history.Reset(added[0]);
        Show(added[0], animate: true);
        Toast(added.Count == 1 ? $"Layout “{added[0].Name}” importado." : $"{added.Count} layouts importados.");
    }

    private static string Slug(string name) => string.Concat(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-')).Trim('-');

    private static void Error(string message)
    {
        if (App.Host.Services.GetService(typeof(Services.InfoBarService)) is Services.InfoBarService toasts) toasts.Error(message);
    }

    // ───────────────────────── leaving ─────────────────────────

    /// <summary>Before the screen changes: the dashboard on display is locked, asking first about unsaved changes. False keeps the person here.</summary>
    /// <summary>A dashboard has changes that are not saved yet.</summary>
    public static bool AnyDirty => Hosts.Select(x => x.TryGetTarget(out var h) ? h : null).OfType<StudioHost>().Any(h => h.IsDirty);

    public static async Task<bool> LeaveAsync()
    {
        foreach (var host in Hosts.Select(x => x.TryGetTarget(out var h) ? h : null).OfType<StudioHost>().Where(h => h.IsEditing).ToList())
            if (!await host.LockAsync()) return false;
        return true;
    }
}
