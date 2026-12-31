namespace Klyroo.Query;

/// <summary>
/// Binds a <see cref="DataListState"/> to the URL query string through <see cref="QueryState"/> and <see cref="DataListStateQuery"/>.
/// Claims the prefix, reads the current state from the URL, writes diffs in a single batched navigation (removing cleared or defaulted keys while
/// leaving unrelated query parameters untouched), raises <see cref="Changed"/> when the state changes, and builds static-SSR links via <see cref="HrefWith"/>.
/// Create one with <see cref="QueryState.BindDataList"/> and dispose it with the component that owns it.
/// </summary>
public sealed class QueryDataListState : IDisposable
{
    private readonly QueryState _state;
    private readonly DataListSchema _schema;
    private readonly string _prefix;
    private readonly DataListQueryOptions _options;
    private readonly string? _timeZone;
    private readonly QueryClaim _claim;
    private readonly IDisposable _subscription;
    private DataListState _known;

    internal QueryDataListState(
        QueryState state,
        DataListSchema schema,
        string owner,
        string? prefix,
        QueryHistory history,
        DataListQueryOptions? options,
        string? timeZone)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(schema);
        _state = state;
        _schema = schema;
        _prefix = prefix ?? "";
        _options = options ?? DataListQueryOptions.Default;
        _timeZone = timeZone;
        History = history;
        _claim = state.Claim(_prefix, owner);
        _known = Read();
        _subscription = state.Subscribe(_prefix, OnKeysChanged);
    }

    /// <summary>The prefix of the bound keys, or empty for unprefixed keys.</summary>
    public string Prefix => _prefix;

    /// <summary>The default history mode used by <see cref="Set(DataListState, QueryHistory?)"/> and <see cref="Update"/>.</summary>
    public QueryHistory History { get; }

    /// <summary>Raised when the bound <see cref="DataListState"/> changes, through a write or through the URL.</summary>
    public event Action? Changed;

    /// <summary>The current <see cref="DataListState"/> read from the URL (including pending writes of the current handler).</summary>
    public DataListState Value
    {
        get
        {
            _claim.ThrowIfConflicted();
            return Read();
        }
    }

    /// <summary>Writes <paramref name="state"/> to the URL in a single batched navigation, removing keys that returned to schema defaults.</summary>
    /// <param name="state">The new data list state.</param>
    /// <param name="history">Whether the change pushes a history entry; uses <see cref="History"/> when <see langword="null"/>.</param>
    /// <returns><see langword="false"/> when nothing was written because the renderer is not interactive.</returns>
    public bool Set(DataListState state, QueryHistory? history = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        _claim.ThrowIfConflicted();
        return _state.SetMany(BuildChanges(state), history ?? History);
    }

    /// <summary>Transforms the current <see cref="Value"/> with <paramref name="change"/> and writes the resulting state to the URL.</summary>
    public bool Update(Func<DataListState, DataListState> change, QueryHistory? history = null)
    {
        ArgumentNullException.ThrowIfNull(change);
        return Set(change(Value), history);
    }

    /// <summary>Builds the relative URL (path and query) representing <paramref name="state"/>, for static SSR links.</summary>
    public string HrefWith(DataListState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _claim.ThrowIfConflicted();
        return _state.HrefWith(BuildChanges(state));
    }

    /// <summary>Throws if the prefix claim conflicted with another live component after render.</summary>
    public void ThrowIfConflicted() => _claim.ThrowIfConflicted();

    /// <summary>Judges deferred prefix conflicts once the render that created this binding has completed. Call from <c>OnAfterRender</c>.</summary>
    public void CheckAfterRender() => _claim.CheckAfterRender();

    /// <summary>Stops following the URL and releases the prefix claim.</summary>
    public void Dispose()
    {
        _subscription.Dispose();
        _claim.Dispose();
    }

    private DataListState Read() =>
        DataListStateQuery.FromQuery(_state.Snapshot(_prefix), _schema, _options, string.IsNullOrEmpty(_prefix) ? null : _prefix, _timeZone);

    private List<KeyValuePair<string, string?>> BuildChanges(DataListState state)
    {
        var prefixOrNull = string.IsNullOrEmpty(_prefix) ? null : _prefix;
        var desired = DataListStateQuery.ToQuery(state, _schema, _options, prefixOrNull);
        var changes = new List<KeyValuePair<string, string?>>(desired.Count + 4);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // Remove any previously written data-list key that is no longer present in the new state (leave unrelated keys untouched).
        foreach (var (key, _) in _state.Snapshot(_prefix))
        {
            if (DataListStateQuery.IsManagedKey(key, prefixOrNull, _options) && !desired.ContainsKey(key) && seen.Add(key))
                changes.Add(new KeyValuePair<string, string?>(key, null));
        }

        foreach (var (key, value) in desired)
        {
            changes.Add(new KeyValuePair<string, string?>(key, value));
        }

        return changes;
    }

    private void OnKeysChanged(IReadOnlyList<string> keys)
    {
        var prefixOrNull = string.IsNullOrEmpty(_prefix) ? null : _prefix;
        if (_options.Codec is null && !keys.Any(k => DataListStateQuery.IsManagedKey(k, prefixOrNull, _options))) return;
        var current = Read();
        if (current == _known) return;
        _known = current;
        Changed?.Invoke();
    }
}
