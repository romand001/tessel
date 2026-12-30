using System.Text.Json.Serialization;

namespace Tessel.Core;

/// <summary>
/// Source-generated System.Text.Json metadata for <see cref="AppSettings"/> and credential maps
/// so startup settings deserialization avoids cold runtime reflection overhead.
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Dictionary<string, string>))]
public sealed partial class AppSettingsJsonContext : JsonSerializerContext
{
}
