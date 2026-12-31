using System.Text.Json;
using System.Text.Json.Serialization;

namespace Klyroo.Query;

/// <summary>The 15 comparison operators of a filter rule. Each filter kind allows a subset (see <see cref="DataListFilter"/>).</summary>
[JsonConverter(typeof(WireEnumConverter<FilterOperator>))]
public enum FilterOperator
{
    /// <summary>Text contains the value. In memory it ignores case and accents (invariant culture); on a database it follows the collation of the column.</summary>
    Contains,
    /// <summary>The field equals the value.</summary>
    Is,
    /// <summary>The field equals any value of a list.</summary>
    IsAnyOf,
    /// <summary>Negation of <see cref="IsAnyOf"/>: the field equals none of the values.</summary>
    IsNot,
    /// <summary>Greater than.</summary>
    Gt,
    /// <summary>Greater than or equal.</summary>
    Gte,
    /// <summary>Less than.</summary>
    Lt,
    /// <summary>Less than or equal.</summary>
    Lte,
    /// <summary>Between two bounds, both inclusive; either bound may be missing.</summary>
    Between,
    /// <summary>Strictly before a date: before the start of the day, hour, minute or second of the value.</summary>
    Before,
    /// <summary>Strictly after a date: at or after the end of the day, hour, minute or second of the value.</summary>
    After,
    /// <summary>The field is null or an empty string.</summary>
    IsEmpty,
    /// <summary>The field is neither null nor an empty string.</summary>
    IsNotEmpty,
    /// <summary>
    /// Text starts with the value. Like <see cref="Contains"/>, in memory it ignores case and accents (invariant culture), and on a database it follows the
    /// provider's translation of <see cref="string.StartsWith(string)"/> (a <c>LIKE 'value%'</c> with <c>%</c> and <c>_</c> escaped, which an index on the column
    /// can serve). Text filters allow it only when <see cref="DataListFilter.WithOperators"/> names it.
    /// </summary>
    StartsWith,
    /// <summary>
    /// Text ends with the value. Like <see cref="Contains"/>, in memory it ignores case and accents (invariant culture), and on a database it follows the
    /// provider's translation of <see cref="string.EndsWith(string)"/> (a <c>LIKE '%value'</c> with <c>%</c> and <c>_</c> escaped). Text filters allow it only
    /// when <see cref="DataListFilter.WithOperators"/> names it.
    /// </summary>
    EndsWith,
}

/// <summary>The five kinds of filter a field can have.</summary>
[JsonConverter(typeof(WireEnumConverter<FilterKind>))]
public enum FilterKind
{
    /// <summary>Free text on a string field.</summary>
    Text,
    /// <summary>A pick from a set of values (strings, enums, numbers, booleans, ids).</summary>
    Option,
    /// <summary>True or false.</summary>
    Boolean,
    /// <summary>A number or a range of numbers.</summary>
    Number,
    /// <summary>A date or a range of dates.</summary>
    Date,
}

/// <summary>How the children of a filter group combine.</summary>
[JsonConverter(typeof(WireEnumConverter<FilterCombinator>))]
public enum FilterCombinator
{
    /// <summary>Every child must match.</summary>
    And,
    /// <summary>At least one child must match.</summary>
    Or,
}

/// <summary>The precision a date filter edits; a day is carried as a <see cref="FilterValue.Date"/>, anything finer as a <see cref="FilterValue.Moment"/>.</summary>
[JsonConverter(typeof(WireEnumConverter<DateGranularity>))]
public enum DateGranularity
{
    /// <summary>A calendar day.</summary>
    Day,
    /// <summary>An hour.</summary>
    Hour,
    /// <summary>A minute.</summary>
    Minute,
    /// <summary>A second.</summary>
    Second,
}

/// <summary>How a data list shows its rows.</summary>
[JsonConverter(typeof(WireEnumConverter<DataListLayout>))]
public enum DataListLayout
{
    /// <summary>One row per record (URL value <c>table</c>).</summary>
    Table,
    /// <summary>A grid of cards (URL value <c>grid</c>).</summary>
    Grid,
}

/// <summary>Whether a facet counts with its own filter applied.</summary>
[JsonConverter(typeof(WireEnumConverter<FacetMode>))]
public enum FacetMode
{
    /// <summary>The facet's own filter is removed before counting, so the other options stay visible (default).</summary>
    ExcludeSelf,
    /// <summary>The facet's own filter stays applied.</summary>
    IncludeSelf,
}

/// <summary>What <see cref="DataListSchema.Sanitize(DataListRequest, DataListPagingPolicy)"/> does with a request that has no paging.</summary>
public enum DataListPagingPolicy
{
    /// <summary><see cref="DataListPaging.None"/> is kept: the request returns every matching row. For server code (an export, a total).</summary>
    Keep,
    /// <summary><see cref="DataListPaging.None"/> becomes the first page of <see cref="DataListSchema.DefaultPageSize"/> rows. For an endpoint that takes requests from clients.</summary>
    RequirePage,
}

/// <summary>How SQL queries built by <see cref="QueryableDataList"/> order null values when sorting.</summary>
public enum DataListNullOrder
{
    /// <summary>
    /// Nulls sort last in both ascending and descending directions (the default, matching in-memory execution).
    /// For nullable columns this emits a <c>CASE WHEN col IS NULL THEN 1 ELSE 0 END</c> ordering prefix.
    /// </summary>
    NullsLast,
    /// <summary>
    /// Uses the database's native null ordering without a <c>CASE WHEN ... IS NULL</c> prefix, allowing SQL indexes on nullable columns to be used directly.
    /// </summary>
    DatabaseDefault,
}

/// <summary>Enums on the wire: camelCase strings matching the URL names (<c>isAnyOf</c>, <c>grid</c>); an integer is rejected.</summary>
internal sealed class WireEnumConverter<TEnum>() : JsonStringEnumConverter<TEnum>(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
    where TEnum : struct, Enum;
