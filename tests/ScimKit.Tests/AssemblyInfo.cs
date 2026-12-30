using Xunit;

// Telemetry tests attach process-wide ActivitySource/Meter/Logger listeners, so tests run sequentially.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
