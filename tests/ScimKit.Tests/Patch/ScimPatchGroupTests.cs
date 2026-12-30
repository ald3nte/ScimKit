using ScimKit;
using ScimKit.Patch;
using Xunit;

namespace ScimKit.Tests.Patch;

public sealed class ScimPatchGroupTests
{
    private static ScimGroup Group() => new()
    {
        Id = "g-1",
        DisplayName = "Admins",
        ExternalId = "ext-g",
        Members =
        [
            new ScimMemberReference { Value = "u-1", Type = "User", Display = "Alice" },
            new ScimMemberReference { Value = "g-2", Type = "Group", Display = "Nested" },
        ],
    };

    [Fact]
    public void Add_NoPath_AppendsMembers_AndReplacesDisplayName()
    {
        var original = Group();
        var patched = PatchTestHelpers.Apply(original, PatchTestHelpers.Op("add", valueJson: """
        {
          "displayName": "Administrators",
          "members": [{"value": "u-2", "type": "User", "display": "Bob"}, "u-3", {"value": "u-1", "type": "User"}]
        }
        """));

        Assert.Equal("Administrators", patched.DisplayName);
        Assert.Equal(4, patched.Members!.Count);
        Assert.Equal(["u-1", "g-2", "u-2", "u-3"], patched.Members.Select(m => m.Value));
        Assert.Equal("u-3", patched.Members[3].Value);
        Assert.Equal(2, original.Members!.Count);
    }

    [Fact]
    public void Replace_NoPath_ReplacesMembersList()
    {
        var patched = PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", valueJson: """
        {"displayName": "Ops", "members": [{"value": "u-9", "type": "User"}]}
        """));
        Assert.Equal("Ops", patched.DisplayName);
        var member = Assert.Single(patched.Members!);
        Assert.Equal("u-9", member.Value);
    }

    [Fact]
    public void Replace_Members_WithEmptyArray_ClearsMembers()
    {
        var patched = PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", "members", "[]"));
        Assert.Null(patched.Members);
    }

    [Fact]
    public void Remove_Members_AndFilteredMember()
    {
        var one = PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("remove", "members[value eq \"u-1\"]"));
        var member = Assert.Single(one.Members!);
        Assert.Equal("g-2", member.Value);

        var all = PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("remove", "members"));
        Assert.Null(all.Members);

        var missing = PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("remove", "members[value eq \"missing\"]"));
        Assert.True(ScimResourceComparer.ContentEquals(Group(), missing));

        var last = PatchTestHelpers.Apply(one, PatchTestHelpers.Op("remove", "members[value eq \"g-2\"]"));
        Assert.Null(last.Members);
    }

    [Fact]
    public void Replace_FilteredMember_NoMatchIsNoTarget()
    {
        Assert.Throws<ScimNoTargetException>(() => PatchTestHelpers.Apply(Group(),
            PatchTestHelpers.Op("replace", "members[value eq \"missing\"]", """{"value": "u-1", "type": "User"}""")));
        Assert.Throws<ScimNoTargetException>(() => PatchTestHelpers.Apply(Group(),
            PatchTestHelpers.Op("replace", "members[value eq \"missing\"].display", "\"X\"")));
    }

    [Fact]
    public void Replace_FilteredMember_ReplacesRecord()
    {
        var patched = PatchTestHelpers.Apply(Group(),
            PatchTestHelpers.Op("replace", "members[value eq \"g-2\"]", """{"value": "u-7", "type": "User", "display": "Seven"}"""));

        Assert.Equal(2, patched.Members!.Count);
        Assert.Equal("u-1", patched.Members[0].Value);
        Assert.Equal("u-7", patched.Members[1].Value);
        Assert.Equal("User", patched.Members[1].Type);
    }

    [Fact]
    public void Members_SubAttribute_ReplaceAndRemove()
    {
        var display = PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", "members[value eq \"u-1\"].display", "\"Alicia\""));
        Assert.Equal("Alicia", display.Members![0].Display);
        Assert.Equal("Nested", display.Members[1].Display);

        var noDisplay = PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("remove", "members[value eq \"u-1\"].display"));
        Assert.Null(noDisplay.Members![0].Display);
        Assert.Equal("u-1", noDisplay.Members[0].Value);

        Assert.Throws<ScimInvalidPathException>(() => PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", "members[value eq \"u-1\"].unknown", "\"x\"")));
    }

    [Fact]
    public void Remove_RequiredDisplayName_AndReadOnly_ThrowMutability()
    {
        Assert.Throws<ScimMutabilityException>(() => PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("remove", "displayName")));
        Assert.Throws<ScimMutabilityException>(() => PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", "id", "\"x\"")));
        Assert.Throws<ScimMutabilityException>(() => PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", "meta.version", "\"x\"")));
        Assert.Throws<ScimMutabilityException>(() => PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", "schemas", "[]")));
        Assert.Throws<ScimInvalidValueException>(() => PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", "displayName", "\"   \"")));
        Assert.Throws<ScimInvalidPathException>(() => PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", "unknown", "\"x\"")));
        Assert.Throws<ScimInvalidPathException>(() => PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department", "\"X\"")));
    }

    [Fact]
    public void ExternalId_CanBeAddedReplacedAndRemoved()
    {
        var replaced = PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", "externalId", "\"new-ext\""));
        Assert.Equal("new-ext", replaced.ExternalId);
        var removed = PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("remove", "externalId"));
        Assert.Null(removed.ExternalId);
        var added = PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("add", "externalId", "\"added\""));
        Assert.Equal("added", added.ExternalId);
    }

    [Fact]
    public void Members_WithInvalidJsonShape_AreRejected()
    {
        Assert.Throws<ScimInvalidValueException>(() => PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("add", "members", "42")));
        Assert.Throws<ScimInvalidValueException>(() => PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("replace", "members", "42")));
        Assert.Throws<ScimInvalidValueException>(() => PatchTestHelpers.Apply(Group(), PatchTestHelpers.Op("add", "members", "[42]")));
    }
}
