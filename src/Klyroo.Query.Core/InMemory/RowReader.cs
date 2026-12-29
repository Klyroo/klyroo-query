using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Runtime.InteropServices;

namespace Klyroo.Query;

/// <summary>
/// Reads one value of a row and orders or counts rows by it, for the in-memory executor. The value keeps its own type where the schema knows it
/// (<see cref="Typed{TValue}"/>, bound in the generic method that declares the field, so nothing is instantiated by reflection), and is boxed for the others:
/// a path with a link that can be null, or a type without an order of its own.
/// </summary>
internal abstract class RowReader<T>
{
    /// <summary>Orders two rows: nulls last whatever the direction, the direction flips only the order of the values.</summary>
    public abstract int Compare(T a, T b, bool descending);

    /// <summary>The order of a row against a value of the field, which is read back from a cursor.</summary>
    public abstract Func<T, int> CompareTo(object? value, bool descending);

    public abstract IOrderedEnumerable<T> OrderBy(IEnumerable<T> rows, bool descending);

    public abstract IOrderedEnumerable<T> ThenBy(IOrderedEnumerable<T> rows, bool descending);

    /// <summary>
    /// The first <paramref name="count"/> rows in the order of this reader, then <paramref name="then"/>, then the position in <paramref name="rows"/>: what a stable sort
    /// followed by <c>Take</c> gives, in one pass that keeps <paramref name="count"/> rows. With <paramref name="fromEnd"/>, the last rows, still in that order.
    /// </summary>
    /// <param name="rows">The rows.</param>
    /// <param name="match">Which rows are part of the result, or <see langword="null"/> for all of them.</param>
    /// <param name="window">Which rows of the result can be selected (the side of a cursor), or <see langword="null"/> for all of them.</param>
    /// <param name="count">How many rows to select.</param>
    /// <param name="descending">The direction of this reader.</param>
    /// <param name="then">The order of two rows with the same value, or <see langword="null"/>.</param>
    /// <param name="fromEnd">Selects the last rows instead of the first ones.</param>
    /// <param name="matching">How many rows match, inside the window or not.</param>
    public abstract List<T> Select(
        IReadOnlyList<T> rows, Func<T, bool>? match, Func<T, bool>? window, int count, bool descending, Comparison<T>? then, bool fromEnd, out int matching);

    /// <summary>
    /// Counts the rows of each value, by the text of the value, or returns <see langword="false"/> when two equal values can have different texts
    /// (<c>1.0</c> and <c>1.00</c>), which only the text of every row tells apart.
    /// </summary>
    public abstract bool TryCount(IReadOnlyList<T> rows, Func<T, bool>? match, [NotNullWhen(true)] out Dictionary<string, int>? counts, out int missing);

    /// <summary>
    /// The typed reader of a selector, or <see langword="null"/> when its value has to be read null-safe along a path, is not of the type of the selector
    /// (<c>e =&gt; (object)e.Age</c>), or is of a type that is not compared by its own <see cref="IComparable{T}"/>.
    /// </summary>
    public static RowReader<T>? Create<TValue>(Expression<Func<T, TValue>> selector, FieldAccessor accessor, bool ordinal = false)
    {
        if (accessor.GuardRoot || accessor.Chain is { Length: > 1 } || accessor.Type != typeof(TValue) || !TextConvert.IsSupported(typeof(TValue))) return null;
        IComparer<TValue> values = typeof(TValue) != typeof(string) ? Comparer<TValue>.Default
            : (IComparer<TValue>)(object)(ordinal ? StringComparer.Ordinal : NaturalTextComparer.Instance);
        return new Typed<TValue>(new Lazy<Func<T, TValue>>(selector.Compile), values);
    }

    /// <summary>The reader of any other field, over its boxed value.</summary>
    public static RowReader<T> Boxed(Func<T, object?> getter, bool ordinal = false) =>
        new Typed<object?>(new Lazy<Func<T, object?>>(getter), ordinal ? RowKeyComparer.Instance : SortValueComparer.Ascending);

    private sealed class Typed<TValue>(Lazy<Func<T, TValue>> getter, IComparer<TValue> values) : RowReader<T>
    {
        private static readonly bool OneTextPerValue = HasOneTextPerValue(Nullable.GetUnderlyingType(typeof(TValue)) ?? typeof(TValue));

        private static bool HasOneTextPerValue(Type type) =>
            type == typeof(string) || type == typeof(bool) || type == typeof(char) || type.IsEnum || type == typeof(Guid) || type == typeof(DateOnly) || type == typeof(TimeOnly)
            || (TextConvert.IsNumeric(type) && type != typeof(decimal) && type != typeof(double) && type != typeof(float));

        public override int Compare(T a, T b, bool descending) => Order(getter.Value(a), getter.Value(b), descending);

        public override Func<T, int> CompareTo(object? value, bool descending)
        {
            var read = getter.Value;
            // A cursor made by hand can hold no value for a field that always has one: the end of the list, as for any null.
            if (value is null) return row => read(row) is null ? 0 : -1;
            var bound = (TValue)value;
            return row => Order(read(row), bound, descending);
        }

        public override IOrderedEnumerable<T> OrderBy(IEnumerable<T> rows, bool descending) => rows.OrderBy(getter.Value, new Ordering(this, descending));

