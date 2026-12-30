using System.Text.Json;
using ScimKit;
using ScimKit.Filter;
using ScimKit.Patch;
using Xunit;

namespace ScimKit.Tests.Patch;

internal static class PatchTestHelpers
{
    public static ScimPatchOperation Op(string op, string? path = null, string? valueJson = null)
    {
        var operation = new ScimPatchOperation { Op = op, Path = path };
        if (valueJson is not null)
        {
            using var doc = JsonDocument.Parse(valueJson);
            operation.Value = doc.RootElement.Clone();
        }

        return operation;
    }

    public static ScimUser Apply(ScimUser user, params ScimPatchOperation[] operations) =>
        ScimPatchEngine.Apply(user, operations);

    public static ScimGroup Apply(ScimGroup group, params ScimPatchOperation[] operations) =>
        ScimPatchEngine.Apply(group, operations);
}

public sealed class ScimPatchUserTests
{
    private static ScimUser User() => new()
    {
        Id = "u-1",
        UserName = "alice@example.com",
        DisplayName = "Alice",
        Title = "Engineer",
        Active = true,
        Name = new ScimName { GivenName = "Alice", FamilyName = "Adams" },
        Emails =
        [
            new ScimMultiValue { Value = "alice@work.example", Type = "work", Primary = true },
            new ScimMultiValue { Value = "alice@home.example", Type = "home" },
        ],
        EnterpriseUser = new ScimEnterpriseUser { EmployeeNumber = "E-1", Department = "Platform" },
    };

    [Fact]
    public void Add_NoPath_MergesComplex_ReplacesSingle_AndAppendsMultiValued()
    {
        var original = User();
        var patched = PatchTestHelpers.Apply(original,
            PatchTestHelpers.Op("add", valueJson: """
            {
              "name": {"givenName": "Alicia"},
              "title": "Principal",
              "emails": [{"value": "alicia@example.com", "type": "other"}],
              "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User": {"department": "Research", "costCenter": "CC-9"},
              "unknownAttribute": "ignored"
            }
            """));

        Assert.Equal("Alicia", patched.Name!.GivenName);
        Assert.Equal("Adams", patched.Name.FamilyName);
        Assert.Equal("Principal", patched.Title);
        Assert.Equal(3, patched.Emails!.Count);
        Assert.Equal("Research", patched.EnterpriseUser!.Department);
        Assert.Equal("CC-9", patched.EnterpriseUser.CostCenter);
        Assert.Equal("E-1", patched.EnterpriseUser.EmployeeNumber);
        Assert.Contains(ScimSchemas.EnterpriseUser, patched.Schemas);

        // original untouched
        Assert.Equal("Alice", original.Name!.GivenName);
        Assert.Equal("Engineer", original.Title);
        Assert.Equal(2, original.Emails!.Count);
    }

    [Fact]
    public void Replace_NoPath_MergesComplex_ReplacesMultiValued_AndClearsNull()
    {
        var patched = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("replace", valueJson: """
            {
              "name": {"givenName": "Alicia"},
              "title": null,
              "emails": [{"value": "only@example.com", "type": "work"}]
            }
            """));

