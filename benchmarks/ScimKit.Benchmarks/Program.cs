using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using ScimKit;
using ScimKit.Filter;
using ScimKit.Patch;

BenchmarkSwitcher.FromAssembly(typeof(ScimKit.Benchmarks.FilterParserBenchmarks).Assembly).Run(args);

namespace ScimKit.Benchmarks
{
    [MemoryDiagnoser]
    public class FilterParserBenchmarks
    {
        private const string Simple = "userName eq \"bjensen@example.com\"";
        private const string Enterprise = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager.value eq \"26118915-6090-4e1b-8a7f-1f2a3b4c5d6e\" and active eq true";
        private const string ValuePath = "emails[type eq \"work\" and value ew \"@example.com\"] and (title co \"Engineer\" or roles[value eq \"admin\"])";

        [Benchmark(Baseline = true)]
        public ScimFilterNode ParseSimple() => ScimFilterParser.Parse(Simple);

        [Benchmark]
        public ScimFilterNode ParseEnterprise() => ScimFilterParser.Parse(Enterprise);

        [Benchmark]
        public ScimFilterNode ParseValuePath() => ScimFilterParser.Parse(ValuePath);

        [Benchmark]
        public bool EvaluateValuePath()
        {
            var filter = ScimFilterParser.Parse(ValuePath);
            var bag = ScimAttributeBag.FromUser(new ScimUser
            {
                UserName = "bjensen@example.com",
                Title = "Staff Engineer",
                Emails = [new ScimMultiValue { Value = "bjensen@example.com", Type = "work", Primary = true }],
                Roles = [new ScimMultiValue { Value = "admin", Type = "work" }],
            });
            return ScimFilterEvaluator.Matches(filter, bag);
        }
    }

    [MemoryDiagnoser]
    public class PatchEngineBenchmarks
    {
        private static readonly ScimUser User = new()
        {
            Id = "u-1",
            UserName = "alice@example.com",
            DisplayName = "Alice",
            Name = new ScimName { GivenName = "Alice", FamilyName = "Adams" },
            Emails =
            [
                new ScimMultiValue { Value = "alice@work.example", Type = "work", Primary = true },
                new ScimMultiValue { Value = "alice@home.example", Type = "home" },
            ],
        };

        private static readonly ScimPatchOperation[] Operations =
        [
            new() { Op = "replace", Path = "active", Value = System.Text.Json.JsonDocument.Parse("false").RootElement.Clone() },
            new() { Op = "replace", Path = "name.givenName", Value = System.Text.Json.JsonDocument.Parse("\"Alicia\"").RootElement.Clone() },
            new() { Op = "add", Path = "emails", Value = System.Text.Json.JsonDocument.Parse("[{\"value\":\"new@example.com\",\"type\":\"other\"}]").RootElement.Clone() },
        ];

        [Benchmark]
        public ScimUser ApplyThreePatchOperations() => ScimPatchEngine.Apply(User, Operations);
    }
}
