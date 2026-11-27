using System.Text.Json;
using System.Text.Json.Serialization;
using Grove.Core.Config;

namespace Grove.Core;

/// <summary>Source-generated JSON metadata for grove.json (trim/AOT safe).</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    WriteIndented = true)]
[JsonSerializable(typeof(GroveConfig))]
internal sealed partial class ConfigJsonContext : JsonSerializerContext
{
}
