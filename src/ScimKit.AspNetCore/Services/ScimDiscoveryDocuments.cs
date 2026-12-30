using System.Text;
using System.Text.Json.Nodes;

namespace ScimKit.AspNetCore;

internal static class ScimDiscoveryDocuments
{
    public static byte[] ServiceProviderConfig(string baseUri, int maxResults)
    {
        var document = new JsonObject
        {
            ["schemas"] = Arr(ScimSchemas.ServiceProviderConfig),
            ["patch"] = new JsonObject { ["supported"] = true },
            ["bulk"] = new JsonObject { ["supported"] = false, ["maxOperations"] = 0, ["maxPayloadSize"] = 0 },
            ["filter"] = new JsonObject { ["supported"] = true, ["maxResults"] = maxResults },
            ["changePassword"] = new JsonObject { ["supported"] = false },
            ["sort"] = new JsonObject { ["supported"] = true },
            ["etag"] = new JsonObject { ["supported"] = true },
            ["authenticationSchemes"] = Arr(new JsonObject
            {
                ["type"] = "oauthbearer",
                ["name"] = "OAuth Bearer Token",
                ["description"] = "Authentication scheme using the OAuth Bearer Token Standard.",
                ["specUri"] = "https://www.rfc-editor.org/info/rfc6750",
                ["primary"] = true,
            }),
            ["meta"] = Meta("ServiceProviderConfig", $"{baseUri}/ServiceProviderConfig"),
        };
        return ToBytes(document);
    }

    public static byte[] ResourceTypes(string baseUri)
    {
        var resources = Arr(ResourceTypeUser(baseUri), ResourceTypeGroup(baseUri));
        return ToBytes(ListEnvelope(resources));
    }

    public static byte[]? ResourceType(string baseUri, string id)
    {
        if (id.Equals("User", StringComparison.OrdinalIgnoreCase))
        {
            return ToBytes(ResourceTypeUser(baseUri));
        }

        if (id.Equals("Group", StringComparison.OrdinalIgnoreCase))
        {
            return ToBytes(ResourceTypeGroup(baseUri));
        }

        return null;
    }

    public static byte[] Schemas(string baseUri)
    {
        var resources = Arr(UserSchema(baseUri), GroupSchema(baseUri), EnterpriseUserSchema(baseUri));
        return ToBytes(ListEnvelope(resources));
    }

    public static byte[]? Schema(string baseUri, string id)
    {
        if (id.Equals(ScimSchemas.User, StringComparison.OrdinalIgnoreCase)) return ToBytes(UserSchema(baseUri));
        if (id.Equals(ScimSchemas.Group, StringComparison.OrdinalIgnoreCase)) return ToBytes(GroupSchema(baseUri));
        if (id.Equals(ScimSchemas.EnterpriseUser, StringComparison.OrdinalIgnoreCase)) return ToBytes(EnterpriseUserSchema(baseUri));
        return null;
    }

    private static JsonObject ResourceTypeUser(string baseUri) => new()
    {
        ["schemas"] = Arr(ScimSchemas.ResourceType),
        ["id"] = "User",
        ["name"] = "User",
        ["endpoint"] = "/Users",
        ["description"] = "User Account",
        ["schema"] = ScimSchemas.User,
        ["schemaExtensions"] = Arr(new JsonObject { ["schema"] = ScimSchemas.EnterpriseUser, ["required"] = false }),
        ["meta"] = Meta("ResourceType", $"{baseUri}/ResourceTypes/User"),
    };

    private static JsonObject ResourceTypeGroup(string baseUri) => new()
    {
        ["schemas"] = Arr(ScimSchemas.ResourceType),
        ["id"] = "Group",
        ["name"] = "Group",
        ["endpoint"] = "/Groups",
        ["description"] = "Group",
        ["schema"] = ScimSchemas.Group,
        ["meta"] = Meta("ResourceType", $"{baseUri}/ResourceTypes/Group"),
    };

