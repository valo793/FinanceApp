using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// Account card identity (logo, full card image, surface variant). The accounts contract has no
/// image field, so this lives on this device only: %LOCALAPPDATA%\FinanceApp\card-art\{accountId}.*
/// Nothing here is sent to the API.
/// </summary>
public static class CardArtStore
{
    public enum Slot { Logo, Card }

    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinanceApp", "card-art");

    private static string FileFor(Guid id, Slot slot, string ext) => Path.Combine(Root, $"{id:N}-{slot.ToString().ToLowerInvariant()}{ext}");

    private static string? Find(Guid id, Slot slot)
    {
        if (!Directory.Exists(Root)) return null;
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp" })
        {
            var path = FileFor(id, slot, ext);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public static ImageSource? Load(Guid id, Slot slot)
    {
        var path = Find(id, slot);
        if (path is null) return null;
        // Load through a stream so the file is not locked and a replacement shows immediately.
        var bitmap = new BitmapImage();
        using var stream = File.OpenRead(path);
        var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        stream.CopyTo(ras.AsStreamForWrite());
        ras.Seek(0);
        bitmap.SetSource(ras);
        return bitmap;
    }

    public static async Task SaveAsync(Guid id, Slot slot, string sourcePath)
    {
        Directory.CreateDirectory(Root);
        Remove(id, slot);
        var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        await using var src = File.OpenRead(sourcePath);
        await using var dst = File.Create(FileFor(id, slot, string.IsNullOrEmpty(ext) ? ".png" : ext));
        await src.CopyToAsync(dst);
    }

    public static void Remove(Guid id, Slot slot)
    {
        var path = Find(id, slot);
        while (path is not null)
        {
            File.Delete(path);
            path = Find(id, slot);
        }
    }

    public static bool Has(Guid id, Slot slot) => Find(id, slot) is not null;

    // ── surface variant (plum / raised / paper) ──

    private static string VariantFile(Guid id) => Path.Combine(Root, $"{id:N}.json");

    public static string? LoadVariant(Guid id)
    {
        try
        {
            var path = VariantFile(id);
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<VariantDoc>(File.ReadAllText(path))?.Variant;
        }
        catch (Exception) { return null; }
    }

    public static void SaveVariant(Guid id, string variant)
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(VariantFile(id), JsonSerializer.Serialize(new VariantDoc(variant)));
    }

    private sealed record VariantDoc(string Variant);

    /// <summary>Opens a picker for a PNG/JPG and returns its path, or null when cancelled.</summary>
    public static async Task<string?> PickImageAsync()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker
        {
            ViewMode = Windows.Storage.Pickers.PickerViewMode.Thumbnail,
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary
        };
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp" }) picker.FileTypeFilter.Add(ext);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    public static ImageSource? FromPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        var bitmap = new BitmapImage();
        using var stream = File.OpenRead(path);
        var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        stream.CopyTo(ras.AsStreamForWrite());
        ras.Seek(0);
        bitmap.SetSource(ras);
        return bitmap;
    }

    public static string TypeLabel(string accountType) => accountType?.ToLowerInvariant() switch
    {
        "checking" => "Conta corrente",
        "savings" => "Poupança",
        "credit_card" => "Cartão de crédito",
        "investment" or "brokerage" => "Corretora",
        "wallet" or "cash" => "Carteira",
        null or "" => "Conta",
        var other => char.ToUpper(other[0]) + other[1..].Replace('_', ' ')
    };
}
