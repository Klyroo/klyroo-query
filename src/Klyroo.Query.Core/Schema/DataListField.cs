using System.Linq.Expressions;

namespace Klyroo.Query;

/// <summary>A registered field of the row type.</summary>
internal sealed class DataListField<T>
{
    private Func<T, object?>? _getter;

    public DataListField(
        string key,
        ValueSource source,
        bool sortable,
        DataListFilter? filter,
        IQueryableFieldAdapter<T> queryAdapter,
        bool storesLocalTime = false,
        bool isNotNull = false,
        RowReader<T>? reader = null)
    {
        _reader = reader;
        StoresLocalTime = storesLocalTime;
        IsNotNull = isNotNull;
        Key = key;
        Source = source;
        Sortable = sortable;
        Filter = filter;
        QueryAdapter = queryAdapter;
    }

    public string Key { get; }

    public ValueSource Source { get; }

    /// <summary>The scalar field, or the value read from one element of a collection field.</summary>
    public FieldAccessor Accessor => Source.Value;

    public bool IsCollection => Source.IsCollection;

    /// <summary>The values are numbers, dates, times, GUIDs or booleans (see <see cref="DataListFieldInfo.HasStructuredValue"/>).</summary>
    public bool HasStructuredValue => IsStructuredType(Accessor.UnderlyingType);

    /// <summary>Whether the field is declared <see cref="object"/>, so that only the runtime type of each value tells.</summary>
    public bool IsDeclaredObject => !IsCollection && Accessor.UnderlyingType == typeof(object);

    public static bool IsStructuredType(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return TextConvert.IsNumeric(type) || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly)
            || type == typeof(TimeOnly) || type == typeof(TimeSpan) || type == typeof(Guid) || type == typeof(bool)
            || type == typeof(Int128) || type == typeof(UInt128) || type == typeof(nint) || type == typeof(nuint);
    }

    public bool Sortable { get; }

    /// <summary>The <see cref="DateTime"/> values are wall-clock times in the request time zone, not UTC.</summary>
    public bool StoresLocalTime { get; }

    /// <summary>Whether the field is declared non-null in the database, allowing index-friendly sorting without null-flag prefixes.</summary>
    public bool IsNotNull { get; }

    public DataListFilter? Filter { get; }

    /// <summary>Compile-time generic adapter for reflection-free <c>OrderBy</c>, <c>GroupBy</c>, and <c>Contains</c> query expressions.</summary>
    public IQueryableFieldAdapter<T> QueryAdapter { get; }

    /// <summary>The value of the field for a row, boxed and null-safe along the chain. Compiled once.</summary>
    public Func<T, object?> Getter => IsCollection
        ? throw new InvalidOperationException("A collection field has no single value; it cannot be sorted.")
        : _getter ??= Compile();

    private RowReader<T>? _reader;

    /// <summary>Orders and counts rows by the field, without boxing its values where its type is known.</summary>
    public RowReader<T> Reader => _reader ??= RowReader<T>.Boxed(Getter);

    private Func<T, IEnumerable<object?>>? _values;

    /// <summary>Every value of the field for a row: one for a scalar, one per element for a collection. Compiled once.</summary>
    public Func<T, IEnumerable<object?>> Values => _values ??= Source.CompileValues<T>();

    private Func<T, object?> Compile()
    {
        var p = Expression.Parameter(typeof(T), "e");
        var body = Accessor.BindBoxed(p, nullSafe: true);
        return Expression.Lambda<Func<T, object?>>(body, p).Compile();
    }
}