    private static JsonObject UserSchema(string baseUri) => new()
    {
        ["schemas"] = Arr(ScimSchemas.Schema),
        ["id"] = ScimSchemas.User,
        ["name"] = "User",
        ["description"] = "User Account",
        ["attributes"] = Arr(
            Attribute("id", "string", "Unique identifier for the User.", mutability: "readOnly", returned: "always", uniqueness: "global", caseExact: true),
            Attribute("externalId", "string", "Identifier for the User as defined by the provisioning client.", caseExact: true),
            Attribute("userName", "string", "Unique identifier for the User.", required: true, uniqueness: "server"),
            Complex("name", "The components of the User's real name.", Arr(
                SubAttribute("formatted", "string", "The full name, including all middle names, titles, and suffixes as appropriate."),
                SubAttribute("familyName", "string", "The family name of the User."),
                SubAttribute("givenName", "string", "The given name of the User."),
                SubAttribute("middleName", "string", "The middle name(s) of the User."),
                SubAttribute("honorificPrefix", "string", "The honorific prefix(es) of the User."),
                SubAttribute("honorificSuffix", "string", "The honorific suffix(es) of the User.")
            )),
            Attribute("displayName", "string", "The name of the User, suitable for display."),
            Attribute("nickName", "string", "The casual way to address the user."),
            Attribute("profileUrl", "reference", "A fully qualified URL to a page representing the User's online profile."),
            Attribute("title", "string", "The user's title."),
            Attribute("userType", "string", "Used to identify the relationship between the organization and the user."),
            Attribute("preferredLanguage", "string", "The User's preferred written or spoken language."),
            Attribute("locale", "string", "The User's default location for performing localization."),
            Attribute("timeZone", "string", "The User's time zone."),
            Attribute("active", "boolean", "A Boolean value indicating the User's administrative status."),
            Attribute("password", "string", "The User's cleartext password.", mutability: "writeOnly", returned: "never"),
            Multi("emails", "Email addresses for the User.", "Email"),
            Multi("phoneNumbers", "Phone numbers for the User.", "PhoneNumber"),
            Multi("ims", "Instant messaging addresses for the User.", "IM"),
            Multi("photos", "URLs of photos of the User.", "Photo", isReference: true),
            ComplexMulti("addresses", "A physical mailing address for the User.", Arr(
                SubAttribute("formatted", "string", "The full mailing address."),
                SubAttribute("streetAddress", "string", "The full street address component."),
                SubAttribute("locality", "string", "The city or locality component."),
                SubAttribute("region", "string", "The state or province component."),
                SubAttribute("postalCode", "string", "The zip code or postal code component."),
                SubAttribute("country", "string", "The country name component.")
            )),
            ComplexMulti("groups", "A list of Groups to which the User belongs.", Arr(
                SubAttribute("value", "string", "The identifier of the Group."),
                SubAttribute("$ref", "reference", "The URI of the Group."),
                SubAttribute("display", "string", "The display name of the Group."),
                SubAttribute("type", "string", "The type of the Group.")
            ), mutability: "readOnly"),
            Multi("entitlements", "A list of entitlements for the User.", "Entitlement"),
            Multi("roles", "A list of roles for the User.", "Role"),
            Multi("x509Certificates", "A list of certificates associated with the User.", "X509Certificate"),
            Complex("meta", "Resource metadata.", Arr(
                SubAttribute("resourceType", "string", "The name of the resource type.", mutability: "readOnly", caseExact: true),
                SubAttribute("created", "dateTime", "The DateTime the resource was added.", mutability: "readOnly"),
                SubAttribute("lastModified", "dateTime", "The most recent DateTime the resource was modified.", mutability: "readOnly"),
                SubAttribute("location", "reference", "The URI of the resource.", mutability: "readOnly"),
                SubAttribute("version", "string", "The version of the resource.", mutability: "readOnly")
            ), mutability: "readOnly")
        ),
        ["meta"] = Meta("Schema", $"{baseUri}/Schemas/{ScimSchemas.User}"),
    };

    private static JsonObject GroupSchema(string baseUri) => new()
    {
        ["schemas"] = Arr(ScimSchemas.Schema),
        ["id"] = ScimSchemas.Group,
        ["name"] = "Group",
        ["description"] = "Group",
        ["attributes"] = Arr(
            Attribute("id", "string", "Unique identifier for the Group.", mutability: "readOnly", returned: "always", uniqueness: "global", caseExact: true),
            Attribute("externalId", "string", "Identifier for the Group as defined by the provisioning client.", caseExact: true),
            Attribute("displayName", "string", "A human-readable name for the Group.", required: true, uniqueness: "server"),
            ComplexMulti("members", "A list of members of the Group.", Arr(
                SubAttribute("value", "string", "The identifier of the member."),
                SubAttribute("$ref", "reference", "The URI of the member."),
                SubAttribute("display", "string", "The display name of the member."),
                SubAttribute("type", "string", "The type of the member (User or Group).")
            )),
            Complex("meta", "Resource metadata.", Arr(
                SubAttribute("resourceType", "string", "The name of the resource type.", mutability: "readOnly", caseExact: true),
                SubAttribute("created", "dateTime", "The DateTime the resource was added.", mutability: "readOnly"),
                SubAttribute("lastModified", "dateTime", "The most recent DateTime the resource was modified.", mutability: "readOnly"),
                SubAttribute("location", "reference", "The URI of the resource.", mutability: "readOnly"),
                SubAttribute("version", "string", "The version of the resource.", mutability: "readOnly")
            ), mutability: "readOnly")
        ),
        ["meta"] = Meta("Schema", $"{baseUri}/Schemas/{ScimSchemas.Group}"),
    };

