using System.Text.Json;
using ScimKit.Filter;
using ScimKit.Json;

namespace ScimKit.Patch;

internal enum ScimPatchOperationKind
{
    Add,
    Replace,
    Remove,
}

internal sealed class MultiValueAdapter<T>
    where T : class
{
    public required Func<JsonElement, T> ReadItem { get; init; }

    public required Func<T, ScimAttributeBag> ToBag { get; init; }

    public Func<T, string?>? DedupValue { get; init; }

    public bool DedupIgnoreCase { get; init; }

    public required IReadOnlyDictionary<string, Action<T, JsonElement>> SetSubAttributes { get; init; }

    public required IReadOnlyDictionary<string, Action<T>> RemoveSubAttributes { get; init; }

    public required Action<T, JsonElement> MergeFromJson { get; init; }

    public required Func<T, bool> IsEmpty { get; init; }
}

internal static class ScimPatchAdapters
{
    public static MultiValueAdapter<ScimMultiValue> MultiValue { get; } = new()
    {
        ReadItem = ScimPatchJson.ReadMultiValue,
        ToBag = ScimAttributeBag.FromMultiValue,
        DedupValue = static item => item.Value,
        DedupIgnoreCase = true,
        SetSubAttributes = new Dictionary<string, Action<ScimMultiValue, JsonElement>>(StringComparer.OrdinalIgnoreCase)
        {
            ["value"] = static (item, value) => item.Value = ScimPatchJson.ReadNullableString(value, "value"),
            ["display"] = static (item, value) => item.Display = ScimPatchJson.ReadNullableString(value, "display"),
            ["type"] = static (item, value) => item.Type = ScimPatchJson.ReadNullableString(value, "type"),
            ["primary"] = static (item, value) => ((IScimPrimary)item).Primary = ScimPatchJson.ReadNullableBool(value, "primary"),
            ["$ref"] = static (item, value) => item.Ref = ScimPatchJson.ReadNullableString(value, "$ref"),
        },
        RemoveSubAttributes = new Dictionary<string, Action<ScimMultiValue>>(StringComparer.OrdinalIgnoreCase)
        {
            ["value"] = static item => item.Value = null,
            ["display"] = static item => item.Display = null,
            ["type"] = static item => item.Type = null,
            ["primary"] = static item => ((IScimPrimary)item).Primary = null,
            ["$ref"] = static item => item.Ref = null,
        },
        MergeFromJson = static (item, value) =>
        {
            if (value.ValueKind == JsonValueKind.String)
            {
                item.Value = value.GetString();
                return;
            }

            if (value.ValueKind != JsonValueKind.Object)
            {
                throw new ScimInvalidValueException("A multi-valued attribute value must be a JSON object or string.");
            }

            if (ScimPatchJson.TryGetStringProperty(value, "value", out var v)) item.Value = v;
            if (ScimPatchJson.TryGetStringProperty(value, "display", out var display)) item.Display = display;
            if (ScimPatchJson.TryGetStringProperty(value, "type", out var type)) item.Type = type;
            if (ScimPatchJson.TryGetStringProperty(value, "$ref", out var reference)) item.Ref = reference;
            if (ScimJsonHelpers.TryGetProperty(value, "primary", out var primary)) item.Primary = ScimPatchJson.ReadNullableBool(primary, "primary");
        },
        IsEmpty = static item => item.Value is null && item.Display is null && item.Type is null && item.Ref is null && item.Primary is null,
    };

