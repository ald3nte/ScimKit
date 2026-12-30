using System.Collections;
using System.Globalization;

namespace ScimKit.Filter;

/// <summary>
/// In-memory evaluator for SCIM filters over <see cref="ScimAttributeBag"/>.
/// Semantics: string comparisons are case-insensitive; <c>ne</c> is true only when the attribute exists and
/// no value equals the literal; absent attributes compare false; <c>not</c> negates the whole expression.
/// </summary>
public static class ScimFilterEvaluator
{
    public static bool Matches(ScimFilterNode filter, ScimAttributeBag resource)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(resource);
        return Evaluate(filter, resource);
    }

    public static bool MatchesValueFilter(ScimFilterNode filter, ScimAttributeBag item) => Matches(filter, item);

    private static bool Evaluate(ScimFilterNode node, ScimAttributeBag bag) => node switch
    {
        ScimAttributeExpression attribute => EvaluateAttribute(attribute, bag),
        ScimValuePathExpression valuePath => EvaluateValuePath(valuePath, bag),
        ScimLogicalExpression logical => logical.IsAnd ? Evaluate(logical.Left, bag) && Evaluate(logical.Right, bag) : Evaluate(logical.Left, bag) || Evaluate(logical.Right, bag),
        ScimNotExpression not => !Evaluate(not.Operand, bag),
        _ => false,
    };

    private static bool EvaluateValuePath(ScimValuePathExpression expression, ScimAttributeBag bag)
    {
        if (!TryGetRootValue(bag, expression.Path, out var value) || value is not IList list)
        {
            return false;
        }

        foreach (var item in list)
        {
            if (item is null)
            {
                continue;
            }

            var itemBag = item as ScimAttributeBag ?? new ScimAttributeBag().Set("value", item);
            if (Evaluate(expression.Filter, itemBag))
            {
                return true;
            }
        }

        return false;
    }

    private static bool EvaluateAttribute(ScimAttributeExpression expression, ScimAttributeBag bag)
    {
        if (expression.Operator == ScimFilterOperator.Pr)
        {
            return IsPresent(bag, expression.Path);
        }

        var literal = expression.Literal;
        if (literal is null)
        {
            return false;
        }

        if (literal.Kind == ScimLiteralKind.Null)
        {
            var assigned = IsAssigned(bag, expression.Path);
            return expression.Operator switch
            {
                ScimFilterOperator.Eq => !assigned,
                ScimFilterOperator.Ne => assigned,
                _ => false,
            };
        }

        var candidates = new List<object?>(4);
        CollectCandidates(bag, expression.Path, candidates);
        if (candidates.Count == 0)
        {
            return false;
        }

        if (expression.Operator == ScimFilterOperator.Ne)
        {
            foreach (var candidate in candidates)
            {
                if (MatchesValue(candidate, literal, ScimFilterOperator.Eq))
                {
                    return false;
                }
            }

            return true;
        }

        foreach (var candidate in candidates)
        {
            if (MatchesValue(candidate, literal, expression.Operator))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryGetRootValue(ScimAttributeBag bag, ScimAttributePath path, out object? value)
    {
        value = null;
        ScimAttributeBag root;
        if (path.SchemaUri is null)
        {
            root = bag;
        }
        else if (!bag.TryGetExtension(path.SchemaUri, out var extension) || extension is null)
        {
            return false;
        }
        else
        {
            root = extension;
        }

        return root.TryGet(path.Attribute, out value);
    }

    private static bool IsPresent(ScimAttributeBag bag, ScimAttributePath path)
    {
        if (!TryGetRootValue(bag, path, out var value))
        {
            return false;
        }

        return IsPresentValue(value, path.SubAttribute);
    }

    private static bool IsPresentValue(object? value, string? subAttribute)
    {
        if (value is null)
        {
            return false;
        }

        if (subAttribute is not null)
        {
            if (value is ScimAttributeBag complex)
            {
                return complex.TryGet(subAttribute, out var subValue) && IsPresentValue(subValue, null);
            }

            if (value is IList list)
            {
                foreach (var item in list)
                {
                    if (item is ScimAttributeBag itemBag && itemBag.TryGet(subAttribute, out var subValue) && IsPresentValue(subValue, null))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        if (value is ScimAttributeBag nested)
        {
            return nested.HasValues;
        }

        if (value is IList values)
        {
            return values.Count > 0;
        }

        return value is not string text || text.Length > 0;
    }

    private static bool IsAssigned(ScimAttributeBag bag, ScimAttributePath path)
    {
        if (!TryGetRootValue(bag, path, out var value) || value is null)
        {
            return false;
        }

        if (path.SubAttribute is null)
        {
            return value switch
            {
                ScimAttributeBag nested => nested.HasValues,
                IList list => list.Count > 0,
                _ => IsAssignedValue(value),
            };
        }

        if (value is ScimAttributeBag complex)
        {
            return complex.TryGet(path.SubAttribute, out var subValue) && IsAssignedValue(subValue);
        }

        if (value is IList items)
        {
            foreach (var item in items)
            {
                if (item is ScimAttributeBag itemBag && itemBag.TryGet(path.SubAttribute, out var subValue) && IsAssignedValue(subValue))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsAssignedValue(object? value) => value switch
    {
        null => false,
        ScimAttributeBag nested => nested.HasValues,
        IList list => list.Count > 0,
        string text => text.Length > 0,
        _ => true,
    };

    private static void CollectCandidates(ScimAttributeBag bag, ScimAttributePath path, List<object?> results)
    {
        if (!TryGetRootValue(bag, path, out var value) || value is null)
        {
            return;
        }

        CollectFromValue(value, path.SubAttribute, results);
    }

    private static void CollectFromValue(object? value, string? subAttribute, List<object?> results)
    {
        if (value is null || value is string { Length: 0 })
        {
            return;
        }

        if (subAttribute is not null)
        {
            if (value is ScimAttributeBag complex)
            {
                if (complex.TryGet(subAttribute, out var subValue))
                {
                    CollectFromValue(subValue, null, results);
                }

                return;
            }

            if (value is IList list)
            {
                foreach (var item in list)
                {
                    if (item is ScimAttributeBag itemBag && itemBag.TryGet(subAttribute, out var subValue))
                    {
                        CollectFromValue(subValue, null, results);
                    }
                }
            }

            return;
        }

        if (value is ScimAttributeBag)
        {
            return; // complex value has no scalar comparison value
        }

        if (value is IList values)
        {
            foreach (var item in values)
            {
                if (item is not null and not ScimAttributeBag && item is not string { Length: 0 })
                {
                    results.Add(item);
                }
            }

            return;
        }

        results.Add(value);
    }

    private static bool MatchesValue(object? candidate, ScimLiteral literal, ScimFilterOperator op)
    {
        switch (candidate)
        {
            case string text when literal.Kind == ScimLiteralKind.String:
                var value = literal.StringValue ?? string.Empty;
                return op switch
                {
                    ScimFilterOperator.Eq => string.Equals(text, value, StringComparison.OrdinalIgnoreCase),
                    ScimFilterOperator.Co => text.Contains(value, StringComparison.OrdinalIgnoreCase),
                    ScimFilterOperator.Sw => text.StartsWith(value, StringComparison.OrdinalIgnoreCase),
                    ScimFilterOperator.Ew => text.EndsWith(value, StringComparison.OrdinalIgnoreCase),
                    ScimFilterOperator.Gt or ScimFilterOperator.Ge or ScimFilterOperator.Lt or ScimFilterOperator.Le =>
                        CompareRelation(string.Compare(text, value, StringComparison.OrdinalIgnoreCase), op),
                    _ => false,
                };

            case bool flag when literal.Kind == ScimLiteralKind.Boolean:
                return op == ScimFilterOperator.Eq && flag == literal.BooleanValue;

            case DateTimeOffset timestamp when literal.Kind == ScimLiteralKind.String:
                return ScimDate.TryParse(literal.StringValue, out var parsed) && CompareRelation(timestamp.CompareTo(parsed), op);

            case byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal when literal.Kind == ScimLiteralKind.Number:
                var number = Convert.ToDouble(candidate, CultureInfo.InvariantCulture);
                return CompareRelation(number.CompareTo(literal.NumberValue), op);

            default:
                return false;
        }
    }

    private static bool CompareRelation(int comparison, ScimFilterOperator op) => op switch
    {
        ScimFilterOperator.Eq => comparison == 0,
        ScimFilterOperator.Gt => comparison > 0,
        ScimFilterOperator.Ge => comparison >= 0,
        ScimFilterOperator.Lt => comparison < 0,
        ScimFilterOperator.Le => comparison <= 0,
        _ => false,
    };
}
