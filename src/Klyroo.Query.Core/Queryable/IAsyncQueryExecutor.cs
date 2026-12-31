namespace Klyroo.Query;

/// <summary>
/// Provider-agnostic asynchronous executor for <see cref="IQueryable{T}"/> queries built by <see cref="QueryableDataList"/>.
/// Implemented by database integration packages such as <c>Klyroo.Query.EntityFrameworkCore</c>.
/// </summary>
public interface IAsyncQueryExecutor
{
    /// <summary>Asynchronously counts the rows of <paramref name="query"/>.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="query">The query to count.</param>
    /// <param name="cancellationToken">Cancels the asynchronous operation.</param>
    ValueTask<int> CountAsync<T>(IQueryable<T> query, CancellationToken cancellationToken = default);

    /// <summary>Asynchronously materializes the rows of <paramref name="query"/> into a list.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="query">The query to materialize.</param>
    /// <param name="cancellationToken">Cancels the asynchronous operation.</param>
    ValueTask<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken cancellationToken = default);
}
