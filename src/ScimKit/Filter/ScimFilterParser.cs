using System.Globalization;
using System.Text;
using ScimKit.Path;

namespace ScimKit.Filter;

/// <summary>
/// Span-based recursive-descent parser for RFC 7644 §3.4.2.2 filters.
/// No regular expressions, no intermediate token list, hard limits on length, depth, nodes and tokens.
/// </summary>
public static class ScimFilterParser
{
    public static ScimFilterNode Parse(ReadOnlySpan<char> input, ScimFilterLimits? limits = null)
    {
        limits ??= ScimFilterLimits.Default;
        if (input.Length > limits.MaxLength)
        {
            throw Invalid($"Filter exceeds the maximum length of {limits.MaxLength} characters.");
        }

        var parser = new Parser(input, limits);
        parser.SkipWhitespace();
        if (parser.IsEnd)
        {
            throw Invalid("Filter must not be empty.");
        }

        var node = parser.ParseOr();
        parser.SkipWhitespace();
        if (!parser.IsEnd)
        {
            throw Invalid("Unexpected token in filter.");
        }

        return node;
    }

    internal static ScimInvalidFilterException Invalid(string message) => new(message);

    private ref struct Parser
    {
        private readonly ReadOnlySpan<char> _input;
        private readonly ScimFilterLimits _limits;
        private int _position;
        private int _depth;
        private int _nodes;
        private int _tokens;

        public Parser(ReadOnlySpan<char> input, ScimFilterLimits limits)
        {
            _input = input;
            _limits = limits;
        }

        public bool IsEnd => _position >= _input.Length;

        private char Current => _input[_position];

        public void SkipWhitespace()
        {
            while (_position < _input.Length && char.IsWhiteSpace(_input[_position]))
            {
                _position++;
            }
        }

        private void CountToken()
        {
            _tokens++;
            if (_tokens > _limits.MaxTokens)
            {
                throw Invalid($"Filter exceeds the maximum number of tokens ({_limits.MaxTokens}).");
            }
        }

        private void EnterDepth()
        {
            _depth++;
            if (_depth > _limits.MaxDepth)
            {
                throw Invalid($"Filter exceeds the maximum depth of {_limits.MaxDepth}.");
            }
        }

        private T AddNode<T>(T node)
            where T : ScimFilterNode
        {
            _nodes++;
            if (_nodes > _limits.MaxNodes)
            {
                throw Invalid($"Filter exceeds the maximum number of nodes ({_limits.MaxNodes}).");
            }

            return node;
        }

        public ScimFilterNode ParseOr()
        {
            var left = ParseAnd();
            while (TryConsumeKeyword("or"))
            {
                var right = ParseAnd();
                left = AddNode(new ScimLogicalExpression(isAnd: false, left, right));
            }

            return left;
        }

        private ScimFilterNode ParseAnd()
        {
            var left = ParseNot();
            while (TryConsumeKeyword("and"))
            {
                var right = ParseNot();
                left = AddNode(new ScimLogicalExpression(isAnd: true, left, right));
            }

            return left;
        }

        private ScimFilterNode ParseNot()
        {
            SkipWhitespace();
            if (IsKeywordAt(_position, "not") && PeekNextNonWhitespace(_position + 3) == '(')
            {
                _position += 3;
                CountToken();
                SkipWhitespace();
                ConsumeOpenParenthesis();
                var operand = ParseOr();
                ConsumeCloseParenthesis();
                _depth--;
                return AddNode(new ScimNotExpression(operand));
            }

            return ParsePrimary();
        }

        private ScimFilterNode ParsePrimary()
        {
            SkipWhitespace();
            if (IsEnd)
            {
                throw Invalid("Unexpected end of filter.");
            }

            if (Current == '(')
            {
                ConsumeOpenParenthesis();
                var inner = ParseOr();
                ConsumeCloseParenthesis();
                _depth--;
                return inner;
            }

            return ParseAttributeOrValuePath();
        }

        private ScimFilterNode ParseAttributeOrValuePath()
        {
            SkipWhitespace();
            var path = ReadAttributePath();
            SkipWhitespace();

            if (!IsEnd && Current == '[')
            {
                CountToken();
                _position++;
                EnterDepth();
                var inner = ParseOr();
                SkipWhitespace();
                if (IsEnd || Current != ']')
                {
                    throw Invalid("Expected ']' to close value filter.");
                }

                CountToken();
                _position++;
                _depth--;
                return AddNode(new ScimValuePathExpression(path, inner));
            }

            var op = ReadOperator();
            if (op == ScimFilterOperator.Pr)
            {
                return AddNode(new ScimAttributeExpression(path, op, null));
            }

            SkipWhitespace();
            var literal = ReadLiteral();
            return AddNode(new ScimAttributeExpression(path, op, literal));
        }

        private ScimAttributePath ReadAttributePath()
        {
            var start = _position;
            while (!IsEnd && ScimPathSyntax.IsPathChar(Current))
            {
                _position++;
            }

            if (_position == start)
            {
                throw Invalid("Expected an attribute path in filter.");
            }

            var token = _input[start.._position];
            if (!ScimPathSyntax.TryParsePath(token, allowSchemaOnly: false, out var schema, out var attribute, out var subAttribute))
            {
                throw Invalid("Invalid attribute path in filter.");
            }

            CountToken();
            return new ScimAttributePath(schema, attribute!, subAttribute);
        }

        private ScimFilterOperator ReadOperator()
        {
            SkipWhitespace();
            var start = _position;
            while (!IsEnd && char.IsAsciiLetter(Current))
            {
                _position++;
            }

            if (_position == start)
            {
                throw Invalid("Expected a comparison operator in filter.");
            }

            var word = _input[start.._position];
            if (!TryMapOperator(word, out var op))
            {
                throw Invalid("Unknown comparison operator in filter.");
            }

            CountToken();
            return op;
        }

        private static bool TryMapOperator(ReadOnlySpan<char> word, out ScimFilterOperator op)
        {
            op = default;
            if (word.Equals("eq", StringComparison.OrdinalIgnoreCase)) { op = ScimFilterOperator.Eq; return true; }
            if (word.Equals("ne", StringComparison.OrdinalIgnoreCase)) { op = ScimFilterOperator.Ne; return true; }
            if (word.Equals("co", StringComparison.OrdinalIgnoreCase)) { op = ScimFilterOperator.Co; return true; }
            if (word.Equals("sw", StringComparison.OrdinalIgnoreCase)) { op = ScimFilterOperator.Sw; return true; }
            if (word.Equals("ew", StringComparison.OrdinalIgnoreCase)) { op = ScimFilterOperator.Ew; return true; }
            if (word.Equals("gt", StringComparison.OrdinalIgnoreCase)) { op = ScimFilterOperator.Gt; return true; }
            if (word.Equals("ge", StringComparison.OrdinalIgnoreCase)) { op = ScimFilterOperator.Ge; return true; }
            if (word.Equals("lt", StringComparison.OrdinalIgnoreCase)) { op = ScimFilterOperator.Lt; return true; }
            if (word.Equals("le", StringComparison.OrdinalIgnoreCase)) { op = ScimFilterOperator.Le; return true; }
            if (word.Equals("pr", StringComparison.OrdinalIgnoreCase)) { op = ScimFilterOperator.Pr; return true; }
            return false;
        }

        private ScimLiteral ReadLiteral()
        {
            if (IsEnd)
            {
                throw Invalid("Expected a literal value in filter.");
            }

            var c = Current;
            if (c == '"')
            {
                return ReadStringLiteral();
            }

            if (c == '-' || char.IsAsciiDigit(c))
            {
                return ReadNumberLiteral();
            }

            if (char.IsAsciiLetter(c))
            {
                var start = _position;
                while (!IsEnd && char.IsAsciiLetter(Current))
                {
                    _position++;
                }

                var word = _input[start.._position];
                CountToken();
                if (word.Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    return ScimLiteral.FromBoolean(true);
                }

                if (word.Equals("false", StringComparison.OrdinalIgnoreCase))
                {
                    return ScimLiteral.FromBoolean(false);
                }

                if (word.Equals("null", StringComparison.OrdinalIgnoreCase))
                {
                    return ScimLiteral.Null;
                }

                throw Invalid("Invalid literal value in filter.");
            }

            throw Invalid("Invalid literal value in filter.");
        }

        private ScimLiteral ReadStringLiteral()
        {
            CountToken();
            _position++; // opening quote
            var builder = new StringBuilder();
            while (!IsEnd)
            {
                var c = Current;
                _position++;
                if (c == '"')
                {
                    return ScimLiteral.FromString(builder.ToString());
                }

                if (c == '\\')
                {
                    if (IsEnd)
                    {
                        throw Invalid("Unterminated escape sequence in filter string.");
                    }

                    var escape = Current;
                    _position++;
                    switch (escape)
                    {
                        case '"': builder.Append('"'); break;
                        case '\\': builder.Append('\\'); break;
                        case '/': builder.Append('/'); break;
                        case 'b': builder.Append('\b'); break;
                        case 'f': builder.Append('\f'); break;
                        case 'n': builder.Append('\n'); break;
                        case 'r': builder.Append('\r'); break;
                        case 't': builder.Append('\t'); break;
                        case 'u':
                            if (_position + 4 > _input.Length)
                            {
                                throw Invalid("Invalid unicode escape in filter string.");
                            }

                            var code = 0;
                            for (var i = 0; i < 4; i++)
                            {
                                var hex = _input[_position + i];
                                var digit = hex switch
                                {
                                    >= '0' and <= '9' => hex - '0',
                                    >= 'a' and <= 'f' => hex - 'a' + 10,
                                    >= 'A' and <= 'F' => hex - 'A' + 10,
                                    _ => -1,
                                };
                                if (digit < 0)
                                {
                                    throw Invalid("Invalid unicode escape in filter string.");
                                }

                                code = (code << 4) | digit;
                            }

                            _position += 4;
                            builder.Append((char)code);
                            break;
                        default:
                            throw Invalid("Invalid escape sequence in filter string.");
                    }

                    continue;
                }

                if (c < 0x20)
                {
                    throw Invalid("Unescaped control character in filter string.");
                }

                builder.Append(c);
            }

            throw Invalid("Unterminated string literal in filter.");
        }

        private ScimLiteral ReadNumberLiteral()
        {
            var start = _position;
            if (Current == '-')
            {
                _position++;
            }

            if (IsEnd || !char.IsAsciiDigit(Current))
            {
                throw Invalid("Invalid number literal in filter.");
            }

            if (Current == '0')
            {
                _position++;
            }
            else
            {
                while (!IsEnd && char.IsAsciiDigit(Current))
                {
                    _position++;
                }
            }

            if (!IsEnd && Current == '.')
            {
                _position++;
                if (IsEnd || !char.IsAsciiDigit(Current))
                {
                    throw Invalid("Invalid number literal in filter.");
                }

                while (!IsEnd && char.IsAsciiDigit(Current))
                {
                    _position++;
                }
            }

            if (!IsEnd && (Current == 'e' || Current == 'E'))
            {
                _position++;
                if (!IsEnd && (Current == '+' || Current == '-'))
                {
                    _position++;
                }

                if (IsEnd || !char.IsAsciiDigit(Current))
                {
                    throw Invalid("Invalid number literal in filter.");
                }

                while (!IsEnd && char.IsAsciiDigit(Current))
                {
                    _position++;
                }
            }

            var token = _input[start.._position];
            if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            {
                throw Invalid("Number literal in filter is out of range.");
            }

            CountToken();
            return ScimLiteral.FromNumber(value);
        }

        private bool TryConsumeKeyword(string keyword)
        {
            SkipWhitespace();
            var saved = _position;
            if (!IsKeywordAt(_position, keyword))
            {
                _position = saved;
                return false;
            }

            _position += keyword.Length;
            CountToken();
            return true;
        }

        private bool IsKeywordAt(int position, string keyword)
        {
            if (position + keyword.Length > _input.Length)
            {
                return false;
            }

            if (!_input.Slice(position, keyword.Length).Equals(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var after = position + keyword.Length;
            return after >= _input.Length || !ScimPathSyntax.IsPathChar(_input[after]);
        }

        private char PeekNextNonWhitespace(int position)
        {
            while (position < _input.Length && char.IsWhiteSpace(_input[position]))
            {
                position++;
            }

            return position < _input.Length ? _input[position] : '\0';
        }

        private void ConsumeOpenParenthesis()
        {
            SkipWhitespace();
            if (IsEnd || Current != '(')
            {
                throw Invalid("Expected '(' in filter.");
            }

            CountToken();
            _position++;
            EnterDepth();
        }

        private void ConsumeCloseParenthesis()
        {
            SkipWhitespace();
            if (IsEnd || Current != ')')
            {
                throw Invalid("Expected ')' in filter.");
            }

            CountToken();
            _position++;
        }
    }
}
