namespace ScimKit;

/// <summary>Base exception for SCIM protocol errors. Maps 1:1 to an RFC 7644 error response.</summary>
public class ScimException : Exception
{
    public ScimException(int status, string? scimType, string detail, Exception? innerException = null)
        : base(detail, innerException)
    {
        Status = status;
        ScimType = scimType;
        Detail = detail;
    }

    public int Status { get; }

    public string? ScimType { get; }

    public string Detail { get; }
}

public sealed class ScimInvalidFilterException : ScimException
{
    public ScimInvalidFilterException(string detail) : base(400, ScimErrorTypes.InvalidFilter, detail) { }
}

public sealed class ScimInvalidSyntaxException : ScimException
{
    public ScimInvalidSyntaxException(string detail) : base(400, ScimErrorTypes.InvalidSyntax, detail) { }
}

public sealed class ScimInvalidPathException : ScimException
{
    public ScimInvalidPathException(string detail) : base(400, ScimErrorTypes.InvalidPath, detail) { }
}

public sealed class ScimInvalidValueException : ScimException
{
    public ScimInvalidValueException(string detail) : base(400, ScimErrorTypes.InvalidValue, detail) { }
}

public sealed class ScimMutabilityException : ScimException
{
    public ScimMutabilityException(string detail) : base(400, ScimErrorTypes.Mutability, detail) { }
}

public sealed class ScimNoTargetException : ScimException
{
    public ScimNoTargetException(string detail) : base(400, ScimErrorTypes.NoTarget, detail) { }
}

public sealed class ScimUniquenessException : ScimException
{
    public ScimUniquenessException(string detail, Exception? innerException = null)
        : base(409, ScimErrorTypes.Uniqueness, detail, innerException) { }
}

public sealed class ScimVersionMismatchException : ScimException
{
    public const string DefaultDetail = "Resource version does not match the supplied ETag.";

    public ScimVersionMismatchException()
        : this(DefaultDetail) { }

    public ScimVersionMismatchException(string detail)
        : base(412, ScimErrorTypes.InvalidVers, detail) { }

    public ScimVersionMismatchException(Exception innerException)
        : base(412, ScimErrorTypes.InvalidVers, DefaultDetail, innerException) { }
}

public sealed class ScimNotFoundException : ScimException
{
    public ScimNotFoundException(string detail = "Resource not found.") : base(404, null, detail) { }
}

public sealed class ScimPayloadTooLargeException : ScimException
{
    public ScimPayloadTooLargeException(string detail = "Request body is too large.") : base(413, null, detail) { }
}

public sealed class ScimUnsupportedMediaTypeException : ScimException
{
    public ScimUnsupportedMediaTypeException(string detail = "Unsupported media type. Use application/scim+json or application/json.")
        : base(415, null, detail) { }
}

public sealed class ScimNotImplementedException : ScimException
{
    public ScimNotImplementedException(string detail) : base(501, null, detail) { }
}
