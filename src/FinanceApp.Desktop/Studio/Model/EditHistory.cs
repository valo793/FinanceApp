namespace FinanceApp.Desktop.Studio.Model;

/// <summary>
/// Undo and redo over whole states. States are immutable, so keeping each one is cheap and an undo can never
/// leave the layout half changed. A gesture (a drag, a slider) records one step: <see cref="Push"/> with the same
/// <c>merge</c> key replaces the last step instead of adding one.
/// </summary>
public sealed class EditHistory<T>(T initial, int capacity = 200) where T : class
{
    private readonly List<(T State, string Label)> _undo = [];
    private readonly List<(T State, string Label)> _redo = [];
    private string? _mergeKey;

    public T Current { get; private set; } = initial;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public string? UndoLabel => _undo.Count > 0 ? _undo[^1].Label : null;
    public string? RedoLabel => _redo.Count > 0 ? _redo[^1].Label : null;

    public void Push(T state, string label, string? merge = null)
    {
        if (ReferenceEquals(state, Current)) return;
        if (merge is null || merge != _mergeKey || _undo.Count == 0)
        {
            _undo.Add((Current, label));
            if (_undo.Count > capacity) _undo.RemoveAt(0);
        }
        _mergeKey = merge;
        _redo.Clear();
        Current = state;
    }

    /// <summary>Ends a merged gesture, so the next change is a new step.</summary>
    public void Seal() => _mergeKey = null;

    public T Undo()
    {
        if (_undo.Count == 0) return Current;
        var (state, label) = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add((Current, label));
        _mergeKey = null;
        return Current = state;
    }

    public T Redo()
    {
        if (_redo.Count == 0) return Current;
        var (state, label) = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add((Current, label));
        _mergeKey = null;
        return Current = state;
    }

    /// <summary>Forgets the steps that could be redone (a preview that was taken back).</summary>
    public void DropRedo() => _redo.Clear();

    /// <summary>Starts over from a state, forgetting every step.</summary>
    public void Reset(T state)
    {
        _undo.Clear();
        _redo.Clear();
        _mergeKey = null;
        Current = state;
    }
}
