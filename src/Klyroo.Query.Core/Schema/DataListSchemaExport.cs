using System.Text.Json.Nodes;

namespace Klyroo.Query;

/// <summary>
/// Describes what a client may ask of a <see cref="DataListSchema"/>, for API documentation and client generators: the sortable and filterable fields with
/// their types and operators as a JSON Schema (<see cref="ToJsonSchema"/>), and the URL query keys that <see cref="DataListStateQuery"/> reads as OpenAPI
/// parameter objects (<see cref="ToOpenApiParameters"/>). Both are plain <see cref="JsonObject"/> trees, built without reflection over the row type and
/// without a dependency on an OpenAPI library: write them with <c>ToJsonString()</c>, or hand them to the document transformer of your OpenAPI generator.
/// </summary>
/// <remarks>
/// Vendor keywords carry what JSON Schema has no word for: <c>x-klyroo-sortable</c>, <c>x-klyroo-filter</c> (<c>kind</c>, <c>operators</c>,
/// <c>defaultOperator</c>, and <c>options</c> or <c>granularity</c> when they apply), <c>x-klyroo-search</c> and <c>x-klyroo-queryFilters</c>. Validators ignore
/// keywords they do not know. A description is a snapshot of the schema: build it once at startup.
/// </remarks>
public static class DataListSchemaExport
{
    /// <summary>The JSON Schema dialect of <see cref="ToJsonSchema"/>.</summary>
    public const string JsonSchemaDialect = "https://json-schema.org/draft/2020-12/schema";

    /// <summary>
    /// A JSON Schema (draft 2020-12) of the fields a request can sort or filter on: one property per field key, with the JSON type of its value (an enum as
    /// its names, a date as <c>format: date</c>, a collection as an array, a <see cref="Nullable{T}"/> value as nullable), <c>x-klyroo-sortable</c>, and
    /// <c>x-klyroo-filter</c> with the kind, the allowed operators (their wire names, <c>isAnyOf</c>) and the default operator. Fields that can be neither sorted
    /// nor filtered are left out. The root says whether the schema has a search (<c>x-klyroo-search</c>, with its longest text), its default sort
    /// (<c>x-klyroo-defaultSort</c>), and the query-only filters, which are not fields (<c>x-klyroo-queryFilters</c>).
    /// </summary>
    /// <param name="schema">The schema to describe.</param>
    /// <returns>A new JSON object; the caller owns it.</returns>
    public static JsonObject ToJsonSchema(this DataListSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        var properties = new JsonObject();
        foreach (var field in schema.ExportFields)
        {
            if (!field.Sortable && field.Filter is null) continue;
            var property = ValueSchema(field.ValueType, field.Nullable, field.IsCollection);
            property["x-klyroo-sortable"] = field.Sortable;
            if (field.Filter is { } filter) property["x-klyroo-filter"] = FilterInfo(filter);
            properties[field.Key] = property;
        }

        var root = new JsonObject
        {
            ["$schema"] = JsonSchemaDialect,
            ["title"] = schema.RowType.Name,
            ["type"] = "object",
            ["properties"] = properties,
        };
        if (schema.HasSearch) root["x-klyroo-search"] = new JsonObject { ["maxLength"] = schema.MaxSearchLength };
        if (schema.DefaultSort.Count > 0) root["x-klyroo-defaultSort"] = SortText(schema.DefaultSort);
        var queryFilters = new JsonObject();
        foreach (var key in schema.FilterKeys)
        {
            if (schema.IsQueryFilter(key) && schema.TryGetFilter(key, out var filter)) queryFilters[key] = FilterInfo(filter);
        }
        if (queryFilters.Count > 0) root["x-klyroo-queryFilters"] = queryFilters;
        return root;
    }

