using Xunit;

// SPTarkov.Server.Core.Utils.JsonUtil mutates static JsonSerializerOptions during construction,
// which races if multiple xUnit test collections initialize JsonUtil concurrently.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