    public static MultiValueAdapter<ScimAddress> Address { get; } = new()
    {
        ReadItem = ScimPatchJson.ReadAddress,
        ToBag = ScimAttributeBag.FromAddress,
        SetSubAttributes = new Dictionary<string, Action<ScimAddress, JsonElement>>(StringComparer.OrdinalIgnoreCase)
        {
            ["formatted"] = static (item, value) => item.Formatted = ScimPatchJson.ReadNullableString(value, "formatted"),
            ["streetAddress"] = static (item, value) => item.StreetAddress = ScimPatchJson.ReadNullableString(value, "streetAddress"),
            ["locality"] = static (item, value) => item.Locality = ScimPatchJson.ReadNullableString(value, "locality"),
            ["region"] = static (item, value) => item.Region = ScimPatchJson.ReadNullableString(value, "region"),
            ["postalCode"] = static (item, value) => item.PostalCode = ScimPatchJson.ReadNullableString(value, "postalCode"),
            ["country"] = static (item, value) => item.Country = ScimPatchJson.ReadNullableString(value, "country"),
            ["type"] = static (item, value) => item.Type = ScimPatchJson.ReadNullableString(value, "type"),
            ["primary"] = static (item, value) => ((IScimPrimary)item).Primary = ScimPatchJson.ReadNullableBool(value, "primary"),
        },
        RemoveSubAttributes = new Dictionary<string, Action<ScimAddress>>(StringComparer.OrdinalIgnoreCase)
        {
            ["formatted"] = static item => item.Formatted = null,
            ["streetAddress"] = static item => item.StreetAddress = null,
            ["locality"] = static item => item.Locality = null,
            ["region"] = static item => item.Region = null,
            ["postalCode"] = static item => item.PostalCode = null,
            ["country"] = static item => item.Country = null,
            ["type"] = static item => item.Type = null,
            ["primary"] = static item => ((IScimPrimary)item).Primary = null,
        },
        MergeFromJson = static (item, value) =>
        {
            if (value.ValueKind != JsonValueKind.Object)
            {
                throw new ScimInvalidValueException("Each address must be a JSON object.");
            }

            if (ScimPatchJson.TryGetStringProperty(value, "formatted", out var formatted)) item.Formatted = formatted;
            if (ScimPatchJson.TryGetStringProperty(value, "streetAddress", out var street)) item.StreetAddress = street;
            if (ScimPatchJson.TryGetStringProperty(value, "locality", out var locality)) item.Locality = locality;
            if (ScimPatchJson.TryGetStringProperty(value, "region", out var region)) item.Region = region;
            if (ScimPatchJson.TryGetStringProperty(value, "postalCode", out var postal)) item.PostalCode = postal;
            if (ScimPatchJson.TryGetStringProperty(value, "country", out var country)) item.Country = country;
            if (ScimPatchJson.TryGetStringProperty(value, "type", out var type)) item.Type = type;
            if (ScimJsonHelpers.TryGetProperty(value, "primary", out var primary)) item.Primary = ScimPatchJson.ReadNullableBool(primary, "primary");
        },
        IsEmpty = static item => item.Formatted is null && item.StreetAddress is null && item.Locality is null && item.Region is null && item.PostalCode is null && item.Country is null && item.Type is null && item.Primary is null,
    };

    public static MultiValueAdapter<ScimMemberReference> Member { get; } = new()
    {
        ReadItem = ScimPatchJson.ReadMember,
        ToBag = ScimAttributeBag.FromMemberReference,
        DedupValue = static item => item.Value,
        SetSubAttributes = new Dictionary<string, Action<ScimMemberReference, JsonElement>>(StringComparer.OrdinalIgnoreCase)
        {
            ["value"] = static (item, value) => item.Value = ScimPatchJson.ReadNullableString(value, "value"),
            ["display"] = static (item, value) => item.Display = ScimPatchJson.ReadNullableString(value, "display"),
            ["type"] = static (item, value) => item.Type = ScimPatchJson.ReadNullableString(value, "type"),
            ["$ref"] = static (item, value) => item.Ref = ScimPatchJson.ReadNullableString(value, "$ref"),
        },
        RemoveSubAttributes = new Dictionary<string, Action<ScimMemberReference>>(StringComparer.OrdinalIgnoreCase)
        {
            ["value"] = static item => item.Value = null,
            ["display"] = static item => item.Display = null,
            ["type"] = static item => item.Type = null,
            ["$ref"] = static item => item.Ref = null,
        },
        MergeFromJson = static (item, value) =>
        {
            if (value.ValueKind == JsonValueKind.String)
            {
                item.Value = value.GetString();
                return;
            }

            if (value.ValueKind != JsonValueKind.Object)
            {
                throw new ScimInvalidValueException("Each group member must be a JSON object or a string identifier.");
            }

            if (ScimPatchJson.TryGetStringProperty(value, "value", out var v)) item.Value = v;
            if (ScimPatchJson.TryGetStringProperty(value, "display", out var display)) item.Display = display;
            if (ScimPatchJson.TryGetStringProperty(value, "type", out var type)) item.Type = type;
            if (ScimPatchJson.TryGetStringProperty(value, "$ref", out var reference)) item.Ref = reference;
        },
        IsEmpty = static item => item.Value is null && item.Display is null && item.Type is null && item.Ref is null,
    };
}