    /// <summary>
    /// The OpenAPI 3 parameter objects (<c>in: query</c>, none required) of the URL keys that <see cref="DataListStateQuery.FromQuery(IEnumerable{KeyValuePair{string, string?}}, DataListSchema, string?)"/>
    /// reads for this schema, for a GET endpoint that takes a list state from its query string: <c>q</c> (when the schema has a search), <c>p</c>, <c>ps</c>,
    /// <c>s</c> (when fields are sortable, with a pattern of the sortable keys), <c>c</c> and <c>cb</c> (when the schema has a row key), and one parameter per filter and
    /// allowed operator, named as <see cref="DataListStateQuery.FilterParameterName"/> names it (<c>f.status</c> for the default operator, <c>f.status.isNot</c>
    /// for another). Each description says what the value means and how it is written. A filter parameter also carries <c>x-klyroo-filter</c> (<c>key</c>,
    /// <c>kind</c>, <c>operator</c>) and the JSON Schema of the field value as <c>x-klyroo-valueSchema</c>; its own <c>schema</c> is a string, because the
    /// URL form adds tokens to the value (<c>,~</c> includes empty rows, <c>from..to</c> is a range).
    /// </summary>
    /// <param name="schema">The schema to describe.</param>
    /// <param name="prefix">The key prefix of the list, as given to <see cref="DataListStateQuery.ToQuery(DataListState, DataListSchema, string?)"/>, or <see langword="null"/>.</param>
    /// <returns>A new JSON array of parameter objects; the caller owns it.</returns>
    public static JsonArray ToOpenApiParameters(this DataListSchema schema, string? prefix = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        var fields = schema.ExportFields.ToDictionary(f => f.Key, StringComparer.Ordinal);
        var parameters = new JsonArray();
        JsonObject Add(string name, string description, JsonObject valueSchema)
        {
            var parameter = new JsonObject
            {
                ["name"] = string.IsNullOrEmpty(prefix) ? name : prefix + "." + name,
                ["in"] = "query",
                ["required"] = false,
                ["description"] = description,
                ["schema"] = valueSchema,
            };
            // the JsonNode overload: the generic Add<T> would make a JsonValue through reflection, which trimming and NativeAOT refuse
            parameters.Add((JsonNode)parameter);
            return parameter;
        }

        if (schema.HasSearch)
        {
            Add("q", "The search: rows where a search field contains this text, ignoring case and accents in memory (the database collation decides in SQL).",
                new JsonObject { ["type"] = "string", ["maxLength"] = schema.MaxSearchLength });
        }
        Add("p", "The 1-based page number of offset paging.",
            new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = DataListState.MaxPage, ["default"] = 1 });
        Add("ps", "The page size.",
            new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = schema.MaxPageSize, ["default"] = schema.DefaultPageSize });
        if (schema.SortKeys.Count > 0)
        {
            var keys = string.Join('|', schema.SortKeys.Select(EscapePattern));
            var sortSchema = new JsonObject { ["type"] = "string", ["pattern"] = $"^(-?({keys})(\\|-?({keys}))*)?$" };
            if (schema.DefaultSort.Count > 0) sortSchema["default"] = SortText(schema.DefaultSort);
            Add("s", $"The sort: keys separated by '|', most significant first, a leading '-' sorts descending ('-{schema.SortKeys[0]}'). Sortable keys: {string.Join(", ", schema.SortKeys)}. Empty means no sort; absent means the default sort.", sortSchema);
        }
        if (schema.HasKey)
        {
            Add("c", "The opaque cursor of cursor paging: the next cursor of the previous page. A cursor that does not decode, or was made for another sort, gives an empty page.",
                new JsonObject { ["type"] = "string", ["maxLength"] = 4096 });
            Add("cb", "Paging backward: the opaque cursor of the row the page ends before (the previous cursor of the page that was shown). The page holds the rows just before it, in the order of the sort.",
                new JsonObject { ["type"] = "string", ["maxLength"] = 4096 });
        }

        foreach (var key in schema.FilterKeys)
        {
            if (!schema.TryGetFilter(key, out var filter)) continue;
            var field = fields.GetValueOrDefault(key);
            foreach (var op in filter.AllowedOperators)
            {
                var valueSchema = new JsonObject { ["type"] = "string" };
                if (op is FilterOperator.Contains or FilterOperator.StartsWith or FilterOperator.EndsWith) valueSchema["maxLength"] = schema.MaxSearchLength;
                var parameter = Add(DataListStateQuery.FilterParameterName(key, op, filter), FilterDescription(key, filter, op, field?.ValueType), valueSchema);
                parameter["x-klyroo-filter"] = new JsonObject { ["key"] = key, ["kind"] = Wire(filter.Kind), ["operator"] = Wire(op) };
                if (field is not null) parameter["x-klyroo-valueSchema"] = ValueSchema(field.ValueType, field.Nullable, field.IsCollection);
            }
        }
        return parameters;
    }

    // ---- values

    private static JsonObject ValueSchema(Type type, bool nullable, bool isCollection)
    {
        var (jsonType, format) = JsonType(type);
        var value = new JsonObject();
        // only a Nullable<T> is known to hold null: the nullability of a reference type is not visible to an expression
        if (jsonType is not null) value["type"] = nullable && !isCollection ? new JsonArray(jsonType, "null") : jsonType;
        if (format is not null) value["format"] = format;
        if (type.IsEnum) value["enum"] = Strings(Enum.GetNames(type));
        if (type == typeof(char)) { value["minLength"] = 1; value["maxLength"] = 1; }
        return isCollection ? new JsonObject { ["type"] = "array", ["items"] = value } : value;
    }

    /// <summary>The JSON type and format of a field type; no type for one JSON has no word for (no constraint then).</summary>
    private static (string? Type, string? Format) JsonType(Type type)
    {
        if (type == typeof(string) || type == typeof(char) || type.IsEnum) return ("string", null);
        if (type == typeof(bool)) return ("boolean", null);
        if (type == typeof(Guid)) return ("string", "uuid");
        if (type == typeof(DateOnly)) return ("string", "date");
        if (type == typeof(DateTime) || type == typeof(DateTimeOffset)) return ("string", "date-time");
        if (type == typeof(TimeOnly)) return ("string", "time");
        if (type == typeof(TimeSpan)) return ("string", "duration");
        if (type == typeof(int) || type == typeof(short) || type == typeof(sbyte) || type == typeof(byte) || type == typeof(ushort)) return ("integer", "int32");
        if (type == typeof(long) || type == typeof(uint) || type == typeof(ulong)) return ("integer", "int64");
        if (type == typeof(float)) return ("number", "float");
        if (type == typeof(double)) return ("number", "double");
        if (type == typeof(decimal)) return ("number", "decimal");
        return (null, null);
    }

    private static JsonObject FilterInfo(DataListFilter filter)
    {
        var info = new JsonObject
        {
            ["kind"] = Wire(filter.Kind),
            ["operators"] = Strings(filter.AllowedOperators.Select(Wire)),
            ["defaultOperator"] = Wire(filter.DefaultOperator),
        };
        if (filter.Options.Count > 0) info["options"] = Strings(filter.Options.Select(o => o.Value));
        if (filter.Kind == FilterKind.Date) info["granularity"] = Wire(filter.Granularity);
        return info;
    }

    // ---- descriptions

    private static string FilterDescription(string key, DataListFilter filter, FilterOperator op, Type? field)
    {
        var what = op switch
        {
            FilterOperator.Contains => "contains the text",
            FilterOperator.StartsWith => "starts with the text",
            FilterOperator.EndsWith => "ends with the text",
            FilterOperator.Is => "is the value",
            FilterOperator.IsAnyOf => "is any of the values",
            FilterOperator.IsNot => filter.Kind == FilterKind.Option ? "is none of the values" : "is not the value",
            FilterOperator.Gt => "is greater than the value",
            FilterOperator.Gte => "is greater than or equal to the value",
            FilterOperator.Lt => "is less than the value",
            FilterOperator.Lte => "is less than or equal to the value",
            FilterOperator.Between => "is between the bounds, both included",
            FilterOperator.Before => "is before the value",
            FilterOperator.After => "is after the value",
            FilterOperator.IsEmpty => "is empty (null or an empty text)",
            _ => "is not empty",
        };
        var subject = field is null ? $"Query-only filter '{key}' ({Wire(filter.Kind)}): applied by the server" : $"Rows whose '{key}' {what}";
        if (op is FilterOperator.IsEmpty or FilterOperator.IsNotEmpty)
            return field is null ? $"{subject}, operator {Wire(op)}. Any non-empty value, such as '~'." : $"{subject}. Any non-empty value, such as '~'.";
        var value = ValueText(filter, op, field);
        var lead = field is null ? $"{subject}, operator {Wire(op)}. {value}" : $"{subject}. {value}";
        return lead + " Write ',', '~' and '%' inside a value as %2C, %7E and %25; add ',~' to also match rows where the field is empty.";
    }

    private static string ValueText(DataListFilter filter, FilterOperator op, Type? type)
    {
        switch (filter.Kind)
        {
            case FilterKind.Text:
                return op is FilterOperator.Is or FilterOperator.IsNot ? "The value: a text, matched exactly." : "The value: a text.";
            case FilterKind.Boolean:
                return "The value: true or false.";
            case FilterKind.Number:
                return op == FilterOperator.Between
                    ? "The value: a range 'from..to' of numbers with a dot for decimals ('10..20'); either side may be left out ('10..', '..20')."
                    : "The value: a number with a dot for decimals ('12.5').";
            case FilterKind.Date:
                {
                    var one = filter.Granularity == DateGranularity.Day
                        ? "a day, yyyy-MM-dd ('2026-03-01')"
                        : "a day (yyyy-MM-dd) or a date and time (ISO 8601, '2026-03-01T14:30'; without an offset it is the wall clock of the request's time zone)";
                    return op == FilterOperator.Between
                        ? $"The value: a range 'from..to' where each side is {one}; either side may be left out."
                        : $"The value: {one}.";
                }
            default:
                {
                    var values = filter.Options.Count > 0 ? filter.Options.Select(o => o.Value)
                        : type is { IsEnum: true } ? Enum.GetNames(type)
                        : type == typeof(bool) ? ["true", "false"]
                        : null;
                    var known = values is null ? "" : " Values: " + string.Join(", ", values) + ".";
                    return op == FilterOperator.Is
                        ? "The value: one option." + known
                        : "The value: options separated by commas ('a,b')." + known;
                }
        }
    }

    // ---- shared

    private static string Wire(FilterOperator op) => FilterRuleText.OperatorName(op);

    private static string Wire(FilterKind kind) => FieldAccessor.CamelCase(kind.ToString());

    private static string Wire(DateGranularity granularity) => FieldAccessor.CamelCase(granularity.ToString());

    private static string SortText(IReadOnlyList<DataListSort> sort) => string.Join('|', sort.Select(s => s.Descending ? "-" + s.Key : s.Key));

    // A sort key in an ECMA-262 pattern: keys hold no whitespace, '|', '=' or '&', but may hold dots and other characters a pattern reads as syntax.
    private static string EscapePattern(string key)
    {
        var builder = new System.Text.StringBuilder(key.Length + 4);
        foreach (var c in key)
        {
            if ("\\^$.*+?()[]{}/".Contains(c)) builder.Append('\\');
            builder.Append(c);
        }
        return builder.ToString();
    }

    private static JsonArray Strings(IEnumerable<string> values)
    {
        var array = new JsonArray();
        foreach (var value in values) array.Add((JsonNode?)JsonValue.Create(value));
        return array;
    }
}
