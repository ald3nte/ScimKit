using ScimKit.Filter;

namespace ScimKit.Patch;

/// <summary>Parsed RFC 7644 §3.5.2 PATCH path. <see cref="Attribute"/> is null for a schema-only extension path.</summary>
public sealed class ScimPatchPath
{
    public ScimPatchPath(string? schemaUri, string? attribute, string? subAttribute, ScimFilterNode? valueFilter)
    {
        SchemaUri = schemaUri;
        Attribute = attribute;
        SubAttribute = subAttribute;
        ValueFilter = valueFilter;
    }

    public string? SchemaUri { get; }

    public string? Attribute { get; }

    public string? SubAttribute { get; }

    public ScimFilterNode? ValueFilter { get; }

    public bool IsSchemaOnly => Attribute is null;
}
