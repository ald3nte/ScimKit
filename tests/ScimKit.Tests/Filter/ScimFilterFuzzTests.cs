using System.Diagnostics;
using ScimKit;
using ScimKit.Filter;
using Xunit;

namespace ScimKit.Tests.Filter;

public sealed class ScimFilterFuzzTests
{
    private static readonly string[] Seeds =
    [
        "userName eq \"bjensen\"",
        "emails[type eq \"work\" and value ew \"example.com\"]",
        "active eq true and name.familyName co \"O'Malley\"",
        "not (emails[primary eq true] or title pr) and meta.lastModified gt \"2026-01-01T00:00:00Z\"",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager.value eq \"26118915\"",
        "members[value eq \"2819c223\" and not (type eq \"Group\")]",
    ];

    private const string Charset = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 .[]()\"\\:-_$@!='\t\n";

    [Fact]
    public void RandomInput_NeverThrowsAnythingExceptInvalidFilterException()
    {
        var random = new Random(12345);
        var stopwatch = Stopwatch.StartNew();

        for (var i = 0; i < 5000; i++)
        {
            var length = random.Next(0, 80);
            var chars = new char[length];
            for (var j = 0; j < length; j++)
            {
                chars[j] = Charset[random.Next(Charset.Length)];
            }

            TryParse(new string(chars));
        }

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"Fuzzing took {stopwatch.Elapsed}.");
    }

    [Fact]
    public void MutatedValidFilters_NeverThrowUnexpectedExceptions()
    {
        var random = new Random(67890);
        var stopwatch = Stopwatch.StartNew();

        for (var i = 0; i < 5000; i++)
        {
            var text = Seeds[random.Next(Seeds.Length)];
            var mutations = random.Next(1, 5);
            for (var m = 0; m < mutations; m++)
            {
                text = Mutate(text, random);
            }

            TryParse(text);
        }

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"Mutation fuzzing took {stopwatch.Elapsed}.");
    }

    private static string Mutate(string text, Random random)
    {
        var operation = random.Next(4);
        var index = text.Length == 0 ? 0 : random.Next(text.Length);
        return operation switch
        {
            0 when text.Length > 0 => text.Remove(index, 1),
            1 => text.Insert(Math.Min(index, text.Length), Charset[random.Next(Charset.Length)].ToString()),
            2 when text.Length > 0 => text[..index] + Charset[random.Next(Charset.Length)] + text[(index + 1)..],
            _ when text.Length > 0 && text.Length < 200 => text + text[..random.Next(1, text.Length)],
            _ => text,
        };
    }

    private static void TryParse(string text)
    {
        try
        {
            ScimFilterParser.Parse(text);
        }
        catch (ScimInvalidFilterException)
        {
            // Expected for malformed input.
        }
    }
}
