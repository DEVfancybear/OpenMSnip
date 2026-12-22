using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenMSnip.Core;

/// <summary>Everything that is kept as JSON. The code for it is generated at build time, because a native program has no reflection to fall back on.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true, RespectNullableAnnotations = true)]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(List<StoredEntry>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(UpdateResult))]
public sealed partial class CoreJson : JsonSerializerContext;
