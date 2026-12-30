using ScimKit;
using ScimKit.Patch;
using Xunit;

namespace ScimKit.Tests.Patch;

public sealed class EntraIdPatchDialectTests
{
    private static ScimUser EntraUser() => new()
    {
        Id = "u-1",
        UserName = "alice@example.com",
        DisplayName = "Alice Adams",
        Active = true,
        Emails = [new ScimMultiValue { Value = "alice@example.com", Type = "work", Primary = true }],
        EnterpriseUser = new ScimEnterpriseUser { Department = "Sales", EmployeeNumber = "E-7" },
    };

    private static ScimGroup EntraGroup() => new()
    {
        Id = "g-1",
        DisplayName = "Sales",
        Members = [new ScimMemberReference { Value = "u-1", Type = "User", Display = "Alice Adams" }],
    };

    [Fact]
    public void EntraId_UserDisableAndEnable_WithStringBooleansAndMixedCaseOps()
    {
        var disabled = PatchTestHelpers.Apply(EntraUser(), PatchTestHelpers.Op("Replace", "active", "\"False\""));
        Assert.False(disabled.Active);

        var enabled = PatchTestHelpers.Apply(disabled, PatchTestHelpers.Op("replace", "active", "\"True\""));
        Assert.True(enabled.Active);
    }

    [Fact]
    public void EntraId_UserAttributeUpdate_WithCapPathsAndEnterpriseExtension()
    {
        var patched = PatchTestHelpers.Apply(EntraUser(),
            PatchTestHelpers.Op("Replace", "DisplayName", "\"Alice Smith\""),
            PatchTestHelpers.Op("replace", "name.givenName", "\"Alicia\""),
            PatchTestHelpers.Op("Replace", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department", "\"Engineering\""),
            PatchTestHelpers.Op("add", "emails[type eq \"work\"].value", "\"alicia@example.com\""));

        Assert.Equal("Alice Smith", patched.DisplayName);
        Assert.Equal("Alicia", patched.Name!.GivenName);
        Assert.Equal("Engineering", patched.EnterpriseUser!.Department);
        Assert.Equal("E-7", patched.EnterpriseUser.EmployeeNumber);
        Assert.Equal("alicia@example.com", patched.Emails![0].Value);
    }

    [Fact]
    public void EntraId_GroupMembership_AddRemoveMissingAndReplace()
    {
        var added = PatchTestHelpers.Apply(EntraGroup(), PatchTestHelpers.Op("Add", "Members", """
        [
          {"value": "u-2", "display": "Bob", "type": "User"},
          {"value": "u-1", "display": "Alice Adams", "type": "User"}
        ]
        """));
        Assert.Equal(2, added.Members!.Count);
        Assert.Equal(["u-1", "u-2"], added.Members.Select(m => m.Value));

        var removed = PatchTestHelpers.Apply(added, PatchTestHelpers.Op("Remove", "members[value eq \"u-1\"]"));
        Assert.Single(removed.Members!);
        Assert.Equal("u-2", removed.Members![0].Value);

        // Removing a member that is not present is an idempotent success for Entra ID.
        var noOp = PatchTestHelpers.Apply(removed, PatchTestHelpers.Op("Remove", "members[value eq \"u-1\"]"));
        Assert.True(ScimResourceComparer.ContentEquals(removed, noOp));

        var replaced = PatchTestHelpers.Apply(added, PatchTestHelpers.Op("Replace", "members", """[{"value": "u-3", "type": "User", "display": "Carol"}]"""));
        var only = Assert.Single(replaced.Members!);
        Assert.Equal("u-3", only.Value);
    }

    [Fact]
    public void EntraId_RemoveAllMembers()
    {
        var patched = PatchTestHelpers.Apply(EntraGroup(), PatchTestHelpers.Op("remove", "members"));
        Assert.Null(patched.Members);
    }
}

public sealed class OktaPatchDialectTests
{
    private static ScimUser OktaUser() => new()
    {
        Id = "u-1",
        UserName = "bob@example.com",
        DisplayName = "Bob",
        Active = true,
        Name = new ScimName { GivenName = "Bob", FamilyName = "Brown" },
        Emails = [new ScimMultiValue { Value = "bob@example.com", Type = "work", Primary = true }],
    };

    private static ScimGroup OktaGroup() => new()
    {
        Id = "g-1",
        DisplayName = "Engineering",
        Members = [new ScimMemberReference { Value = "u-1", Type = "User", Display = "Bob" }],
    };

    [Fact]
    public void Okta_LowercaseOps_DeactivateAndProfileUpdate()
    {
        var patched = PatchTestHelpers.Apply(OktaUser(),
            PatchTestHelpers.Op("replace", "active", "false"),
            PatchTestHelpers.Op("replace", "name.givenName", "\"Robert\""),
            PatchTestHelpers.Op("replace", "title", "\"Staff Engineer\""),
            PatchTestHelpers.Op("add", "emails", """[{"value": "bob.brown@example.com", "type": "home"}]"""));

        Assert.False(patched.Active);
        Assert.Equal("Robert", patched.Name!.GivenName);
        Assert.Equal("Brown", patched.Name.FamilyName);
        Assert.Equal("Staff Engineer", patched.Title);
        Assert.Equal(2, patched.Emails!.Count);
    }

    [Fact]
    public void Okta_GroupMembership_AddReplaceAndRemove()
    {
        var added = PatchTestHelpers.Apply(OktaGroup(), PatchTestHelpers.Op("add", "members", """
        [{"value": "u-2", "type": "User", "display": "Carol"}]
        """));
        Assert.Equal(2, added.Members!.Count);

        var replaced = PatchTestHelpers.Apply(added, PatchTestHelpers.Op("replace", "members", """
        [{"value": "u-1", "type": "User", "display": "Bob"}, {"value": "u-3", "type": "User", "display": "Dave"}]
        """));
        Assert.Equal(["u-1", "u-3"], replaced.Members!.Select(m => m.Value));

        var removed = PatchTestHelpers.Apply(replaced, PatchTestHelpers.Op("remove", "members[value eq \"u-1\"]"));
        Assert.Equal("u-3", Assert.Single(removed.Members!).Value);
    }

    [Fact]
    public void Okta_AddNoPath_WithMembersArray_Appends()
    {
        var patched = PatchTestHelpers.Apply(OktaGroup(), PatchTestHelpers.Op("add", valueJson: """
        {"members": [{"value": "u-4", "type": "User"}], "externalId": "okta-ext-1"}
        """));
        Assert.Equal(2, patched.Members!.Count);
        Assert.Equal("okta-ext-1", patched.ExternalId);
    }

    [Fact]
    public void Okta_RemoveMembersByFilter_IsIdempotent()
    {
        var patched = PatchTestHelpers.Apply(OktaGroup(), PatchTestHelpers.Op("remove", "members[value eq \"missing\"]"));
        Assert.Single(patched.Members!);
    }
}
