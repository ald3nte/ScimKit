namespace ScimKit.Filter;

/// <summary>Lightweight AST metrics (no allocations) for telemetry tags.</summary>
public static class ScimFilterMetrics
{
    public static int CountNodes(ScimFilterNode? filter) => filter switch
    {
        null => 0,
        ScimAttributeExpression => 1,
        ScimValuePathExpression valuePath => 1 + CountNodes(valuePath.Filter),
        ScimLogicalExpression logical => 1 + CountNodes(logical.Left) + CountNodes(logical.Right),
        ScimNotExpression not => 1 + CountNodes(not.Operand),
        _ => 0,
    };
}
