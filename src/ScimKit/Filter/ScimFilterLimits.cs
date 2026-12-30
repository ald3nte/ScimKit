namespace ScimKit.Filter;

/// <summary>Hard limits enforced by the span-based filter and PATCH path parsers.</summary>
public sealed class ScimFilterLimits
{
    private readonly int _maxLength = 4096;
    private readonly int _maxDepth = 16;
    private readonly int _maxNodes = 128;
    private readonly int _maxTokens = 512;

    public static ScimFilterLimits Default { get; } = new();

    public int MaxLength
    {
        get => _maxLength;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxLength = value;
        }
    }

    public int MaxDepth
    {
        get => _maxDepth;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxDepth = value;
        }
    }

    public int MaxNodes
    {
        get => _maxNodes;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxNodes = value;
        }
    }

    public int MaxTokens
    {
        get => _maxTokens;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxTokens = value;
        }
    }
}