internal static class ScimPatchMultiValue
{
    public static List<T>? Apply<T>(
        List<T>? existing,
        ScimPatchOperationKind operation,
        string? subAttribute,
        ScimFilterNode? valueFilter,
        JsonElement value,
        MultiValueAdapter<T> adapter)
        where T : class
    {
        if (subAttribute is not null && !adapter.SetSubAttributes.ContainsKey(subAttribute))
        {
            throw new ScimInvalidPathException("Unknown sub-attribute in PATCH path.");
        }

        var list = existing is null ? new List<T>() : new List<T>(existing);

        if (valueFilter is null)
        {
            if (subAttribute is null)
            {
                return ApplyWhole(list, operation, value, adapter);
            }

            return ApplySubAttributeToAll(list, existing, operation, subAttribute, value, adapter);
        }

        return ApplyFiltered(list, existing, operation, subAttribute, valueFilter, value, adapter);
    }

    private static List<T>? ApplyWhole<T>(List<T> list, ScimPatchOperationKind operation, JsonElement value, MultiValueAdapter<T> adapter)
        where T : class
    {
        switch (operation)
        {
            case ScimPatchOperationKind.Remove:
                return null;

            case ScimPatchOperationKind.Replace:
                var replacement = ReadAndValidateIncoming(value, adapter);
                return Finish(replacement);

            case ScimPatchOperationKind.Add:
                var incoming = ReadIncoming(value, adapter);
                var newPrimaries = 0;
                foreach (var item in incoming)
                {
                    if (!IsDuplicate(list, item, adapter) && item is IScimPrimary { Primary: true })
                    {
                        newPrimaries++;
                    }
                }

                if (newPrimaries > 1)
                {
                    throw new ScimInvalidValueException("Only one value may have 'primary' set to true.");
                }

                foreach (var item in incoming)
                {
                    if (IsDuplicate(list, item, adapter))
                    {
                        continue;
                    }

                    list.Add(item);
                    ClearOtherPrimaries(list, item);
                }

                return Finish(list);

            default:
                return Finish(list);
        }
    }

    private static List<T>? ApplySubAttributeToAll<T>(
        List<T> list,
        List<T>? existing,
        ScimPatchOperationKind operation,
        string subAttribute,
        JsonElement value,
        MultiValueAdapter<T> adapter)
        where T : class
    {
        if (operation == ScimPatchOperationKind.Remove)
        {
            if (list.Count == 0)
            {
                return existing is null ? null : existing;
            }

            foreach (var item in list)
            {
                adapter.RemoveSubAttributes[subAttribute](item);
            }

            list.RemoveAll(item => adapter.IsEmpty(item));
            return Finish(list);
        }

        if (list.Count == 0)
        {
            throw new ScimNoTargetException("PATCH path does not match any values.");
        }

        foreach (var item in list)
        {
            SetSubAttribute(list, item, subAttribute, value, adapter);
        }

        return Finish(list);
    }

