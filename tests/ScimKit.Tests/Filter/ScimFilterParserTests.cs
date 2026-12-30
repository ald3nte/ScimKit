using ScimKit;
using ScimKit.Filter;
using Xunit;

namespace ScimKit.Tests.Filter;

public sealed class ScimFilterParserTests
{
    private static ScimFilterNode Parse(string filter) => ScimFilterParser.Parse(filter);

    [Fact]
    public void ParsesSimpleAttributeEquality()
    {
        var node = Assert.IsType<ScimAttributeExpression>(Parse("userName eq \"bjensen\""));
        Assert.Null(node.Path.SchemaUri);
        Assert.Equal("userName", node.Path.Attribute);
        Assert.Null(node.Path.SubAttribute);
        Assert.Equal(ScimFilterOperator.Eq, node.Operator);
        Assert.Equal(ScimLiteralKind.String, node.Literal!.Kind);
        Assert.Equal("bjensen", node.Literal.StringValue);
    }

    [Fact]
    public void NamesAndKeywordsAreCaseInsensitive()
    {
        var node = Assert.IsType<ScimAttributeExpression>(Parse("USERNAME Eq \"X\""));
        Assert.Equal("USERNAME", node.Path.Attribute);
        Assert.Equal(ScimFilterOperator.Eq, node.Operator);
        Assert.Equal("X", node.Literal!.StringValue);
    }

    [Theory]
    [InlineData("eq", ScimFilterOperator.Eq)]
    [InlineData("ne", ScimFilterOperator.Ne)]
    [InlineData("co", ScimFilterOperator.Co)]
    [InlineData("sw", ScimFilterOperator.Sw)]
    [InlineData("ew", ScimFilterOperator.Ew)]
    [InlineData("gt", ScimFilterOperator.Gt)]
    [InlineData("ge", ScimFilterOperator.Ge)]
    [InlineData("lt", ScimFilterOperator.Lt)]
    [InlineData("le", ScimFilterOperator.Le)]
    public void ParsesAllComparisonOperators(string op, ScimFilterOperator expected)
    {
        var node = Assert.IsType<ScimAttributeExpression>(Parse($"name.familyName {op} \"O'Malley\""));
        Assert.Equal(expected, node.Operator);
        Assert.Equal("name", node.Path.Attribute);
        Assert.Equal("familyName", node.Path.SubAttribute);
    }

    [Fact]
    public void ParsesPresenceOperator()
    {
        var node = Assert.IsType<ScimAttributeExpression>(Parse("emails pr"));
        Assert.Equal(ScimFilterOperator.Pr, node.Operator);
        Assert.Null(node.Literal);
    }

    [Fact]
    public void ParsesNumberBooleanAndNullLiterals()
    {
        var number = Assert.IsType<ScimAttributeExpression>(Parse("age ge 42"));
        Assert.Equal(ScimLiteralKind.Number, number.Literal!.Kind);
        Assert.Equal(42d, number.Literal.NumberValue);

        var negative = Assert.IsType<ScimAttributeExpression>(Parse("score lt -1.5e2"));
        Assert.Equal(-150d, negative.Literal!.NumberValue);

        var boolean = Assert.IsType<ScimAttributeExpression>(Parse("active eq TRUE"));
        Assert.Equal(ScimLiteralKind.Boolean, boolean.Literal!.Kind);
        Assert.True(boolean.Literal.BooleanValue);

        var nullLiteral = Assert.IsType<ScimAttributeExpression>(Parse("title eq null"));
        Assert.Equal(ScimLiteralKind.Null, nullLiteral.Literal!.Kind);
    }

    [Fact]
    public void RespectsOperatorPrecedence()
    {
        var or = Assert.IsType<ScimLogicalExpression>(Parse("a eq 1 or b eq 2 and c eq 3"));
        Assert.False(or.IsAnd);
        Assert.IsType<ScimAttributeExpression>(or.Left);
        var and = Assert.IsType<ScimLogicalExpression>(or.Right);
        Assert.True(and.IsAnd);

        var root = Assert.IsType<ScimLogicalExpression>(Parse("not (a eq 1 and b eq 2) or c eq 3"));
        Assert.False(root.IsAnd);
        var not = Assert.IsType<ScimNotExpression>(root.Left);
        Assert.True(Assert.IsType<ScimLogicalExpression>(not.Operand).IsAnd);
    }

    [Fact]
    public void ParsesNestedParentheses()
    {
        var and = Assert.IsType<ScimLogicalExpression>(Parse("((a eq 1 or b eq 2) and (c eq 3 or not (d eq 4)))"));
        Assert.True(and.IsAnd);
        var left = Assert.IsType<ScimLogicalExpression>(and.Left);
        Assert.False(left.IsAnd);
        var right = Assert.IsType<ScimLogicalExpression>(and.Right);
        Assert.IsType<ScimNotExpression>(right.Right);
    }

    [Fact]
    public void ParsesValuePathWithFullInnerFilter()
    {
        var valuePath = Assert.IsType<ScimValuePathExpression>(Parse("emails[type eq \"work\" and value ew \"example.com\"]"));
        Assert.Equal("emails", valuePath.Path.Attribute);
        Assert.Null(valuePath.Path.SubAttribute);
        var inner = Assert.IsType<ScimLogicalExpression>(valuePath.Filter);
        Assert.True(inner.IsAnd);

        var nested = Assert.IsType<ScimValuePathExpression>(Parse("emails[type eq \"work\" or (primary eq true and not (value co \"x\"))]"));
        Assert.False(Assert.IsType<ScimLogicalExpression>(nested.Filter).IsAnd);
    }