        Assert.Equal("Alicia", patched.Name!.GivenName);
        Assert.Equal("Adams", patched.Name.FamilyName);
        Assert.Null(patched.Title);
        var email = Assert.Single(patched.Emails!);
        Assert.Equal("only@example.com", email.Value);
    }

    [Fact]
    public void Add_Emails_DeduplicatesAndMaintainsSinglePrimary()
    {
        var patched = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("add", "emails", """
            [
              {"value": "alice@work.example", "type": "work", "primary": true},
              {"value": "alice@new.example", "type": "work", "primary": true}
            ]
            """));

        Assert.Equal(3, patched.Emails!.Count);
        Assert.False(patched.Emails[0].Primary);
        Assert.True(patched.Emails[2].Primary);
        Assert.Equal(1, patched.Emails.Count(e => e.Primary == true));
    }

    [Fact]
    public void Add_ExistingValue_IsNoOp_AndComparerIgnoresMeta()
    {
        var original = User();
        var patched = PatchTestHelpers.Apply(original,
            PatchTestHelpers.Op("add", "emails", """[{"value": "alice@work.example", "type": "home", "primary": false}]"""));

        Assert.True(ScimResourceComparer.ContentEquals(original, patched));
        Assert.Equal("work", patched.Emails![0].Type);
    }

    [Fact]
    public void Replace_Emails_WithTwoPrimary_IsRejected()
    {
        var ex = Assert.Throws<ScimInvalidValueException>(() => PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("replace", "emails", """
            [{"value": "a@x", "primary": true}, {"value": "b@x", "primary": true}]
            """)));
        Assert.DoesNotContain("a@x", ex.Detail);
    }

    [Fact]
    public void ReplaceMultiValued_WithEmptyArray_ClearsAttribute()
    {
        var patched = PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", "emails", "[]"));
        Assert.Null(patched.Emails);
    }

    [Fact]
    public void ValueFilter_ReplaceSubAttribute_ChangesOnlyMatchingItems()
    {
        var patched = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("replace", "emails[type eq \"work\"].value", "\"alice@corp.example\""));

        Assert.Equal("alice@corp.example", patched.Emails![0].Value);
        Assert.Equal("work", patched.Emails[0].Type);
        Assert.Equal("alice@home.example", patched.Emails[1].Value);
    }

    [Fact]
    public void ValueFilter_AddSubAttribute_MatchesFullFilter()
    {
        var patched = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("add", "emails[type eq \"home\" and primary eq false].value", "\"alice@home2.example\""));

        Assert.Equal("alice@home2.example", patched.Emails![1].Value);
        Assert.Equal("alice@work.example", patched.Emails[0].Value);
    }

    [Fact]
    public void ValueFilter_RemoveMatching_AndNoMatchIsNoOp()
    {
        var removed = PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("remove", "emails[type eq \"work\"]"));
        Assert.Single(removed.Emails!);
        Assert.Equal("alice@home.example", removed.Emails![0].Value);

        var noMatch = PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("remove", "emails[type eq \"other\"]"));
        Assert.True(ScimResourceComparer.ContentEquals(User(), noMatch));

        Assert.Throws<ScimInvalidPathException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("remove", "name[type eq \"x\"]")));
    }

    [Fact]
    public void ValueFilter_ReplaceOrAddWithoutMatch_ThrowsNoTarget()
    {
        Assert.Throws<ScimNoTargetException>(() => PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("replace", "emails[type eq \"other\"].value", "\"x@y\"")));
        Assert.Throws<ScimNoTargetException>(() => PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("add", "emails[type eq \"other\"].value", "\"x@y\"")));
        Assert.Throws<ScimNoTargetException>(() => PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("replace", "emails[type eq \"other\"]", """{"value": "x@y", "type": "other"}""")));
    }

    [Fact]
    public void ValueFilter_ReplaceWholeItem_ReplacesMatchedRecord()
    {
        var patched = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("replace", "emails[type eq \"work\"]", """{"value": "new@work.example", "type": "work", "primary": false}"""));

        Assert.Equal(2, patched.Emails!.Count);
        Assert.Equal("new@work.example", patched.Emails[0].Value);
        Assert.Equal("home", patched.Emails[1].Type);
        Assert.DoesNotContain(patched.Emails, e => e.Primary == true);
    }

    [Fact]
    public void MultiValuedSubAttribute_WithoutFilter_AppliesToAllItems()
    {
        var replaced = PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", "emails.type", "\"other\""));
        Assert.All(replaced.Emails!, e => Assert.Equal("other", e.Type));

        var removed = PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("remove", "emails.primary"));
        Assert.All(removed.Emails!, e => Assert.Null(e.Primary));

        var noEmails = User();
        noEmails.Emails = null;
        Assert.Throws<ScimNoTargetException>(() => PatchTestHelpers.Apply(noEmails, PatchTestHelpers.Op("replace", "emails.type", "\"other\"")));
    }

    [Fact]
    public void RemoveWholeMultiValued_ClearsAttribute()
    {
        var patched = PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("remove", "emails"));
        Assert.Null(patched.Emails);
    }

    [Fact]
    public void AddAndReplace_SingleValueAttributes_AndBoolCoercion()
    {
        var patched = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("replace", "active", "\"False\""),
            PatchTestHelpers.Op("add", "title", "\"Architect\""),
            PatchTestHelpers.Op("replace", "nickName", "\"Ali\""));

        Assert.False(patched.Active);
        Assert.Equal("Architect", patched.Title);
        Assert.Equal("Ali", patched.NickName);

        Assert.Throws<ScimInvalidValueException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", "active", "\"maybe\"")));
        Assert.Throws<ScimInvalidValueException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", "userName", "\"   \"")));
    }

    [Fact]
    public void ComplexAttribute_Name_AddReplaceRemove()
    {
        var add = PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("add", "name", """{"middleName": "Jane"}"""));
        Assert.Equal("Jane", add.Name!.MiddleName);
        Assert.Equal("Alice", add.Name.GivenName);

        var replace = PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", "name.givenName", "\"Alicia\""));
        Assert.Equal("Alicia", replace.Name!.GivenName);
        Assert.Equal("Adams", replace.Name.FamilyName);

        var remove = PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("remove", "name.givenName"));
        Assert.Null(remove.Name!.GivenName);
        Assert.Equal("Adams", remove.Name.FamilyName);

        var removeAll = PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("remove", "name"));
        Assert.Null(removeAll.Name);

        Assert.Throws<ScimInvalidPathException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", "name.unknown", "\"x\"")));
    }

    [Fact]
    public void Remove_RequiredOrReadOnly_ThrowsMutability()
    {
        Assert.Throws<ScimMutabilityException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("remove", "userName")));
        Assert.Throws<ScimMutabilityException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", "id", "\"x\"")));
        Assert.Throws<ScimMutabilityException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", "meta.version", "\"x\"")));
        Assert.Throws<ScimMutabilityException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("add", "groups", "[]")));
        Assert.Throws<ScimMutabilityException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", valueJson: """{"schemas": ["x"]}""")));
        Assert.Throws<ScimMutabilityException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", valueJson: """{"id": "x"}""")));
    }

    [Fact]
    public void RemoveWithoutPath_ThrowsNoTarget_AndAddReplaceNeedValue()
    {
        Assert.Throws<ScimNoTargetException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("remove")));
        Assert.Throws<ScimInvalidSyntaxException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("add", "title")));
        Assert.Throws<ScimInvalidSyntaxException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", "title")));
        Assert.Throws<ScimInvalidSyntaxException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("merge", "title", "\"x\"")));
        Assert.Throws<ScimInvalidValueException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", valueJson: "[]")));
        Assert.Throws<ScimInvalidPathException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", "unknownAttribute", "\"x\"")));
        Assert.Throws<ScimInvalidPathException>(() => PatchTestHelpers.Apply(User(), PatchTestHelpers.Op("replace", "urn:example:Thing:attr", "\"x\"")));
    }

    [Fact]
    public void Remove_OptionalMissingAttribute_IsNoOp_AndRemoveComplexSubAttributeClearsEmptyObject()
    {
        var noNick = User();
        noNick.NickName = null;
        var patched = PatchTestHelpers.Apply(noNick, PatchTestHelpers.Op("remove", "nickName"));
        Assert.True(ScimResourceComparer.ContentEquals(noNick, patched));

        var nameSingle = User();
        nameSingle.Name = new ScimName { GivenName = "Only" };
        var removed = PatchTestHelpers.Apply(nameSingle, PatchTestHelpers.Op("remove", "name.givenName"));
        Assert.Null(removed.Name);
    }

    [Fact]
    public void EnterpriseExtension_AddMergeRemoveAndSchemas()
    {
        var merged = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("add", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User", """{"costCenter": "CC-1", "manager": {"value": "m-1"}}"""));
        Assert.Equal("E-1", merged.EnterpriseUser!.EmployeeNumber);
        Assert.Equal("CC-1", merged.EnterpriseUser.CostCenter);
        Assert.Equal("m-1", merged.EnterpriseUser.Manager!.Value);

        var replaced = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("replace", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department", "\"Security\""));
        Assert.Equal("Security", replaced.EnterpriseUser!.Department);
        Assert.Equal("E-1", replaced.EnterpriseUser.EmployeeNumber);

        var clearDept = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("remove", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department"));
        Assert.Null(clearDept.EnterpriseUser!.Department);
        Assert.Equal("E-1", clearDept.EnterpriseUser.EmployeeNumber);

        var cleared = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("remove", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"));
        Assert.Null(cleared.EnterpriseUser);
        Assert.Equal([ScimSchemas.User], cleared.Schemas);

        var manager = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("replace", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager.displayName", "\"Bob\""));
        Assert.Equal("Bob", manager.EnterpriseUser!.Manager!.DisplayName);

        Assert.Throws<ScimInvalidPathException>(() => PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("replace", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:unknown", "\"x\"")));
    }

    [Fact]
    public void Addresses_SupportFiltersSubAttributesAndPrimary()
    {
        var user = User();
        user.Addresses =
        [
            new ScimAddress { Type = "work", StreetAddress = "Old", Primary = true },
            new ScimAddress { Type = "home", StreetAddress = "Home" },
        ];

        var patched = PatchTestHelpers.Apply(user,
            PatchTestHelpers.Op("replace", "addresses[type eq \"work\"].streetAddress", "\"New\""),
            PatchTestHelpers.Op("add", "addresses", """[{"type": "other", "streetAddress": "Other", "primary": true}]"""));

        Assert.Equal("New", patched.Addresses![0].StreetAddress);
        Assert.Equal("work", patched.Addresses[0].Type);
        Assert.False(patched.Addresses[0].Primary);
        Assert.True(patched.Addresses[2].Primary);
        Assert.Equal(1, patched.Addresses.Count(a => a.Primary == true));

        var removed = PatchTestHelpers.Apply(user, PatchTestHelpers.Op("remove", "addresses[type eq \"home\"]"));
        Assert.Single(removed.Addresses!);
        Assert.Throws<ScimInvalidPathException>(() => PatchTestHelpers.Apply(user, PatchTestHelpers.Op("replace", "addresses[type eq \"work\"].unknown", "\"x\"")));
    }

    [Fact]
    public void Remove_MultipleEmails_LastRemovalUnassignsAttribute()
    {
        var patched = PatchTestHelpers.Apply(User(),
            PatchTestHelpers.Op("remove", "emails[type eq \"work\"]"),
            PatchTestHelpers.Op("remove", "emails[type eq \"home\"]"));
        Assert.Null(patched.Emails);
    }

    [Fact]
    public void Operations_AreAppliedAtomically_ErrorLeavesOriginalUntouched()
    {
        var original = User();
        Assert.Throws<ScimNoTargetException>(() => PatchTestHelpers.Apply(original,
            PatchTestHelpers.Op("replace", "title", "\"Changed\""),
            PatchTestHelpers.Op("replace", "emails[type eq \"missing\"].value", "\"x@y\"")));
        Assert.Equal("Engineer", original.Title);
    }
}
