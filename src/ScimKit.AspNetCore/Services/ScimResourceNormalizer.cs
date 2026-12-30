namespace ScimKit.AspNetCore;

internal static class ScimResourceNormalizer
{
    public static ScimUser PrepareUserForWrite(ScimUser input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ValidateContainsSchema(input.Schemas, ScimSchemas.User, "User");
        var user = ScimJson.DeserializeUser(ScimJson.SerializeUser(input));
        user.Id = null;
        user.Meta = null;
        user.Groups = null;
        user.Password = null;
        if (string.IsNullOrWhiteSpace(user.UserName))
        {
            throw new ScimInvalidValueException("Attribute 'userName' is required.");
        }

        ValidateUserLengths(user);
        ValidatePrimaryCounts(user);
        EmptyListsToNull(user);
        if (user.EnterpriseUser is { IsEmpty: true })
        {
            user.EnterpriseUser = null;
        }

        user.Schemas = user.EnterpriseUser is null
            ? [ScimSchemas.User]
            : [ScimSchemas.User, ScimSchemas.EnterpriseUser];
        return user;
    }

    public static ScimGroup PrepareGroupForWrite(ScimGroup input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ValidateContainsSchema(input.Schemas, ScimSchemas.Group, "Group");
        var group = ScimJson.DeserializeGroup(ScimJson.SerializeGroup(input));
        group.Id = null;
        group.Meta = null;
        EnsureGroupDisplayName(group.DisplayName);
        ValidateGroupLengths(group);
        group.Schemas = [ScimSchemas.Group];
        return group;
    }

    public static void EnsureGroupDisplayName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            throw new ScimInvalidValueException("Attribute 'displayName' is required.");
        }
    }

    public const int MaxIndexedStringLength = 256;

    public static void ValidateUserLengths(ScimUser user)
    {
        if (user.UserName.Length > MaxIndexedStringLength)
        {
            throw new ScimInvalidValueException("Attribute 'userName' exceeds the maximum length of 256 characters.");
        }

        if (user.ExternalId?.Length > MaxIndexedStringLength)
        {
            throw new ScimInvalidValueException("Attribute 'externalId' exceeds the maximum length of 256 characters.");
        }

        if (user.DisplayName?.Length > MaxIndexedStringLength)
        {
            throw new ScimInvalidValueException("Attribute 'displayName' exceeds the maximum length of 256 characters.");
        }
    }

    public static void ValidateGroupLengths(ScimGroup group)
    {
        if (group.DisplayName.Length > MaxIndexedStringLength)
        {
            throw new ScimInvalidValueException("Attribute 'displayName' exceeds the maximum length of 256 characters.");
        }

        if (group.ExternalId?.Length > MaxIndexedStringLength)
        {
            throw new ScimInvalidValueException("Attribute 'externalId' exceeds the maximum length of 256 characters.");
        }
    }

    public static void ValidatePatchRequest(ScimPatchRequest patch, int maxOperations)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ValidateContainsSchema(patch.Schemas, ScimSchemas.PatchOp, "PatchOp");
        if (patch.Operations is null || patch.Operations.Count == 0)
        {
            throw new ScimInvalidSyntaxException("PATCH request must contain at least one operation.");
        }

        if (patch.Operations.Count > maxOperations)
        {
            throw new ScimInvalidValueException($"PATCH request exceeds the maximum number of operations ({maxOperations}).");
        }

        foreach (var operation in patch.Operations)
        {
            if (operation is null)
            {
                throw new ScimInvalidSyntaxException("PATCH operations must not be null.");
            }
        }
    }

    public static void ValidatePrimaryCounts(ScimUser user)
    {
        ValidatePrimaryCount(user.Emails);
        ValidatePrimaryCount(user.PhoneNumbers);
        ValidatePrimaryCount(user.Ims);
        ValidatePrimaryCount(user.Photos);
        ValidatePrimaryCount(user.Entitlements);
        ValidatePrimaryCount(user.Roles);
        ValidatePrimaryCount(user.X509Certificates);
        ValidatePrimaryCount(user.Addresses);
    }

    private static void ValidatePrimaryCount<T>(List<T>? values)
        where T : class
    {
        if (values is null)
        {
            return;
        }

        var primaries = 0;
        foreach (var value in values)
        {
            var isPrimary = value switch
            {
                ScimMultiValue multi => multi.Primary == true,
                ScimAddress address => address.Primary == true,
                _ => false,
            };
            if (isPrimary)
            {
                primaries++;
            }
        }

        if (primaries > 1)
        {
            throw new ScimInvalidValueException("Only one value may have 'primary' set to true.");
        }
    }

    private static void ValidateContainsSchema(IReadOnlyList<string>? schemas, string requiredSchema, string resourceName)
    {
        if (schemas is null || !schemas.Any(schema => string.Equals(schema, requiredSchema, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ScimInvalidValueException($"{resourceName} resource must include the '{requiredSchema}' schema.");
        }
    }

    private static void EmptyListsToNull(ScimUser user)
    {
        if (user.Emails is { Count: 0 }) user.Emails = null;
        if (user.PhoneNumbers is { Count: 0 }) user.PhoneNumbers = null;
        if (user.Ims is { Count: 0 }) user.Ims = null;
        if (user.Photos is { Count: 0 }) user.Photos = null;
        if (user.Addresses is { Count: 0 }) user.Addresses = null;
        if (user.Entitlements is { Count: 0 }) user.Entitlements = null;
        if (user.Roles is { Count: 0 }) user.Roles = null;
        if (user.X509Certificates is { Count: 0 }) user.X509Certificates = null;
    }
}