    private static List<T>? ApplyFiltered<T>(
        List<T> list,
        List<T>? existing,
        ScimPatchOperationKind operation,
        string? subAttribute,
        ScimFilterNode valueFilter,
        JsonElement value,
        MultiValueAdapter<T> adapter)
        where T : class
    {
        var matched = new List<int>();
        for (var i = 0; i < list.Count; i++)
        {
            if (ScimFilterEvaluator.MatchesValueFilter(valueFilter, adapter.ToBag(list[i])))
            {
                matched.Add(i);
            }
        }

        if (matched.Count == 0)
        {
            if (operation == ScimPatchOperationKind.Remove)
            {
                return existing is null ? null : existing;
            }

            throw new ScimNoTargetException("PATCH path did not match any values.");
        }

        if (subAttribute is null)
        {
            if (operation == ScimPatchOperationKind.Remove)
            {
                for (var i = matched.Count - 1; i >= 0; i--)
                {
                    list.RemoveAt(matched[i]);
                }

                return Finish(list);
            }

            if (operation == ScimPatchOperationKind.Replace)
            {
                var replacement = ReadAndValidateIncoming(value, adapter);
                var insertAt = matched[0];
                for (var i = matched.Count - 1; i >= 0; i--)
                {
                    list.RemoveAt(matched[i]);
                }

                insertAt = Math.Min(insertAt, list.Count);
                list.InsertRange(insertAt, replacement);
                foreach (var item in replacement)
                {
                    ClearOtherPrimaries(list, item);
                }

                return Finish(list);
            }

            // add to filtered target: merge a single object/string into every matched record
            var elements = ScimPatchJson.ReadItems(value, "value");
            if (elements.Count != 1)
            {
                throw new ScimInvalidValueException("PATCH add with a value filter requires a single value.");
            }

            foreach (var index in matched)
            {
                adapter.MergeFromJson(list[index], elements[0]);
                ClearOtherPrimaries(list, list[index]);
            }

            return Finish(list);
        }

        if (operation == ScimPatchOperationKind.Remove)
        {
            for (var i = matched.Count - 1; i >= 0; i--)
            {
                var item = list[matched[i]];
                adapter.RemoveSubAttributes[subAttribute](item);
                if (adapter.IsEmpty(item))
                {
                    list.RemoveAt(matched[i]);
                }
            }

            return Finish(list);
        }

        foreach (var index in matched)
        {
            SetSubAttribute(list, list[index], subAttribute, value, adapter);
        }

        return Finish(list);
    }

    private static void SetSubAttribute<T>(List<T> list, T item, string subAttribute, JsonElement value, MultiValueAdapter<T> adapter)
        where T : class
    {
        adapter.SetSubAttributes[subAttribute](item, value);
        ClearOtherPrimaries(list, item);
    }

    private static List<T> ReadAndValidateIncoming<T>(JsonElement value, MultiValueAdapter<T> adapter)
        where T : class
    {
        var items = ReadIncoming(value, adapter);
        var primaries = 0;
        foreach (var item in items)
        {
            if (item is IScimPrimary { Primary: true })
            {
                primaries++;
            }
        }

        if (primaries > 1)
        {
            throw new ScimInvalidValueException("Only one value may have 'primary' set to true.");
        }

        return items;
    }

    private static List<T> ReadIncoming<T>(JsonElement value, MultiValueAdapter<T> adapter)
        where T : class
    {
        var elements = ScimPatchJson.ReadItems(value, "value");
        var items = new List<T>(elements.Count);
        foreach (var element in elements)
        {
            items.Add(adapter.ReadItem(element));
        }

        return items;
    }

    private static bool IsDuplicate<T>(List<T> list, T candidate, MultiValueAdapter<T> adapter)
        where T : class
    {
        if (adapter.DedupValue is null)
        {
            return false;
        }

        var value = adapter.DedupValue(candidate);
        if (value is null)
        {
            return false;
        }

        var comparison = adapter.DedupIgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var existing in list)
        {
            if (string.Equals(adapter.DedupValue(existing), value, comparison))
            {
                return true;
            }
        }

        return false;
    }

    private static void ClearOtherPrimaries<T>(List<T> list, T item)
        where T : class
    {
        if (item is not IScimPrimary { Primary: true })
        {
            return;
        }

        foreach (var other in list)
        {
            if (!ReferenceEquals(other, item) && other is IScimPrimary { Primary: true } primary)
            {
                primary.Primary = false;
            }
        }
    }

    private static List<T>? Finish<T>(List<T> list)
        where T : class
    {
        if (list.Count == 0)
        {
            return null;
        }

        var primaryCount = 0;
        foreach (var item in list)
        {
            if (item is IScimPrimary { Primary: true })
            {
                primaryCount++;
            }
        }

        if (primaryCount > 1)
        {
            throw new ScimInvalidValueException("Only one value may have 'primary' set to true.");
        }

        return list;
    }
}
