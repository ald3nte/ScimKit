using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using ScimKit.Filter;

namespace ScimKit.EntityFrameworkCore;

/// <summary>Translates the documented subset of SCIM filters into EF Core LINQ predicate expressions.</summary>
public static class ScimEfFilterTranslator
{
    public static Expression<Func<ScimUserEntity, bool>> TranslateUser(ScimFilterNode filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return new Builder<ScimUserEntity>(CreateUserAttributes<ScimUserEntity>()).Build(filter);
    }

    public static Expression<Func<ScimGroupEntity, bool>> TranslateGroup(ScimFilterNode filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return new Builder<ScimGroupEntity>(CreateGroupAttributes<ScimGroupEntity>()).Build(filter);
    }

    private static Dictionary<string, AttributeDefinition<T>> CreateUserAttributes<T>()
    {
        return new Dictionary<string, AttributeDefinition<T>>(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = new(AttributeKind.ExactString, static p => Expression.Property(p, nameof(ScimUserEntity.Id))),
            ["externalid"] = new(AttributeKind.NormalizedNullableString, static p => Expression.Property(p, nameof(ScimUserEntity.ExternalIdNormalized))),
            ["username"] = new(AttributeKind.NormalizedString, static p => Expression.Property(p, nameof(ScimUserEntity.UserNameNormalized))),
            ["displayname"] = new(AttributeKind.NormalizedNullableString, static p => Expression.Property(p, nameof(ScimUserEntity.DisplayNameNormalized))),
            ["active"] = new(AttributeKind.Boolean, static p => Expression.Property(p, nameof(ScimUserEntity.Active))),
            ["meta.created"] = new(AttributeKind.DateTime, static p => Expression.Property(p, nameof(ScimUserEntity.CreatedUtc))),
            ["meta.lastmodified"] = new(AttributeKind.DateTime, static p => Expression.Property(p, nameof(ScimUserEntity.LastModifiedUtc))),
        };
    }

    private static Dictionary<string, AttributeDefinition<T>> CreateGroupAttributes<T>()
    {
        return new Dictionary<string, AttributeDefinition<T>>(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = new(AttributeKind.ExactString, static p => Expression.Property(p, nameof(ScimGroupEntity.Id))),
            ["externalid"] = new(AttributeKind.NormalizedNullableString, static p => Expression.Property(p, nameof(ScimGroupEntity.ExternalIdNormalized))),
            ["displayname"] = new(AttributeKind.NormalizedString, static p => Expression.Property(p, nameof(ScimGroupEntity.DisplayNameNormalized))),
            ["meta.created"] = new(AttributeKind.DateTime, static p => Expression.Property(p, nameof(ScimGroupEntity.CreatedUtc))),
            ["meta.lastmodified"] = new(AttributeKind.DateTime, static p => Expression.Property(p, nameof(ScimGroupEntity.LastModifiedUtc))),
        };
    }

    private enum AttributeKind
    {
        ExactString,
        NormalizedString,
        NormalizedNullableString,
        Boolean,
        DateTime,
    }

    private sealed record AttributeDefinition<T>(AttributeKind Kind, Func<Expression, Expression> Select);

    private sealed class Builder<T>
    {
        private static readonly PropertyInfo EfFunctionsProperty = typeof(EF).GetProperty(nameof(EF.Functions))
            ?? throw new InvalidOperationException("EF.Functions not found.");
        private static readonly MethodInfo LikeMethod = typeof(DbFunctionsExtensions).GetMethod(
            nameof(DbFunctionsExtensions.Like),
            [typeof(DbFunctions), typeof(string), typeof(string), typeof(string)])
            ?? throw new InvalidOperationException("DbFunctionsExtensions.Like not found.");

        private readonly Dictionary<string, AttributeDefinition<T>> _attributes;
        private readonly ParameterExpression _parameter = Expression.Parameter(typeof(T), "entity");

        public Builder(Dictionary<string, AttributeDefinition<T>> attributes)
        {
            _attributes = attributes;
        }

        public Expression<Func<T, bool>> Build(ScimFilterNode filter) =>
            Expression.Lambda<Func<T, bool>>(Translate(filter), _parameter);

