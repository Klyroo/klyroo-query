namespace Klyroo.Query;

/// <summary>Value equality for the collection members of the records (records compare lists and dictionaries by reference otherwise).</summary>
internal static class SequenceEquality
{
    public static bool Equal<T>(IReadOnlyList<T> a, IReadOnlyList<T> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Count != b.Count) return false;
        var comparer = EqualityComparer<T>.Default;
        for (var i = 0; i < a.Count; i++)
            if (!comparer.Equals(a[i], b[i])) return false;
        return true;
    }

    public static int Hash<T>(IReadOnlyList<T> list)
    {
        var hash = new HashCode();
        foreach (var item in list) hash.Add(item);
        return hash.ToHashCode();
    }

    public static bool EqualDictionaries<TValue>(IReadOnlyDictionary<string, TValue>? a, IReadOnlyDictionary<string, TValue>? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null || a.Count != b.Count) return false;
        var comparer = EqualityComparer<TValue>.Default;
        foreach (var (key, value) in a)
            if (!b.TryGetValue(key, out var other) || !comparer.Equals(value, other)) return false;
        return true;
    }

    public static int HashDictionary<TValue>(IReadOnlyDictionary<string, TValue>? dictionary)
    {
        if (dictionary is null || dictionary.Count == 0) return 0;
        var hash = 0;
        foreach (var (key, value) in dictionary) hash ^= HashCode.Combine(key, value);
        return hash;
    }
}