    private static JsonObject EnterpriseUserSchema(string baseUri) => new()
    {
        ["schemas"] = Arr(ScimSchemas.Schema),
        ["id"] = ScimSchemas.EnterpriseUser,
        ["name"] = "EnterpriseUser",
        ["description"] = "Enterprise User",
        ["attributes"] = Arr(
            Attribute("employeeNumber", "string", "Numeric or alphanumeric identifier assigned to a person."),
            Attribute("costCenter", "string", "Identifies the name of a cost center."),
            Attribute("organization", "string", "Identifies the name of an organization."),
            Attribute("division", "string", "Identifies the name of a division."),
            Attribute("department", "string", "Identifies the name of a department."),
            Complex("manager", "The User's manager.", Arr(
                SubAttribute("value", "string", "The id of the SCIM resource representing the User's manager."),
                SubAttribute("$ref", "reference", "The URI of the SCIM resource representing the User's manager."),
                SubAttribute("displayName", "string", "The displayName of the User's manager.")
            ))
        ),
        ["meta"] = Meta("Schema", $"{baseUri}/Schemas/{ScimSchemas.EnterpriseUser}"),
    };

    private static JsonArray Arr(params JsonNode?[] items)
    {
        var array = new JsonArray();
        var list = (IList<JsonNode?>)array;
        foreach (var item in items)
        {
            list.Add(item);
        }

        return array;
    }

    private static JsonObject ListEnvelope(JsonArray resources) => new()
    {
        ["schemas"] = Arr(ScimSchemas.ListResponse),
        ["totalResults"] = resources.Count,
        ["startIndex"] = 1,
        ["itemsPerPage"] = resources.Count,
        ["Resources"] = resources,
    };

    private static JsonObject Meta(string resourceType, string location) => new()
    {
        ["resourceType"] = resourceType,
        ["location"] = location,
    };

    private static JsonObject Attribute(
        string name,
        string type,
        string description,
        bool multiValued = false,
        bool required = false,
        bool caseExact = false,
        string mutability = "readWrite",
        string returned = "default",
        string uniqueness = "none") => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["type"] = type,
        ["multiValued"] = multiValued,
        ["required"] = required,
        ["caseExact"] = caseExact,
        ["mutability"] = mutability,
        ["returned"] = returned,
        ["uniqueness"] = uniqueness,
    };

    private static JsonObject Complex(string name, string description, JsonArray subAttributes, string mutability = "readWrite") => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["type"] = "complex",
        ["multiValued"] = false,
        ["required"] = false,
        ["caseExact"] = false,
        ["mutability"] = mutability,
        ["returned"] = "default",
        ["uniqueness"] = "none",
        ["subAttributes"] = subAttributes,
    };

    private static JsonObject ComplexMulti(string name, string description, JsonArray subAttributes, string mutability = "readWrite") => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["type"] = "complex",
        ["multiValued"] = true,
        ["required"] = false,
        ["caseExact"] = false,
        ["mutability"] = mutability,
        ["returned"] = "default",
        ["uniqueness"] = "none",
        ["subAttributes"] = subAttributes,
    };

    private static JsonObject Multi(string name, string description, string displayName, bool isReference = false) => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["type"] = "complex",
        ["multiValued"] = true,
        ["required"] = false,
        ["caseExact"] = false,
        ["mutability"] = "readWrite",
        ["returned"] = "default",
        ["uniqueness"] = "none",
        ["subAttributes"] = Arr(
            SubAttribute("value", isReference ? "reference" : "string", $"The {displayName} value."),
            SubAttribute("display", "string", "A human-readable name."),
            SubAttribute("type", "string", "A label indicating the attribute's function."),
            SubAttribute("primary", "boolean", "Whether this value is the preferred one."),
            SubAttribute("$ref", "reference", "The reference URI of a target resource.")),
    };

    private static JsonObject SubAttribute(
        string name,
        string type,
        string description,
        string mutability = "readWrite",
        bool caseExact = false) => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["type"] = type,
        ["multiValued"] = false,
        ["required"] = false,
        ["caseExact"] = caseExact,
        ["mutability"] = mutability,
        ["returned"] = "default",
        ["uniqueness"] = "none",
    };

    private static byte[] ToBytes(JsonNode node) => Encoding.UTF8.GetBytes(node.ToJsonString());
}
