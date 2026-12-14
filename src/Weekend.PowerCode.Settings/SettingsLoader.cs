using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Weekend.PowerCode.Settings;

public enum SettingsFormat { Yaml, Json, Xml }

public static class SettingsLoader {
  private static readonly Dictionary<string, SettingsFormat> Formats = new(StringComparer.OrdinalIgnoreCase) {
    [".yaml"] = SettingsFormat.Yaml,
    [".yml"] = SettingsFormat.Yaml,
    [".json"] = SettingsFormat.Json,
    [".xml"] = SettingsFormat.Xml
  };

  public static SettingsFormat FormatFor( string path ) =>
    Formats.TryGetValue(Path.GetExtension(path), out var format) ? format :
      throw new NotSupportedException($"Unsupported settings extension in '{path}'.");

  public static string GetHostName() => NormalizeHostName(Environment.MachineName);

  public static string NormalizeHostName( string name ) {
    if (string.IsNullOrWhiteSpace(name))
      return "host";
    var result = new StringBuilder();
    foreach (char c in name.Trim().ToLowerInvariant())
      result.Append(char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_');
    return result.ToString();
  }

  public static string GetHostFilePath( string path ) =>
    Path.ChangeExtension(path, GetHostName() + Path.GetExtension(path));

  /// <summary>Find an existing document across formats, retaining the preferred path for new files.</summary>
  public static string Resolve( string preferredPath ) {
    FormatFor(preferredPath);
    string? found = null;
    foreach (var extension in Formats.Keys) {
      var candidate = Path.ChangeExtension(preferredPath, extension);
      if (!File.Exists(candidate))
        continue;
      if (found is not null)
        throw new InvalidDataException($"Found both '{found}' and '{candidate}'. Keep one settings file per name.");
      found = candidate;
    }
    return found ?? preferredPath;
  }

  public static JsonObject Load( string path ) => Parse(File.ReadAllText(path), path);

  public static JsonObject Parse( string source, string path ) {
    source = source.TrimStart('\uFEFF');
    try {
      return FormatFor(path) switch {
        SettingsFormat.Yaml => ReadYaml(source),
        SettingsFormat.Json => JsonNode.Parse(source, documentOptions: new JsonDocumentOptions {
          AllowDuplicateProperties = false,
          CommentHandling = JsonCommentHandling.Skip,
          AllowTrailingCommas = true
        }) as JsonObject ?? throw new InvalidDataException("Expected a JSON object."),
        SettingsFormat.Xml => ReadXml(source),
        _ => throw new NotSupportedException()
      };
    } catch (Exception ex) when (ex is JsonException or YamlException or XmlException or InvalidDataException) {
      throw new InvalidDataException($"Invalid settings in '{path}': {ex.Message}", ex);
    }
  }

  private static JsonObject ReadYaml( string source ) {
    var stream = new YamlStream();
    stream.Load(new StringReader(source));
    if (stream.Documents.Count != 1)
      throw new InvalidDataException("Expected one YAML document.");
    // Aliases can revisit a node. Bound the expanded size and recursion.
    int remaining = 100_000;
    JsonNode? ConvertNode( YamlNode node, int depth ) {
      if (--remaining < 0 || depth > 64)
        throw new InvalidDataException("YAML document exceeds the size or nesting limit.");
      if (node is YamlScalarNode scalar)
        return JsonValue.Create(scalar.Value);
      if (node is YamlSequenceNode sequence) {
        var array = new JsonArray();
        foreach (var item in sequence.Children)
          array.Add(ConvertNode(item, depth + 1));
        return array;
      }
      if (node is not YamlMappingNode mapping)
        throw new InvalidDataException("Expected a YAML mapping.");
      var result = new JsonObject();
      foreach (var (key, value) in mapping.Children) {
        if (key is not YamlScalarNode { Value: { } name } || result.ContainsKey(name))
          throw new InvalidDataException("Expected unique scalar keys.");
        result.Add(name, ConvertNode(value, depth + 1));
      }
      return result;
    }
    return ConvertNode(stream.Documents[0].RootNode, 0) as JsonObject
      ?? throw new InvalidDataException("Expected a YAML mapping.");
  }

  private static JsonObject ReadXml( string source ) {
    using var reader = XmlReader.Create(new StringReader(source), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
    var root = XElement.Load(reader);
    if (root.Name != "Settings")
      throw new InvalidDataException("Expected a Settings root element.");
    return (JsonObject)ReadElement(root, 0);
  }

  private static JsonNode ReadElement( XElement element, int depth ) {
    if (depth > 64)
      throw new InvalidDataException("XML document exceeds the nesting limit.");
    var items = element.Elements().ToArray();
    if (depth > 0 && items.Length == 0 && (string?)element.Attribute(XName.Get("kind", "urn:powercode:settings")) != "array")
      return JsonValue.Create(element.Value);
    if (depth > 0 && items.All(child => child.Name == "item"))
      return new JsonArray(items.Select(item => ReadElement(item, depth + 1)).ToArray());
    var obj = new JsonObject();
    foreach (var item in items) {
      var key = item.Name.LocalName;
      if (obj.ContainsKey(key) || item.Name.Namespace != XNamespace.None)
        throw new InvalidDataException($"Duplicate or namespaced element '{key}'.");
      obj.Add(key, ReadElement(item, depth + 1));
    }
    return obj;
  }

  /// <summary>Render a new settings object using camel-case property names.</summary>
  public static string Serialize<T>( T value, string path ) {
    var format = FormatFor(path);
    if (format == SettingsFormat.Yaml)
      return new SerializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull).Build().Serialize(value).ReplaceLineEndings("\n");
    var element = JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web) {
      WriteIndented = true,
      DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    });
    if (element.ValueKind != JsonValueKind.Object)
      throw new InvalidDataException("Expected a settings object.");
    return format == SettingsFormat.Json ? element.GetRawText() : ToElement("Settings", element).ToString().ReplaceLineEndings("\n");
  }

  private static XElement ToElement( string name, JsonElement value ) {
    var result = new XElement(name);
    if (value.ValueKind == JsonValueKind.Object) {
      foreach (var property in value.EnumerateObject())
        result.Add(ToElement(property.Name, property.Value));
    } else if (value.ValueKind == JsonValueKind.Array) {
      if (value.GetArrayLength() == 0)
        result.SetAttributeValue(XName.Get("kind", "urn:powercode:settings"), "array");
      foreach (var child in value.EnumerateArray())
        result.Add(ToElement("item", child));
    } else {
      result.Value = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
    }
    return result;
  }
}
