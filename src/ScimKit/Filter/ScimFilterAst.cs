using System.Text;

namespace ScimKit.Filter;

public enum ScimFilterOperator
{
    Eq,
    Ne,
    Co,
    Sw,
    Ew,
    Gt,
    Ge,
    Lt,
    Le,
    Pr,
}

public enum ScimLiteralKind
{
    String,
    Number,
    Boolean,
    Null,
}

/// <summary>A literal value from a SCIM filter expression.</summary>
public sealed class ScimLiteral
{
    private ScimLiteral(ScimLiteralKind kind, string? stringValue, double numberValue, bool booleanValue)
    {
        Kind = kind;
        StringValue = stringValue;
        NumberValue = numberValue;
        BooleanValue = booleanValue;
    }

    public ScimLiteralKind Kind { get; }

    public string? StringValue { get; }

    public double NumberValue { get; }

    public bool BooleanValue { get; }

    public static ScimLiteral FromString(string value) => new(ScimLiteralKind.String, value, 0, false);

    public static ScimLiteral FromNumber(double value) => new(ScimLiteralKind.Number, null, value, false);

    public static ScimLiteral FromBoolean(bool value) => new(ScimLiteralKind.Boolean, null, 0, value);

    public static ScimLiteral Null { get; } = new(ScimLiteralKind.Null, null, 0, false);
}

/// <summary>Attribute path in a filter or PATCH path: <c>[schemaUrn:]attribute[.subAttribute]</c>.</summary>
public sealed class ScimAttributePath
{
    public ScimAttributePath(string? schemaUri, string attribute, string? subAttribute = null)
    {
        SchemaUri = schemaUri;
        Attribute = attribute;
        SubAttribute = subAttribute;
    }

    public string? SchemaUri { get; }

    public string Attribute { get; }

    public string? SubAttribute { get; }

    /// <summary>True for a schema-only projection path (for example a whole enterprise extension).</summary>
    public bool IsSchemaOnly => string.Equals(Attribute, "*", StringComparison.Ordinal);

    public static ScimAttributePath ForSchema(string schemaUri) => new(schemaUri, "*");

    public override string ToString()
    {
        var builder = new StringBuilder();
        if (!string.IsNullOrEmpty(SchemaUri))
        {
            if (IsSchemaOnly)
            {
                return SchemaUri;
            }

            builder.Append(SchemaUri).Append(':');
        }

        builder.Append(Attribute);
        if (!string.IsNullOrEmpty(SubAttribute))
        {
            builder.Append('.').Append(SubAttribute);
        }

        return builder.ToString();
    }
}

public abstract class ScimFilterNode
{
}

public sealed class ScimAttributeExpression : ScimFilterNode
{
    public ScimAttributeExpression(ScimAttributePath path, ScimFilterOperator @operator, ScimLiteral? literal)
    {
        Path = path;
        Operator = @operator;
        Literal = literal;
    }

    public ScimAttributePath Path { get; }

    public ScimFilterOperator Operator { get; }

    /// <summary>Null for <see cref="ScimFilterOperator.Pr"/>.</summary>
    public ScimLiteral? Literal { get; }
}

/// <summary>Boolean <c>attr[valFilter]</c> expression (RFC 7644 filter valuePath).</summary>
public sealed class ScimValuePathExpression : ScimFilterNode
{
    public ScimValuePathExpression(ScimAttributePath path, ScimFilterNode filter)
    {
        Path = path;
        Filter = filter;
    }

    public ScimAttributePath Path { get; }

    public ScimFilterNode Filter { get; }
}

public sealed class ScimLogicalExpression : ScimFilterNode
{
    public ScimLogicalExpression(bool isAnd, ScimFilterNode left, ScimFilterNode right)
    {
        IsAnd = isAnd;
        Left = left;
        Right = right;
    }

    public bool IsAnd { get; }

    public ScimFilterNode Left { get; }

    public ScimFilterNode Right { get; }
}

public sealed class ScimNotExpression : ScimFilterNode
{
    public ScimNotExpression(ScimFilterNode operand)
    {
        Operand = operand;
    }

    public ScimFilterNode Operand { get; }
}
