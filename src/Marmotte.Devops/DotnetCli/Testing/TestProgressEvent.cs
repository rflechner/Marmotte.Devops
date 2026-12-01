using System.Text.Json.Serialization;

namespace Marmotte.Devops.DotnetCli.Testing;

// Shared with the isolated MTP reporter. One JSON line per update, in a file owned by one test host.
internal sealed record TestProgressEvent(string Assembly, string Architecture, string Uid, string State,
    string? DisplayName = null, string? Error = null);

[JsonSerializable(typeof(TestProgressEvent))]
internal partial class TestProgressJsonContext : JsonSerializerContext;