        public override IOrderedEnumerable<T> ThenBy(IOrderedEnumerable<T> rows, bool descending) => rows.ThenBy(getter.Value, new Ordering(this, descending));

        private int Order(TValue x, TValue y, bool descending)
        {
            if (x is null) return y is null ? 0 : 1;
            if (y is null) return -1;
            return descending ? values.Compare(y, x) : values.Compare(x, y);
        }

        private sealed class Ordering(Typed<TValue> reader, bool descending) : IComparer<TValue>
        {
            public int Compare(TValue? x, TValue? y) => reader.Order(x!, y!, descending);
        }

        public override List<T> Select(
            IReadOnlyList<T> rows, Func<T, bool>? match, Func<T, bool>? window, int count, bool descending, Comparison<T>? then, bool fromEnd, out int matching)
        {
            var selection = new Selection(this, rows, Math.Min(count, rows.Count), descending, then, fromEnd);
            var read = getter.Value;
            matching = 0;
            // A sample of the rows goes first: the rows kept are then close to the final ones, and nearly every other row is refused by one comparison, also when the
            // list arrives in the opposite order (the newest first, over rows in the order of their id).
            var stride = rows.Count >= 1024 ? 16 : 1;
            for (var i = 0; i < rows.Count; i += stride)
            {
                var row = rows[i];
                if (match is not null && !match(row)) continue;
                matching++;
                if (window is null || window(row)) selection.Offer(read(row), row, i);
            }
            if (stride > 1)
            {
                for (var i = 1; i < rows.Count; i++)
                {
                    if (i % stride == 0) continue;
                    var row = rows[i];
                    if (match is not null && !match(row)) continue;
                    matching++;
                    if (window is null || window(row)) selection.Offer(read(row), row, i);
                }
            }
            return selection.Drain();
        }

        public override bool TryCount(IReadOnlyList<T> rows, Func<T, bool>? match, [NotNullWhen(true)] out Dictionary<string, int>? counts, out int missing)
        {
            counts = null;
            missing = 0;
            if (!OneTextPerValue) return false;

            var read = getter.Value;
            // A null value is counted apart, so it never is a key.
#pragma warning disable CS8714
            var byValue = new Dictionary<TValue, int>();
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (match is not null && !match(row)) continue;
                var value = read(row);
                if (value is null) missing++;
                else CollectionsMarshal.GetValueRefOrAddDefault(byValue, value, out _)++;
            }
#pragma warning restore CS8714

            counts = new Dictionary<string, int>(byValue.Count, StringComparer.Ordinal);
            foreach (var (value, rowsOfValue) in byValue)
            {
                // an empty text is an empty field
                if (TextConvert.Format(value) is { } text) CollectionsMarshal.GetValueRefOrAddDefault(counts, text, out _) += rowsOfValue;
                else missing += rowsOfValue;
            }
            return true;
        }

        /// <summary>A heap of the rows selected so far, the last one of them at the root: a row that comes after it is refused by one comparison.</summary>
        private sealed class Selection(Typed<TValue> reader, IReadOnlyList<T> rows, int capacity, bool descending, Comparison<T>? then, bool fromEnd)
        {
            private readonly (TValue Value, int Index)[] _heap = new (TValue, int)[capacity];
            private int _count;

            public void Offer(TValue value, T row, int index)
            {
                if (_count < _heap.Length)
                {
                    // sift up
                    var i = _count++;
                    while (i > 0)
                    {
                        var parent = (i - 1) / 2;
                        if (Order(value, row, index, _heap[parent]) <= 0) break;
                        _heap[i] = _heap[parent];
                        i = parent;
                    }
                    _heap[i] = (value, index);
                }
                else if (_count > 0 && Order(value, row, index, _heap[0]) < 0)
                {
                    SiftDown(value, row, index);
                }
            }

            /// <summary>Empties the heap: the last row of the selection comes out first.</summary>
            public List<T> Drain()
            {
                var result = new List<T>(_count);
                CollectionsMarshal.SetCount(result, _count);
                var span = CollectionsMarshal.AsSpan(result);
                while (_count > 0)
                {
                    var index = _heap[0].Index;
                    // from the end, the order of the heap is reversed: its last row is the first one of the page
                    span[fromEnd ? span.Length - _count : _count - 1] = rows[index];
                    var last = _heap[--_count];
                    if (_count > 0) SiftDown(last.Value, rows[last.Index], last.Index);
                }
                return result;
            }

            private void SiftDown(TValue value, T row, int index)
            {
                var i = 0;
                while (true)
                {
                    var child = 2 * i + 1;
                    if (child >= _count) break;
                    if (child + 1 < _count)
                    {
                        var right = _heap[child + 1];
                        if (Order(right.Value, rows[right.Index], right.Index, _heap[child]) > 0) child++;
                    }
                    if (Order(value, row, index, _heap[child]) >= 0) break;
                    _heap[i] = _heap[child];
                    i = child;
                }
                _heap[i] = (value, index);
            }

            private int Order(TValue value, T row, int index, in (TValue Value, int Index) other)
            {
                var c = reader.Order(value, other.Value, descending);
                if (c == 0 && then is not null) c = then(row, rows[other.Index]);
                if (c == 0) c = index.CompareTo(other.Index);
                return fromEnd ? -c : c;
            }
        }
    }
}
