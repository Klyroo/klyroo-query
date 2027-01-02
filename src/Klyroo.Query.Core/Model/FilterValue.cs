using System.Text.Json.Serialization;

namespace Klyroo.Query;

/// <summary>
/// The value of a <see cref="FilterRule"/>, one of: <see cref="Text"/>, <see cref="Number"/>, <see cref="Boolean"/>,
/// <see cref="Date"/> (a calendar day), <see cref="Moment"/> (an instant, for hour, minute and second granularity),
/// <see cref="List"/>, <see cref="NumberRange"/>, <see cref="DateRange"/> and <see cref="MomentRange"/>. Only this library adds kinds, and a later version can: give a <c>switch</c> over them a <c>_</c> arm.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Text), "text")]
[JsonDerivedType(typeof(Number), "number")]
[JsonDerivedType(typeof(Boolean), "boolean")]
[JsonDerivedType(typeof(Date), "date")]
[JsonDerivedType(typeof(Moment), "moment")]
[JsonDerivedType(typeof(List), "list")]
[JsonDerivedType(typeof(NumberRange), "numberRange")]
[JsonDerivedType(typeof(DateRange), "dateRange")]
[JsonDerivedType(typeof(MomentRange), "momentRange")]
public abstract record FilterValue
{
    private protected FilterValue() { }

    /// <summary>A string.</summary>
    /// <param name="Value">The text.</param>
    public sealed record Text(string Value) : FilterValue;

    /// <summary>A number. Always a <see cref="decimal"/> so that every numeric field type compares exactly.</summary>
    /// <param name="Value">The number.</param>
    public sealed record Number(decimal Value) : FilterValue;

    /// <summary>A boolean.</summary>
    /// <param name="Value">The flag.</param>
    public sealed record Boolean(bool Value) : FilterValue;

    /// <summary>A calendar day. On <see cref="DateTimeOffset"/> and <see cref="DateTime"/> fields it is that day in the time zone of the request (<see cref="DataListRequest.TimeZone"/>, UTC when absent), as the half-open range from its first instant to the next day's. <see cref="DateOnly"/> fields compare the day itself.</summary>
    /// <param name="Value">The day.</param>
    public sealed record Date(DateOnly Value) : FilterValue;

    /// <summary>An instant. A date filter matches the whole hour, minute or second (the filter's <see cref="DateGranularity"/>) that contains it, cut in the request's time zone; against a <see cref="DateOnly"/> field it reduces to its local day.</summary>
    /// <param name="Value">The instant, with its offset.</param>
    public sealed record Moment(DateTimeOffset Value) : FilterValue;

    /// <summary>A list of option values. Values are strings and are converted to the type of the field (enum name, number, bool, Guid, ISO date).</summary>
    public sealed record List : FilterValue
    {
        /// <summary>Creates a list.</summary>
        public List(IReadOnlyList<string> values) => Values = values ?? [];

        /// <summary>The values.</summary>
        public IReadOnlyList<string> Values { get; init; }

        /// <inheritdoc />
        public bool Equals(List? other) => other is not null && SequenceEquality.Equal(Values, other.Values);

        /// <inheritdoc />
        public override int GetHashCode() => SequenceEquality.Hash(Values);
    }

    /// <summary>An inclusive numeric range, with either bound optional.</summary>
    /// <param name="From">The inclusive lower bound, or <see langword="null"/> for none.</param>
    /// <param name="To">The inclusive upper bound, or <see langword="null"/> for none.</param>
    public sealed record NumberRange(decimal? From, decimal? To) : FilterValue;

    /// <summary>An inclusive range of calendar days, with either bound optional.</summary>
    /// <param name="From">The inclusive first day, or <see langword="null"/> for none.</param>
    /// <param name="To">The inclusive last day, or <see langword="null"/> for none.</param>
    public sealed record DateRange(DateOnly? From, DateOnly? To) : FilterValue;

    /// <summary>An inclusive range of instants (for hour, minute or second granularity), with either bound optional.</summary>
    /// <param name="From">The inclusive start instant, or <see langword="null"/> for none.</param>
    /// <param name="To">The inclusive end instant, or <see langword="null"/> for none.</param>
    public sealed record MomentRange(DateTimeOffset? From, DateTimeOffset? To) : FilterValue;
}
