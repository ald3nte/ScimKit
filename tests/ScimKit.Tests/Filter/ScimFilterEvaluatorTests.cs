using ScimKit;
using ScimKit.Filter;
using Xunit;

namespace ScimKit.Tests.Filter;

public sealed class ScimFilterEvaluatorTests
{
    private static ScimAttributeBag UserBag() => ScimAttributeBag.FromUser(new ScimUser
    {
        Id = "u-1",
        ExternalId = "ext-1",
        UserName = "Alice@Example.com",
        DisplayName = "Alice Adams",
        Title = "Engineer",
        Active = true,
        Name = new ScimName { GivenName = "Alice", FamilyName = "Adams" },
        Emails =
        [
            new ScimMultiValue { Value = "alice@example.com", Type = "work", Primary = true },
            new ScimMultiValue { Value = "alice@home.example", Type = "home", Primary = false },
        ],
        Groups = [new ScimMemberReference { Value = "g-1", Type = "direct", Display = "Admins" }],
        EnterpriseUser = new ScimEnterpriseUser { Department = "Platform", Manager = new ScimManager { Value = "m-1", DisplayName = "Bob" } },
        Meta = new ScimMeta
        {
            ResourceType = "User",
            Created = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero),
            LastModified = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero),
        },
    });

    private static bool Eval(string filter, ScimAttributeBag? bag = null) =>
        ScimFilterEvaluator.Matches(ScimFilterParser.Parse(filter), bag ?? UserBag());

    [Theory]
    [InlineData("userName eq \"alice@example.com\"", true)]
    [InlineData("userName eq \"ALICE@EXAMPLE.COM\"", true)]
    [InlineData("userName ne \"bob@example.com\"", true)]
    [InlineData("userName co \"@example\"", true)]
    [InlineData("userName sw \"alice@\"", true)]
    [InlineData("userName ew \".COM\"", true)]
    [InlineData("userName gt \"a\"", true)]
    [InlineData("userName lt \"a\"", false)]
    [InlineData("displayName co \"adams\"", true)]
    public void EvaluatesStringComparisonsCaseInsensitively(string filter, bool expected)
    {
        Assert.Equal(expected, Eval(filter));
    }

    [Theory]
    [InlineData("title ne \"Engineer\"", false)]
    [InlineData("not (title eq \"Engineer\")", false)]
    [InlineData("title eq \"Engineer\"", true)]
    [InlineData("title pr", true)]
    public void EvaluatesSingleValuedAttributes(string filter, bool expected)
    {
        Assert.Equal(expected, Eval(filter));
    }

    [Fact]
    public void Ne_RequiresAttributeToBePresent()
    {
        var user = new ScimUser { UserName = "u" }; // title missing
        var bag = ScimAttributeBag.FromUser(user);

        Assert.False(Eval("title ne \"Engineer\"", bag));
        Assert.True(Eval("not (title eq \"Engineer\")", bag));
        Assert.False(Eval("title pr", bag));
        Assert.True(Eval("title eq null", bag));
        Assert.False(Eval("title ne null", bag));
        Assert.True(Eval("not (title pr)", bag));
    }

    [Fact]
    public void EvaluatesMultiValuedAndValuePathFilters()
    {
        Assert.True(Eval("emails.value eq \"alice@example.com\""));
        Assert.True(Eval("emails.value co \"home.example\""));
        Assert.False(Eval("emails.value eq \"missing@example.com\""));
        Assert.False(Eval("emails.type ne \"work\""));
        Assert.True(Eval("emails pr"));
        Assert.True(Eval("emails[type eq \"work\" and value ew \"@example.com\"]"));
        Assert.True(Eval("emails[type eq \"home\" and primary eq false]"));
        Assert.False(Eval("emails[type eq \"other\"]"));
        Assert.True(Eval("not (emails[type eq \"other\"])"));
        Assert.True(Eval("emails.primary eq true"));
    }

    [Fact]
    public void Ne_OnMultiValued_IsTrueOnlyWhenNoValueEquals_AndAttributeExists()
    {
        var bag = ScimAttributeBag.FromUser(new ScimUser
        {
            UserName = "u",
            Emails = [new ScimMultiValue { Value = "a@x", Type = "home" }],
        });

        Assert.True(Eval("emails.type ne \"work\"", bag));
        Assert.False(Eval("emails.type ne \"home\"", bag));

        var noEmails = ScimAttributeBag.FromUser(new ScimUser { UserName = "u" });
        Assert.False(Eval("emails.type ne \"work\"", noEmails));
        Assert.True(Eval("not (emails.type ne \"work\")", noEmails));
    }

    [Fact]
    public void EvaluatesPresenceForEmptyComplexAndEmptyLists()
    {
        var bag = ScimAttributeBag.FromUser(new ScimUser { UserName = "u", Emails = [], Name = new ScimName() });
        Assert.False(Eval("emails pr", bag));
        Assert.False(Eval("name pr", bag));
        Assert.False(Eval("name.givenName pr", bag));
        Assert.True(Eval("userName pr", bag));
        Assert.True(Eval("active pr", bag));
    }

    [Fact]
    public void EvaluatesEnterpriseExtensionAndSubAttributes()
    {
        Assert.True(Eval("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department eq \"Platform\""));
        Assert.True(Eval("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager.value eq \"m-1\""));
        Assert.True(Eval("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager.displayName co \"bo\""));
        Assert.False(Eval("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:costCenter pr"));
        Assert.False(Eval("urn:example:unknown:User:department eq \"Platform\""));
    }

    [Fact]
    public void EvaluatesBooleanAndDateAttributes()
    {
        Assert.True(Eval("active eq true"));
        Assert.False(Eval("active eq false"));
        Assert.True(Eval("active ne false"));
        Assert.True(Eval("meta.lastModified gt \"2026-01-01T00:00:00Z\""));
        Assert.False(Eval("meta.lastModified gt \"2026-06-01T15:00:00+02:00\"")); // 13:00Z > 12:00Z
        Assert.True(Eval("meta.created le \"2026-01-02T00:00:00Z\""));
        Assert.False(Eval("meta.created gt \"2026-01-02T00:00:00Z\""));
        Assert.False(Eval("meta.created gt \"not-a-date\""));
    }

    [Fact]
    public void EvaluatesGroupAttributesAndMemberValuePath()
    {
        var bag = ScimAttributeBag.FromGroup(new ScimGroup
        {
            Id = "g-1",
            DisplayName = "Admins",
            Members =
            [
                new ScimMemberReference { Value = "u-1", Type = "User", Display = "Alice" },
                new ScimMemberReference { Value = "g-2", Type = "Group", Display = "Nested" },
            ],
        });

        Assert.True(Eval("displayName eq \"admins\"", bag));
        Assert.True(Eval("members pr", bag));
        Assert.True(Eval("members.value eq \"u-1\"", bag));
        Assert.True(Eval("members[value eq \"g-2\" and type eq \"Group\"]", bag));
        Assert.False(Eval("members[value eq \"missing\"]", bag));
        Assert.True(Eval("id eq \"g-1\"", bag));
    }

    [Fact]
    public void EvaluatesLogicalOperatorsAndParentheses()
    {
        Assert.True(Eval("active eq true and (title eq \"Engineer\" or title eq \"Manager\")"));
        Assert.False(Eval("active eq false and userName eq \"x\""));
        Assert.True(Eval("active eq false or userName eq \"alice@example.com\" and title pr"));
        Assert.True(Eval("not (active eq false or title eq \"Manager\")"));
        Assert.False(Eval("not (userName eq \"alice@example.com\")"));
        Assert.False(Eval("unknownAttr eq \"x\""));
        Assert.True(Eval("not (unknownAttr eq \"x\")"));
    }

    [Fact]
    public void EvaluatesNumbersOnCustomBags()
    {
        var bag = new ScimAttributeBag()
            .Set("score", 42)
            .Set("ratio", 1.5)
            .Set("tags", new List<object?> { "alpha", "beta" });

        Assert.True(Eval("score eq 42", bag));
        Assert.True(Eval("score gt 41.5", bag));
        Assert.True(Eval("score ge 42", bag));
        Assert.False(Eval("score lt 42", bag));
        Assert.True(Eval("ratio eq 1.5", bag));
        Assert.True(Eval("score eq \"42\"", bag) is false);
        Assert.True(Eval("tags eq \"beta\"", bag));
        Assert.True(Eval("tags[value eq \"alpha\"]", bag));
        Assert.True(Eval("tags pr", bag));
    }

    [Fact]
    public void MatchesValueFilter_EvaluatesComplexItems()
    {
        var email = ScimAttributeBag.FromMultiValue(new ScimMultiValue { Value = "a@b.com", Type = "work", Primary = true });
        Assert.True(ScimFilterEvaluator.MatchesValueFilter(ScimFilterParser.Parse("type eq \"WORK\" and primary eq true"), email));
        Assert.False(ScimFilterEvaluator.MatchesValueFilter(ScimFilterParser.Parse("type eq \"home\""), email));
    }
}
