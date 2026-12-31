using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace Klyroo.Query;

/// <summary>A value carried in a closure-like holder, so that a database provider sees a member access (and emits a parameter) rather than a literal.</summary>
internal sealed class ValueBox(object? value)
{
    public readonly object? Value = value;

    public static readonly FieldInfo ValueField = typeof(ValueBox).GetField(nameof(Value))!;
}

/// <summary>Case and accent insensitive substring search, in the invariant culture, for in-memory evaluation.</summary>
internal static class TextFold
{
    public const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    public static bool Contains(string haystack, string needle) =>
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(haystack, needle, Options) >= 0;

    public static bool StartsWith(string text, string prefix) => CultureInfo.InvariantCulture.CompareInfo.IsPrefix(text, prefix, Options);

    public static bool EndsWith(string text, string suffix) => CultureInfo.InvariantCulture.CompareInfo.IsSuffix(text, suffix, Options);
}

/// <summary>
/// Builds <c>Expression&lt;Func&lt;T, bool&gt;&gt;</c> predicates from a filter tree and a search term. Two flavours of the same definition:
/// <list type="bullet">
/// <item><description><b>In memory</b> (<c>inMemory: true</c>): null guards along every path, and text <c>contains</c> and search that ignore case and accents
/// (<c>CompareInfo.IndexOf</c> with <c>IgnoreCase | IgnoreNonSpace</c>, invariant culture).</description></item>
/// <item><description><b>Raw</b> (<c>inMemory: false</c>), for the IQueryable applier: the expression as written, <c>string.Contains</c> without any
/// <c>ToLower</c> (the database collation decides about case and accents), no null guards, values read through <see cref="ValueBox"/> members so that
/// providers emit parameters, and compile-time typed <c>array.Contains(x)</c> for lists (an <c>IN</c> clause).</description></item>
/// </list>
/// Dates are half-open ranges <c>[start, next)</c> computed in the request's time zone.
/// </summary>
internal static class FilterExpressions
{
    private static readonly MethodInfo StringContains = typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!;
    private static readonly MethodInfo StringStartsWith = typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string)])!;
    private static readonly MethodInfo StringEndsWith = typeof(string).GetMethod(nameof(string.EndsWith), [typeof(string)])!;
    private static readonly MethodInfo FoldStartsWith = typeof(TextFold).GetMethod(nameof(TextFold.StartsWith))!;
    private static readonly MethodInfo FoldEndsWith = typeof(TextFold).GetMethod(nameof(TextFold.EndsWith))!;
    private static readonly MethodInfo IndexOf = typeof(CompareInfo).GetMethod(nameof(CompareInfo.IndexOf), [typeof(string), typeof(string), typeof(CompareOptions)])!;

    /// <summary>
    /// The predicate for the search and the filter tree, or <see langword="null"/> when nothing restricts the rows. Query-only rules, unknown keys,
    /// invalid rules and the rules of <paramref name="excludeKey"/> are skipped.
    /// </summary>
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(DateOnly))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(TimeOnly))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(DateTime))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(DateTimeOffset))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(TimeSpan))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(decimal))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(Guid))]
    public static Expression<Func<T, bool>>? Rows<T>(
        DataListSchema<T> schema, DataListFilterGroup filter, DataListSearch? search, string? excludeKey, bool inMemory, TimeZoneInfo? zone = null)
    {
        var p = Expression.Parameter(typeof(T), "e");
        var body = And(Search(schema, search, p, inMemory), Group(schema, filter, p, excludeKey, inMemory, zone ?? TimeZoneInfo.Utc));
        return body is null ? null : Expression.Lambda<Func<T, bool>>(body, p);
    }

    private static Expression? Search<T>(DataListSchema<T> schema, DataListSearch? search, ParameterExpression p, bool inMemory)
    {
        var term = search?.Term?.Trim();
        if (string.IsNullOrEmpty(term)) return null;
        Expression? any = null;
        foreach (var source in schema.SearchSources)
            any = Or(any, source.Exists(p, inMemory, v => ContainsText(v, term, inMemory)));
        return any;
    }

    private static Expression? Group<T>(DataListSchema<T> schema, DataListFilterGroup group, ParameterExpression p, string? excludeKey, bool inMemory, TimeZoneInfo zone)
    {
        Expression? result = null;
        foreach (var child in group.Children)
        {
            var node = child switch
            {
                FilterRule rule => Rule(schema, rule, p, excludeKey, inMemory, zone),
                DataListFilterGroup nested => Group(schema, nested, p, excludeKey, inMemory, zone),
                _ => null,
            };
            if (node is null) continue;
            result = group.Combinator == FilterCombinator.Or ? Or(result, node) : And(result, node);
        }
        return result;
    }

    private static Expression? Rule<T>(DataListSchema<T> schema, FilterRule rule, ParameterExpression p, string? excludeKey, bool inMemory, TimeZoneInfo zone)
    {
        if (rule.Key == excludeKey || schema.IsQueryFilter(rule.Key)) return null;
        if (!schema.TryGetField(rule.Key, out var field) || field.Filter is not { } filter || !filter.IsValid(rule)) return null;

        var source = field.Source;
        var accessor = source.Value;
        var op = rule.Operator;

        Expression Empty() => EmptyOf(source, p, inMemory);

        if (op == FilterOperator.IsEmpty) return Empty();
        if (op == FilterOperator.IsNotEmpty) return Expression.Not(Empty());

        // isNot is the negation of is/isAnyOf, so on a collection it means "no element is any of the values".
        var negate = op == FilterOperator.IsNot;
        var positive = negate ? FilterOperator.Is : op;
        Expression PerValue(Expression v) => filter.Kind switch
        {
            FilterKind.Text => TextRule(v, positive, (FilterValue.Text)rule.Value!, inMemory),
            FilterKind.Option => OptionRule(v, accessor, field.QueryAdapter, rule.Value!, inMemory),
            FilterKind.Boolean => BoolRule(v, (FilterValue.Boolean)rule.Value!),
            FilterKind.Number => NumberRule(v, accessor, positive, rule.Value!),
            _ => DateRule(v, accessor, positive, rule.Value!, filter.Granularity, zone, field.StoresLocalTime),
        };

        var body = source.Exists(p, inMemory, PerValue);
        if (negate) body = Expression.Not(body);
        return rule.IncludeEmpty ? Expression.OrElse(body, Empty()) : body;
    }

    /// <summary>"The field is empty" is "no value is non-empty": a null or "" scalar, or a collection without any non-empty element (or a null collection).</summary>
    internal static Expression EmptyOf(ValueSource source, ParameterExpression row, bool inMemory)
    {
        if (source.IsCollection)
            return Expression.Not(source.Exists(row, inMemory, v => Expression.Not(IsEmptyLeaf(v, source.Value))));
        return EmptyScalar(source.Value, row, inMemory);
    }

    internal static Expression EmptyScalar(FieldAccessor accessor, Expression row, bool inMemory)
    {
        if (accessor.UnderlyingType == typeof(string))
        {
            var raw = accessor.BindRaw(row);
            var leafEmpty = Expression.OrElse(
                Expression.Equal(raw, Expression.Constant(null, typeof(string))),
                Expression.Equal(raw, Expression.Constant("", typeof(string))));
            if (!inMemory) return leafEmpty;
            var parentNull = accessor.ParentNullCheck(row);
            return parentNull is null ? leafEmpty : Expression.OrElse(parentNull, leafEmpty);
        }
        return accessor.IsNullExpression(row, nullSafe: inMemory) ?? Expression.Constant(false);
    }

    // ---- values as parameters

    internal static Expression Param(object? value, Type type)
    {
        Expression field = Expression.Field(Expression.Constant(new ValueBox(value)), ValueBox.ValueField);
        return type == typeof(object) ? field : Expression.Convert(field, type);
    }

    // ---- text

    private static Expression ContainsText(Expression v, string needle, bool inMemory)
    {
        var notNull = Expression.NotEqual(v, Expression.Constant(null, typeof(string)));
        Expression contains = inMemory
            ? Expression.GreaterThanOrEqual(
                Expression.Call(
                    Expression.Constant(CultureInfo.InvariantCulture.CompareInfo), IndexOf, v, Param(needle, typeof(string)), Expression.Constant(TextFold.Options)),
                Expression.Constant(0))
            : Expression.Call(v, StringContains, Param(needle, typeof(string)));
        return Expression.AndAlso(notNull, contains);
    }

    /// <summary>
    /// <c>startsWith</c> and <c>endsWith</c>: in memory the same folding as <c>contains</c> (case and accents ignored, invariant culture); for a provider plain
    /// <see cref="string.StartsWith(string)"/> and <see cref="string.EndsWith(string)"/> with the value as a parameter, which EF Core translates to a <c>LIKE</c>
    /// whose <c>%</c>, <c>_</c> and escape characters it escapes itself (no pattern is ever built from the value here).
    /// </summary>
    private static Expression AffixText(Expression v, string affix, bool prefix, bool inMemory)
    {
        var notNull = Expression.NotEqual(v, Expression.Constant(null, typeof(string)));
        Expression test = inMemory
            ? Expression.Call(prefix ? FoldStartsWith : FoldEndsWith, v, Param(affix, typeof(string)))
            : Expression.Call(v, prefix ? StringStartsWith : StringEndsWith, Param(affix, typeof(string)));
        return Expression.AndAlso(notNull, test);
    }

    private static Expression TextRule(Expression v, FilterOperator op, FilterValue.Text value, bool inMemory) => op switch
    {
        FilterOperator.Contains => ContainsText(v, value.Value, inMemory),
        FilterOperator.StartsWith => AffixText(v, value.Value, prefix: true, inMemory),
        FilterOperator.EndsWith => AffixText(v, value.Value, prefix: false, inMemory),
        _ => Expression.Equal(v, Param(value.Value, typeof(string))),
    };

    // ---- option

    private static Expression OptionRule<T>(Expression v, FieldAccessor accessor, IQueryableFieldAdapter<T> adapter, FilterValue value, bool inMemory)
    {
        var candidates = new List<object?>();
        void Add(string text)
        {
            if (TextConvert.TryParse(text, accessor.UnderlyingType, out var converted) && !candidates.Contains(converted)) candidates.Add(converted);
        }
        switch (value)
        {
            case FilterValue.Text t: Add(t.Value); break;
            case FilterValue.List l: foreach (var text in l.Values) Add(text); break;
            case FilterValue.Boolean b: Add(b.Value ? "true" : "false"); break;
            case FilterValue.Number n:
                // exact conversion for numeric fields; a normalized text ("1.0" and "1" are the same number) for the others
                if (TextConvert.IsNumeric(accessor.UnderlyingType))
                {
                    if (TextConvert.TryConvertExact(n.Value, accessor.UnderlyingType, out var exact) && !candidates.Contains(exact)) candidates.Add(exact);
                }
                else
                {
                    Add(Normalize(n.Value).ToString(CultureInfo.InvariantCulture));
                }
                break;
        }
        return candidates.Count switch
        {
            0 => Expression.Constant(false),
            1 => Expression.Equal(v, Param(candidates[0], v.Type)),
            // In memory the list is a chain of equalities; a provider gets a compile-time-typed array.Contains(x), which translates to IN.
            _ when inMemory => candidates.Select(c => (Expression)Expression.Equal(v, Param(c, v.Type))).Aggregate(Expression.OrElse),
            _ => adapter.InList(v, candidates),
        };
    }

    /// <summary>"The value is one of these texts" for a facet restricted to some values: the same expression as an option rule with a list, so it translates the same way.</summary>
    internal static Expression ValuesRule<T>(Expression v, DataListField<T> field, IReadOnlyList<string> values, bool inMemory) =>
        OptionRule(v, field.Accessor, field.QueryAdapter, new FilterValue.List(values), inMemory);

    /// <summary>The decimal without trailing zeros, so that equal numbers format the same.</summary>
    internal static decimal Normalize(decimal value) => value / 1.000000000000000000000000000000000m;

    // ---- boolean

    private static Expression BoolRule(Expression v, FilterValue.Boolean value) =>
        Expression.Equal(v, Param(value.Value, v.Type));

    // ---- number

    private static Expression NumberRule(Expression v, FieldAccessor accessor, FilterOperator op, FilterValue value)
    {
        if (op != FilterOperator.Between) return NumberCompare(v, accessor, op, ((FilterValue.Number)value).Value);
        var range = (FilterValue.NumberRange)value;
        Expression? both = null;
        if (range.From is { } from) both = And(both, NumberCompare(v, accessor, FilterOperator.Gte, from));
        if (range.To is { } to) both = And(both, NumberCompare(v, accessor, FilterOperator.Lte, to));
        return both ?? Expression.Constant(true);
    }

    private static Expression NumberCompare(Expression v, FieldAccessor accessor, FilterOperator op, decimal number)
    {
        Expression left, right;
        if (TextConvert.TryConvertExact(number, accessor.UnderlyingType, out var converted))
        {
            left = v;
            right = Param(converted, v.Type);
        }
        else
        {
            // A fraction against an integer field: compare as decimal (lifted if the field expression is nullable).
            var decimalType = accessor.IsLeafNullable ? typeof(decimal?) : typeof(decimal);
            left = Expression.Convert(v, decimalType);
            right = Param(number, decimalType);
        }
        return op switch
        {
            FilterOperator.Gt => Expression.GreaterThan(left, right),
            FilterOperator.Gte => Expression.GreaterThanOrEqual(left, right),
            FilterOperator.Lt => Expression.LessThan(left, right),
            FilterOperator.Lte => Expression.LessThanOrEqual(left, right),
            _ => Expression.Equal(left, right),
        };
    }

    // ---- date

    private static Expression DateRule(Expression v, FieldAccessor accessor, FilterOperator op, FilterValue value, DateGranularity granularity, TimeZoneInfo zone, bool localTime)
    {
        switch (op)
        {
            case FilterOperator.Between:
                {
                    Expression? both = null;
                    switch (value)
                    {
                        case FilterValue.DateRange dr:
                            if (dr.From is { } fromDay) both = And(both, Expression.GreaterThanOrEqual(v, Start(v.Type, accessor, new FilterValue.Date(fromDay), granularity, zone, localTime)));
                            if (dr.To is { } toDay && Next(v.Type, accessor, new FilterValue.Date(toDay), granularity, zone, localTime) is { } nextDay)
                                both = And(both, Expression.LessThan(v, nextDay));
                            break;
                        case FilterValue.MomentRange mr:
                            if (mr.From is { } fromMoment) both = And(both, Expression.GreaterThanOrEqual(v, Start(v.Type, accessor, new FilterValue.Moment(fromMoment), granularity, zone, localTime)));
                            if (mr.To is { } toMoment && Next(v.Type, accessor, new FilterValue.Moment(toMoment), granularity, zone, localTime) is { } nextMoment)
                                both = And(both, Expression.LessThan(v, nextMoment));
                            break;
                    }
                    return both ?? Expression.Constant(true);
                }
            case FilterOperator.Before:
                return Expression.LessThan(v, Start(v.Type, accessor, value, granularity, zone, localTime));
            case FilterOperator.After:
                return Next(v.Type, accessor, value, granularity, zone, localTime) is { } after ? Expression.GreaterThanOrEqual(v, after) : Expression.Constant(false);
            default:
                {
                    var atLeast = Expression.GreaterThanOrEqual(v, Start(v.Type, accessor, value, granularity, zone, localTime));
                    return Next(v.Type, accessor, value, granularity, zone, localTime) is { } next ? Expression.AndAlso(atLeast, Expression.LessThan(v, next)) : atLeast;
                }
        }
    }

    private static Expression Start(Type targetType, FieldAccessor accessor, FilterValue value, DateGranularity granularity, TimeZoneInfo zone, bool localTime) =>
        DateBound(targetType, accessor, DateUnit.Of(value, granularity, zone), upper: false, localTime)!;

    /// <summary>The exclusive end of the unit, or <see langword="null"/> when the unit reaches the end of time (nothing is after it).</summary>
    private static Expression? Next(Type targetType, FieldAccessor accessor, FilterValue value, DateGranularity granularity, TimeZoneInfo zone, bool localTime) =>
        DateBound(targetType, accessor, DateUnit.Of(value, granularity, zone), upper: true, localTime);

    private static Expression? DateBound(Type targetType, FieldAccessor accessor, DateUnit unit, bool upper, bool localTime)
    {
        var type = accessor.UnderlyingType;
        object? bound;
        if (type == typeof(DateOnly))
        {
            bound = upper ? (object?)unit.NextDay : unit.StartDay;
            if (bound is null) return null;
        }
        else
        {
            var unitBound = upper ? unit.NextUtc : unit.StartUtc;
            if (type == typeof(DateTime) && localTime)
            {
                // wall-clock storage: the bound is the local time of the unit (the date and time part of the offset-carrying bound), kind unspecified
                bound = DateTime.SpecifyKind(unitBound.DateTime, DateTimeKind.Unspecified);
            }
            else
            {
                var instant = unitBound.ToUniversalTime();
                // DateTime fields are read as UTC (the Kind is ignored by comparisons, and databases store no Kind).
                bound = type == typeof(DateTime) ? (object)instant.UtcDateTime : instant;
            }
        }
        return Param(bound, targetType);
    }

    // ---- shared

    internal static Expression IsEmptyLeaf(Expression v, FieldAccessor accessor)
    {
        if (accessor.UnderlyingType == typeof(string))
        {
            return Expression.OrElse(
                Expression.Equal(v, Expression.Constant(null, typeof(string))),
                Expression.Equal(v, Expression.Constant("", typeof(string))));
        }
        if (accessor.IsLeafNullable)
            return Expression.Equal(v, Expression.Constant(null, v.Type));
        return Expression.Constant(false);
    }

    internal static Expression? And(Expression? a, Expression? b) =>
        a is null ? b : b is null ? a : Expression.AndAlso(a, b);

    internal static Expression? Or(Expression? a, Expression? b) =>
        a is null ? b : b is null ? a : Expression.OrElse(a, b);
}
