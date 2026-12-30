using System.Text;
using Microsoft.EntityFrameworkCore;

namespace ScimKit.EntityFrameworkCore;

internal static class ScimEfHelpers
{
    internal static string BinaryCollation(DbContext context) => context.Database.ProviderName switch
    {
        "Microsoft.EntityFrameworkCore.SqlServer" => "Latin1_General_100_BIN2",
        "Npgsql.EntityFrameworkCore.PostgreSQL" => "C",
        _ => "BINARY",
    };

    public static DateTime ToUtc(DateTimeOffset value) => value.UtcDateTime;

    public static DateTimeOffset ToOffset(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    public static string Normalize(string value) => value.ToLowerInvariant();

    public static string? NormalizeNullable(string? value) => value is null ? null : value.ToLowerInvariant();

    public static ScimUser ReadUser(ScimUserEntity entity)
    {
        var user = ScimJson.DeserializeUser(Encoding.UTF8.GetBytes(entity.DataJson));
        user.Id = entity.Id;
        user.UserName = entity.UserName;
        user.ExternalId = entity.ExternalId;
        user.DisplayName = entity.DisplayName;
        user.Active = entity.Active;
        user.Groups = null;
        user.Password = null;
        if (user.EnterpriseUser is { IsEmpty: true })
        {
            user.EnterpriseUser = null;
        }

        user.Schemas = user.EnterpriseUser is null
            ? [ScimSchemas.User]
            : [ScimSchemas.User, ScimSchemas.EnterpriseUser];
        user.Meta = new ScimMeta
        {
            ResourceType = "User",
            Created = ToOffset(entity.CreatedUtc),
            LastModified = ToOffset(entity.LastModifiedUtc),
            Version = entity.Version,
        };
        return user;
    }

    public static ScimGroup ReadGroup(ScimGroupEntity entity, IReadOnlyList<ScimMemberReference>? members)
    {
        var group = ScimJson.DeserializeGroup(Encoding.UTF8.GetBytes(entity.DataJson));
        group.Id = entity.Id;
        group.DisplayName = entity.DisplayName;
        group.ExternalId = entity.ExternalId;
        group.Members = members is { Count: > 0 } ? members.Select(CloneMember).ToList() : null;
        group.Schemas = [ScimSchemas.Group];
        group.Meta = new ScimMeta
        {
            ResourceType = "Group",
            Created = ToOffset(entity.CreatedUtc),
            LastModified = ToOffset(entity.LastModifiedUtc),
            Version = entity.Version,
        };
        return group;
    }

    public static string SerializeUserData(ScimUser user)
    {
        var copy = ScimJson.DeserializeUser(ScimJson.SerializeUser(user));
        if (copy.EnterpriseUser is { IsEmpty: true })
        {
            copy.EnterpriseUser = null;
        }

        copy.Schemas = copy.EnterpriseUser is null
            ? [ScimSchemas.User]
            : [ScimSchemas.User, ScimSchemas.EnterpriseUser];
        copy.Meta = null;
        copy.Groups = null;
        copy.Password = null;
        return Encoding.UTF8.GetString(ScimJson.SerializeUser(copy));
    }

    public static string SerializeGroupData(ScimGroup group)
    {
        var copy = ScimJson.DeserializeGroup(ScimJson.SerializeGroup(group));
        copy.Meta = null;
        copy.Members = null;
        copy.Schemas = [ScimSchemas.Group];
        return Encoding.UTF8.GetString(ScimJson.SerializeGroup(copy));
    }

    public static ScimMemberReference CloneMember(ScimMemberReference member) => new()
    {
        Value = member.Value,
        Type = member.Type,
        Display = member.Display,
        Ref = member.Ref,
    };

    public static ScimMemberReference ToMember(ScimGroupMemberEntity entity) => new()
    {
        Value = entity.MemberId,
        Type = entity.MemberType,
        Display = entity.Display,
    };

    public static void EnsurePrecondition(ScimVersionPrecondition precondition, string currentVersion)
    {
        if (precondition is not null && !precondition.IsSatisfiedBy(currentVersion))
        {
            throw new ScimVersionMismatchException();
        }
    }

    public static bool IsUniqueViolation(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            var message = current.Message;
            if (message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
                || message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Cannot insert duplicate key", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static int NormalizeStartIndex(int startIndex) => startIndex < 1 ? 1 : startIndex;
}
