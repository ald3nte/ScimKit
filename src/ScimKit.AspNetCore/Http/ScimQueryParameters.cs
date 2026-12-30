using System.Globalization;
using ScimKit.Filter;
using ScimKit.Projection;

namespace ScimKit.AspNetCore;

public sealed class ParsedScimQuery
{
    public ScimFilterNode? Filter { get; init; }

    public int StartIndex { get; init; } = 1;

    public int Count { get; init; } = 100;

    public string? SortBy { get; init; }

    public bool SortDescending { get; init; }

    public IReadOnlyList<ScimAttributePath> Attributes { get; init; } = [];

    public IReadOnlyList<ScimAttributePath> ExcludedAttributes { get; init; } = [];

    public ScimQuery ToStoreQuery() => new()
    {
        Filter = Filter,
        StartIndex = StartIndex,
        Count = Count,
        SortBy = SortBy,
        SortDescending = SortDescending,
        Attributes = Attributes,
        ExcludedAttributes = ExcludedAttributes,
    };
}

public sealed record ScimProjectionSelection(IReadOnlyList<ScimAttributePath> Attributes, IReadOnlyList<ScimAttributePath> ExcludedAttributes);

public static class ScimQueryParameters
{
    /// <summary>Parses only attributes/excludedAttributes, for single-resource responses (GET by id, POST, PUT, PATCH).</summary>
    public static ScimProjectionSelection ParseProjection(IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return new ScimProjectionSelection(
            ScimAttributeProjectionPathParser.ParseList(GetValues(query, "attributes")),
            ScimAttributeProjectionPathParser.ParseList(GetValues(query, "excludedAttributes")));
    }

    public static ParsedScimQuery Parse(IQueryCollection query, ScimKitOptions options)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(options);

        ScimFilterNode? filter = null;
        var filterValues = GetValues(query, "filter");
        if (filterValues.Count > 0)
        {
            var rawFilter = filterValues[0];
            if (string.IsNullOrWhiteSpace(rawFilter))
            {
                throw new ScimInvalidFilterException("Filter must not be empty.");
            }

            filter = ScimFilterParser.Parse(rawFilter, options.FilterLimits);
        }

        var startIndex = 1;
        var startValues = GetValues(query, "startIndex");
        if (startValues.Count > 0)
        {
            if (!int.TryParse(startValues[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out startIndex))
            {
                throw new ScimInvalidValueException("Query parameter 'startIndex' must be an integer.");
            }

            if (startIndex < 1)
            {
                startIndex = 1;
            }
        }

        var maxPageSize = options.MaxPageSize;
        var count = Math.Min(options.DefaultPageSize, maxPageSize);
        var countValues = GetValues(query, "count");
        if (countValues.Count > 0)
        {
            if (!int.TryParse(countValues[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out count))
            {
                throw new ScimInvalidValueException("Query parameter 'count' must be an integer.");
            }

            if (count < 0)
            {
                throw new ScimInvalidValueException("Query parameter 'count' must not be negative.");
            }

            if (count > maxPageSize)
            {
                count = maxPageSize;
            }
        }

        string? sortBy = null;
        var sortByValues = GetValues(query, "sortBy");
        if (sortByValues.Count > 0 && !string.IsNullOrWhiteSpace(sortByValues[0]))
        {
            sortBy = sortByValues[0].Trim();
        }

        var sortDescending = false;
        var sortOrderValues = GetValues(query, "sortOrder");
        if (sortOrderValues.Count > 0)
        {
            var order = sortOrderValues[0].Trim();
            if (order.Equals("descending", StringComparison.OrdinalIgnoreCase))
            {
                sortDescending = true;
            }
            else if (order.Equals("ascending", StringComparison.OrdinalIgnoreCase))
            {
                sortDescending = false;
            }
            else
            {
                throw new ScimInvalidValueException("Query parameter 'sortOrder' must be 'ascending' or 'descending'.");
            }
        }

        var attributes = ScimAttributeProjectionPathParser.ParseList(GetValues(query, "attributes"));
        var excludedAttributes = ScimAttributeProjectionPathParser.ParseList(GetValues(query, "excludedAttributes"));

        return new ParsedScimQuery
        {
            Filter = filter,
            StartIndex = startIndex,
            Count = count,
            SortBy = sortBy,
            SortDescending = sortDescending,
            Attributes = attributes,
            ExcludedAttributes = excludedAttributes,
        };
    }

    private static List<string> GetValues(IQueryCollection query, string name)
    {
        var result = new List<string>();
        foreach (var pair in query)
        {
            if (!pair.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var value in pair.Value)
            {
                if (value is not null)
                {
                    result.Add(value);
                }
            }
        }

        return result;
    }
}