    [Fact]
    public void ParsesEnterpriseUrnAndSubAttributeWithoutConfusingVersionDot()
    {
        var node = Assert.IsType<ScimAttributeExpression>(
            Parse("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department eq \"Platform\""));
        Assert.Equal(ScimSchemas.EnterpriseUser, node.Path.SchemaUri);
        Assert.Equal("department", node.Path.Attribute);
        Assert.Null(node.Path.SubAttribute);

        var manager = Assert.IsType<ScimAttributeExpression>(
            Parse("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager.value eq \"m-1\""));
        Assert.Equal(ScimSchemas.EnterpriseUser, manager.Path.SchemaUri);
        Assert.Equal("manager", manager.Path.Attribute);
        Assert.Equal("value", manager.Path.SubAttribute);

        var unknownUrn = Assert.IsType<ScimAttributeExpression>(Parse("urn:example:custom:1.0:Thing:attr eq \"x\""));
        Assert.Equal("urn:example:custom:1.0:Thing", unknownUrn.Path.SchemaUri);
        Assert.Equal("attr", unknownUrn.Path.Attribute);

        var coreUrn = Assert.IsType<ScimAttributeExpression>(Parse("urn:ietf:params:scim:schemas:core:2.0:User:name.givenName eq \"Alice\""));
        Assert.Equal(ScimSchemas.User, coreUrn.Path.SchemaUri);
        Assert.Equal("name", coreUrn.Path.Attribute);
        Assert.Equal("givenName", coreUrn.Path.SubAttribute);
    }

    [Fact]
    public void ParsesJsonEscapesInStringLiterals()
    {
        var node = Assert.IsType<ScimAttributeExpression>(Parse("displayName eq \"a\\\"b\\\\c\\/d\\n\\t\\u0041\""));
        Assert.Equal("a\"b\\c/d\n\tA", node.Literal!.StringValue);
    }

    [Fact]
    public void ParsesValuePathWithoutOuterAttributeExpression_AndNoSpaceAfterOperator()
    {
        var valuePath = Assert.IsType<ScimValuePathExpression>(Parse("members[value eq\"2819c223\"]"));
        var inner = Assert.IsType<ScimAttributeExpression>(valuePath.Filter);
        Assert.Equal("2819c223", inner.Literal!.StringValue);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("userName")]
    [InlineData("userName eq")]
    [InlineData("userName eq \"unterminated")]
    [InlineData("userName eq \"bad\\qescape\"")]
    [InlineData("userName xx \"x\"")]
    [InlineData("userName eq \"x\" trailing")]
    [InlineData("userName eq \"x\" and")]
    [InlineData("(userName eq \"x\"")]
    [InlineData("userName eq \"x\")")]
    [InlineData("emails[type eq \"work\"")]
    [InlineData("emails[type eq \"work\"].value eq \"x\"")]
    [InlineData("emails[]")]
    [InlineData("1abc eq \"x\"")]
    [InlineData("name..givenName eq \"x\"")]
    [InlineData("name. eq \"x\"")]
    [InlineData("userName pr \"x\"")]
    [InlineData("not userName eq \"x\"")]
    [InlineData("not (userName eq \"x\"")]
    [InlineData("userName eq 01")]
    [InlineData("userName eq 1.")]
    public void RejectsInvalidFilters_WithInvalidFilterException(string filter)
    {
        var exception = Assert.Throws<ScimInvalidFilterException>(() => Parse(filter));
        if (!string.IsNullOrWhiteSpace(filter))
        {
            Assert.DoesNotContain(filter, exception.Detail);
        }
    }

    [Fact]
    public void EnforcesLengthLimit()
    {
        var limits = new ScimFilterLimits { MaxLength = 10 };
        var ex = Assert.Throws<ScimInvalidFilterException>(() => ScimFilterParser.Parse("userName eq \"alice@example.com\"", limits));
        Assert.Contains("length", ex.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnforcesDepthLimit_OnParenthesesAndValuePaths()
    {
        var limits = new ScimFilterLimits { MaxDepth = 3 };
        Assert.Throws<ScimInvalidFilterException>(() => ScimFilterParser.Parse("((((a eq 1))))", limits));

        var deepValuePath = new string('a', 1) + string.Concat(Enumerable.Repeat("[a", 10)) + " eq 1" + new string(']', 10);
        Assert.Throws<ScimInvalidFilterException>(() => ScimFilterParser.Parse(deepValuePath, new ScimFilterLimits { MaxDepth = 4 }));
    }

    [Fact]
    public void EnforcesNodeLimit()
    {
        var limits = new ScimFilterLimits { MaxNodes = 2 };
        Assert.Throws<ScimInvalidFilterException>(() => ScimFilterParser.Parse("a eq 1 and b eq 2", limits));
        ScimFilterParser.Parse("a eq 1", limits);
    }

    [Fact]
    public void EnforcesTokenLimit()
    {
        var limits = new ScimFilterLimits { MaxTokens = 2 };
        Assert.Throws<ScimInvalidFilterException>(() => ScimFilterParser.Parse("a eq 1", limits));
        ScimFilterParser.Parse("a pr", limits);
    }

    [Fact]
    public void DeeplyNestedInput_IsRejectedWithoutStackOverflow()
    {
        var filter = new string('(', 5000) + "a eq 1" + new string(')', 5000);
        var ex = Assert.Throws<ScimInvalidFilterException>(() => ScimFilterParser.Parse(filter, new ScimFilterLimits { MaxLength = 20000 }));
        Assert.Contains("depth", ex.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EmptyLimitsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScimFilterLimits { MaxLength = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScimFilterLimits { MaxDepth = 0 });
    }
}
