namespace FinanceApp.Infrastructure.FinanceSync;

/// <summary>
/// Category of an imported entry, learnt from the entries the user already categorised (newest first). The same text wins,
/// then the same text without numbers ("Drogasil1105", "Pao de Acucar-0018"), then the first word when at least two
/// different texts start with it and all agree. Anything else stays without a category: nothing is guessed. Pure.
/// </summary>
public sealed class CategoryMemory
{
    private readonly Dictionary<string, Guid> _exact = [];
    private readonly Dictionary<string, Guid> _letters = [];
    private readonly Dictionary<string, (Guid? Category, HashSet<string> Texts)> _words = [];

    public CategoryMemory(IEnumerable<(string Description, Guid Category)> newestFirst)
    {
        foreach (var (description, category) in newestFirst)
        {
            _exact.TryAdd(BatchRules.Normalize(description), category);
            var letters = Letters(description);
            if (letters.Length == 0)
                continue;
            // Only the latest choice for a text counts, also for its first word.
            if (!_letters.TryAdd(letters, category) || FirstWord(letters) is not { } word)
                continue;
            if (!_words.TryGetValue(word, out var known))
                _words[word] = (category, [letters]);
            else
            {
                known.Texts.Add(letters);
                _words[word] = (known.Category == category ? category : null, known.Texts);
            }
        }
    }

    public Guid? For(string description)
    {
        if (_exact.TryGetValue(BatchRules.Normalize(description), out var category))
            return category;
        var letters = Letters(description);
        if (_letters.TryGetValue(letters, out category))
            return category;
        return FirstWord(letters) is { } word && _words.TryGetValue(word, out var known) && known.Texts.Count >= 2 ? known.Category : null;
    }

    private static string Letters(string description)
    {
        var text = BatchRules.Normalize(description);
        // The tax of a foreign purchase is a tax whatever was bought.
        if (text.StartsWith("iof de ", StringComparison.Ordinal))
            return "iof de";
        return string.Join(' ', new string([.. text.Select(c => char.IsLetter(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string? FirstWord(string letters)
    {
        // "transferencia recebida pelo pix" and the like name the operation, not who is on the other side.
        var word = letters.Split(' ')[0];
        return word.Length >= 4 && word is not ("transferencia" or "pagamento" or "compra" or "pix") ? word : null;
    }
}