        private Expression Translate(ScimFilterNode node) => node switch
        {
            ScimLogicalExpression logical => logical.IsAnd
                ? Expression.AndAlso(Translate(logical.Left), Translate(logical.Right))
                : Expression.OrElse(Translate(logical.Left), Translate(logical.Right)),
            ScimNotExpression not => Expression.Not(Translate(not.Operand)),
            ScimAttributeExpression attribute => TranslateAttribute(attribute),
            ScimValuePathExpression valuePath => throw Unsupported(valuePath.Path),
            _ => throw new ScimInvalidFilterException("Unsupported filter expression."),
        };

        private Expression TranslateAttribute(ScimAttributeExpression expression)
        {
            var definition = Resolve(expression.Path);
            if (expression.Operator == ScimFilterOperator.Pr)
            {
                return Present(definition);
            }

            var literal = expression.Literal ?? throw new ScimInvalidFilterException("Comparison operator requires a literal value.");
            if (literal.Kind == ScimLiteralKind.Null)
            {
                return expression.Operator switch
                {
                    ScimFilterOperator.Eq => Expression.Not(Present(definition)),
                    ScimFilterOperator.Ne => Present(definition),
                    _ => throw UnsupportedOperator(expression.Path),
                };
            }

            return definition.Kind switch
            {
                AttributeKind.Boolean => TranslateBoolean(definition, expression.Operator, literal, expression.Path),
                AttributeKind.DateTime => TranslateDateTime(definition, expression.Operator, literal, expression.Path),
                AttributeKind.ExactString => TranslateExactString(definition, expression.Operator, literal, expression.Path),
                AttributeKind.NormalizedString => TranslateString(definition, expression.Operator, literal, expression.Path, nullable: false),
                AttributeKind.NormalizedNullableString => TranslateString(definition, expression.Operator, literal, expression.Path, nullable: true),
                _ => throw Unsupported(expression.Path),
            };
        }

        private AttributeDefinition<T> Resolve(ScimAttributePath path)
        {
            string? schema = path.SchemaUri;
            if (schema is not null)
            {
                var core = typeof(T) == typeof(ScimUserEntity) ? ScimSchemas.User : ScimSchemas.Group;
                if (!schema.Equals(core, StringComparison.OrdinalIgnoreCase))
                {
                    throw Unsupported(path);
                }
            }

            var key = path.Attribute.ToLowerInvariant();
            if (path.SubAttribute is not null)
            {
                key += "." + path.SubAttribute.ToLowerInvariant();
            }

            return _attributes.TryGetValue(key, out var definition) ? definition : throw Unsupported(path);
        }

        private Expression Present(AttributeDefinition<T> definition)
        {
            var value = definition.Select(_parameter);
            return definition.Kind switch
            {
                AttributeKind.Boolean or AttributeKind.DateTime => Expression.Constant(true),
                AttributeKind.ExactString or AttributeKind.NormalizedString => Expression.Constant(true),
                AttributeKind.NormalizedNullableString => Expression.AndAlso(
                    Expression.NotEqual(value, Expression.Constant(null, typeof(string))),
                    Expression.NotEqual(value, Expression.Constant(string.Empty))),
                _ => throw new ScimInvalidFilterException("Unsupported attribute type in filter."),
            };
        }

        private Expression TranslateBoolean(AttributeDefinition<T> definition, ScimFilterOperator op, ScimLiteral literal, ScimAttributePath path)
        {
            if (literal.Kind != ScimLiteralKind.Boolean)
            {
                throw new ScimInvalidFilterException("Boolean attributes can only be compared to true or false.");
            }

            var member = definition.Select(_parameter);
            var value = Expression.Constant(literal.BooleanValue);
            return op switch
            {
                ScimFilterOperator.Eq => Expression.Equal(member, value),
                ScimFilterOperator.Ne => Expression.NotEqual(member, value),
                _ => throw UnsupportedOperator(path),
            };
        }

