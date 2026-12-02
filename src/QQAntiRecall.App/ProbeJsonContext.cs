using System.Text.Json.Serialization;
using QQAntiRecall.Core;

namespace QQAntiRecall.App;

/// <summary>
/// Supplies trimming-safe metadata for the probe's JSON output.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PatchProbeResult))]
internal sealed partial class ProbeJsonContext : JsonSerializerContext;
