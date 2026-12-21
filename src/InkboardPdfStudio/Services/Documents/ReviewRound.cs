namespace InkboardPdfStudio.Services.Documents;

/// <summary>A short-lived pass through a fixed, ordered subset of the current review list.</summary>
internal sealed class ReviewRound
{
    private ReviewItem[] _items;
    private readonly ReviewAgainIndex? _saved;
    private readonly Stack<(bool Again, bool PreviouslySaved)> _answers = [];
    private readonly List<ReviewItem> _again = [];

    internal ReviewRound(IReadOnlyList<ReviewItem> items, ReviewAgainIndex? saved = null)
    {
        if (items.Count == 0) throw new ArgumentException("At least one item is required.", nameof(items));
        _saved = saved;
        _items = items.ToArray();
        Total = items.Count;
    }

    internal int Pass { get; private set; } = 1;
    internal int Total { get; }
    internal int Count => _items.Length;
    internal int Reviewed => _answers.Count;
    internal int Remembered => Total - Count + Reviewed - _again.Count;
    internal int Again => _again.Count;
    internal bool Complete => Reviewed == Count;
    internal ReviewItem? Current => Complete ? null : _items[Reviewed];

    internal bool Answer(bool again)
    {
        if (Current is not { } item) return false;
        if (again) _again.Add(item);
        _answers.Push((again, _saved?.Set(item, again) == true));
        return true;
    }

    // Back is deliberately independent of PDF undo. Repeated and identical
    // annotations are still separate items in the user's reading order.
    internal bool Back()
    {
        if (!_answers.TryPop(out var answer)) return false;
        if (answer.Again) _again.RemoveAt(_again.Count - 1);
        _saved?.Set(_items[Reviewed], answer.PreviouslySaved);
        return true;
    }

    internal bool Repeat()
    {
        if (!Complete || Again == 0) return false;
        _items = _again.ToArray();
        _answers.Clear();
        _again.Clear();
        Pass++;
        return true;
    }
}