        private Expression TranslateDateTime(AttributeDefinition<T> definition, ScimFilterOperator op, ScimLiteral literal, ScimAttributePath path)
        {
            if (op is ScimFilterOperator.Co or ScimFilterOperator.Sw or ScimFilterOperator.Ew)
            {
                throw UnsupportedOperator(path);
            }

            if (literal.Kind != ScimLiteralKind.String || !ScimDate.TryParse(literal.StringValue, out var parsed))
            {
                throw new ScimInvalidFilterException("Date attributes require an ISO-8601 dateTime string literal.");
            }

            var member = definition.Select(_parameter);
            var value = Expression.Constant(parsed.UtcDateTime);
            return op switch
            {
                ScimFilterOperator.Eq => Expression.Equal(member, value),
                ScimFilterOperator.Ne => Expression.NotEqual(member, value),
                ScimFilterOperator.Gt => Expression.GreaterThan(member, value),
                ScimFilterOperator.Ge => Expression.GreaterThanOrEqual(member, value),
                ScimFilterOperator.Lt => Expression.LessThan(member, value),
                ScimFilterOperator.Le => Expression.LessThanOrEqual(member, value),
                _ => throw UnsupportedOperator(path),
            };
        }

        private Expression TranslateExactString(AttributeDefinition<T> definition, ScimFilterOperator op, ScimLiteral literal, ScimAttributePath path)
        {
            if (literal.Kind != ScimLiteralKind.String)
            {
                throw new ScimInvalidFilterException("String attributes require a string literal.");
            }

            var member = definition.Select(_parameter);
            var value = Expression.Constant(literal.StringValue ?? string.Empty);
            return op switch
            {
                ScimFilterOperator.Eq => Expression.Equal(member, value),
                ScimFilterOperator.Ne => Expression.NotEqual(member, value),
                _ => throw UnsupportedOperator(path),
            };
        }

        private Expression TranslateString(AttributeDefinition<T> definition, ScimFilterOperator op, ScimLiteral literal, ScimAttributePath path, bool nullable)
        {
            if (literal.Kind != ScimLiteralKind.String)
            {
                throw new ScimInvalidFilterException("String attributes require a string literal.");
            }

            // Columns mapped here are pre-normalized with .NET ToLowerInvariant (Unicode-aware), not SQL LOWER().
            var member = definition.Select(_parameter);
            var loweredLiteral = (literal.StringValue ?? string.Empty).ToLowerInvariant();
            var literalExpression = Expression.Constant(loweredLiteral);

            switch (op)
            {
                case ScimFilterOperator.Eq:
                    // Nullable columns: include presence so SQL three-valued logic matches C#/in-memory semantics under NOT.
                    return WithPresence(nullable, definition, Expression.Equal(member, literalExpression));
                case ScimFilterOperator.Ne:
                    return WithPresence(nullable, definition, Expression.NotEqual(member, literalExpression));
                case ScimFilterOperator.Co:
                    return WithPresence(nullable, definition, BuildLike(member, "%" + EscapeLike(loweredLiteral) + "%"));
                case ScimFilterOperator.Sw:
                    return WithPresence(nullable, definition, BuildLike(member, EscapeLike(loweredLiteral) + "%"));
                case ScimFilterOperator.Ew:
                    return WithPresence(nullable, definition, BuildLike(member, "%" + EscapeLike(loweredLiteral)));
                default:
                    throw UnsupportedOperator(path);
            }
        }

        private Expression WithPresence(bool nullable, AttributeDefinition<T> definition, Expression comparison) =>
            nullable ? Expression.AndAlso(Present(definition), comparison) : comparison;

        private static Expression BuildLike(Expression column, string pattern)
        {
            return Expression.Call(
                null,
                LikeMethod,
                Expression.Property(null, EfFunctionsProperty),
                column,
                Expression.Constant(pattern),
                Expression.Constant("\\"));
        }

        private static string EscapeLike(string value) =>
            value.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal);

        private static ScimInvalidFilterException Unsupported(ScimAttributePath path) =>
            new($"Filtering by '{path}' is not supported by the EF Core store.");

        private ScimInvalidFilterException UnsupportedOperator(ScimAttributePath path) =>
            new($"Operator is not supported for attribute '{path}' by the EF Core store.");
    }
}
