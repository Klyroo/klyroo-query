using Microsoft.EntityFrameworkCore;

namespace Klyroo.Query.EntityFrameworkCore;

/// <summary>
/// Convenience extensions for executing <see cref="DataListSchema{T}"/> requests directly against Entity Framework Core queries
/// (such as a <see cref="DbSet{T}"/> or <c>AsNoTracking()</c> query) in a single call.
/// </summary>
public static class EfDataListExtensions
{
    /// <summary>
    /// Executes <paramref name="request"/> asynchronously against an Entity Framework Core <see cref="IQueryable{T}"/>:
    /// applies search, filters, sorting, paging (offset or cursor), optional total count, and facets, returning the complete <see cref="DataListResult{T}"/>.
    /// </summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="schema">The schema describing the fields, filters, sorting, and limits.</param>
    /// <param name="source">An Entity Framework Core query (for example <c>db.Orders.AsNoTracking()</c> or <c>db.Orders</c>).</param>
    /// <param name="request">The request to execute.</param>
    /// <param name="cancellationToken">Cancels the database calls.</param>
    public static ValueTask<DataListResult<T>> ExecuteAsync<T>(
        this DataListSchema<T> schema,
        IQueryable<T> source,
        DataListRequest request,
        CancellationToken cancellationToken = default) =>
        schema.ExecuteAsync(source, request, EfAsyncQueryExecutor.Instance, cancellationToken);

    /// <summary>
    /// Creates a <see cref="DataListProvider{T}"/> that executes requests asynchronously against an Entity Framework Core <see cref="IQueryable{T}"/>.
    /// </summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="schema">The schema describing the fields, filters, sorting, and limits.</param>
    /// <param name="source">An Entity Framework Core query (for example <c>db.Orders.AsNoTracking()</c> or <c>db.Orders</c>).</param>
    public static DataListProvider<T> ToEfProvider<T>(
        this DataListSchema<T> schema,
        IQueryable<T> source) =>
        schema.ToProvider(source, EfAsyncQueryExecutor.Instance);
}
