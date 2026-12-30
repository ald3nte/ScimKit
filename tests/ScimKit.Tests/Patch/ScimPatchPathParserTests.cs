using ScimKit;
using ScimKit.Filter;
using ScimKit.Patch;
using Xunit;

namespace ScimKit.Tests.Patch;

public sealed class ScimPatchPathParserTests
{
    [Fact]
    public void ParsesSimpleAndNestedPaths()
    {
        var active = ScimPatchPathParser.Parse("active");
        Assert.Null(active.SchemaUri);
        Assert.Equal("active", active.Attribute);
        Assert.Null(active.SubAttribute);

        var name = ScimPatchPathParser.Parse("name.familyName");
        Assert.Equal("name", name.Attribute);
        Assert.Equal("familyName", name.SubAttribute);

        var ext = ScimPatchPathParser.Parse("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department");
        Assert.Equal(ScimSchemas.EnterpriseUser, ext.SchemaUri);
        Assert.Equal("department", ext.Attribute);
        Assert.Null(ext.SubAttribute);

        var schemaOnly = ScimPatchPathParser.Parse("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User");
        Assert.Equal(ScimSchemas.EnterpriseUser, schemaOnly.SchemaUri);
        Assert.Null(schemaOnly.Attribute);
    }

    [Fact]
    public void ParsesValuePathWithSubAttributeAndFilter()
    {
        var email = ScimPatchPathParser.Parse("emails[type eq \"work\"].value");
        Assert.Equal("emails", email.Attribute);
        Assert.Equal("value", email.SubAttribute);
        var filter = Assert.IsType<ScimAttributeExpression>(email.ValueFilter);
        Assert.Equal("type", filter.Path.Attribute);
        Assert.Equal(ScimFilterOperator.Eq, filter.Operator);
        Assert.Equal("work", filter.Literal!.StringValue);

        var member = ScimPatchPathParser.Parse("members[value eq\"2819c223\"]");
        Assert.Equal("members", member.Attribute);
        Assert.Null(member.SubAttribute);
        Assert.Equal("2819c223", Assert.IsType<ScimAttributeExpression>(member.ValueFilter).Literal!.StringValue);

        var complex = ScimPatchPathParser.Parse("addresses[type eq \"work\" and primary eq true].streetAddress");
        Assert.Equal("addresses", complex.Attribute);
        Assert.Equal("streetAddress", complex.SubAttribute);
        Assert.True(Assert.IsType<ScimLogicalExpression>(complex.ValueFilter).IsAnd);

        var nested = ScimPatchPathParser.Parse("members[value eq \"x\" and not (type eq \"Group\")]");
        Assert.IsType<ScimNotExpression>(Assert.IsType<ScimLogicalExpression>(nested.ValueFilter).Right);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1bad")]
    [InlineData("name.")]
    [InlineData(".name")]
    [InlineData("name..givenName")]
    [InlineData("members[")]
    [InlineData("members[value eq \"x\"")]
    [InlineData("members[value eq \"x\"].display.extra")]
    [InlineData("members[value eq \"x\"].$ref")]
    [InlineData("members[value eq \"x\"]x")]
    [InlineData("members[]")]
    [InlineData("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User[value eq \"x\"]")]
    [InlineData("urn:not-a-urn")]
    public void RejectsInvalidPaths_WithInvalidPathException(string path)
    {
        var exception = Assert.Throws<ScimInvalidPathException>(() => ScimPatchPathParser.Parse(path));
        if (!string.IsNullOrWhiteSpace(path))
        {
            Assert.DoesNotContain(path, exception.Detail);
        }
    }

    [Fact]
    public void EnforcesLengthLimit_WithInvalidValue()
    {
        var longPath = "emails[type eq \"work\"]" + new string(' ', ScimPatchPathParser.MaxPathLength);
        var exception = Assert.Throws<ScimInvalidValueException>(() => ScimPatchPathParser.Parse(longPath));
        Assert.Contains("512", exception.Detail);

        // A long PATCH path must be rejected by HTTP as 400 invalidValue as well.
        Assert.IsType<ScimInvalidValueException>(Record.Exception(() => ScimPatchPathParser.Parse(new string('a', 600))));
    }
}
