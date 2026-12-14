# Weekend.PowerCode

Small, reusable .NET 10 libraries. The first library,
`Weekend.PowerCode.Settings`, handles file discovery, host naming, settings
documents and local file leases. Applications own their settings schema,
default values, storage locations and edit policy.

### Using the library

Reference [the project](src/Weekend.PowerCode.Settings/Weekend.PowerCode.Settings.csproj)
from a pinned checkout. YamlDotNet is the only additional runtime package.
JSON and XML use the .NET runtime.

```csharp
using Weekend.PowerCode.Settings;

var preferred = SettingsLoader.GetHostFilePath("prefs.yaml");
var path = SettingsLoader.Resolve(preferred);
await using var lease = await SettingsFileLease.AcquireAsync(path);
if (!File.Exists(path))
  File.WriteAllText(path, SettingsLoader.Serialize(new { Port = 7031 }, path));
var settings = SettingsLoader.Load(path);
Console.WriteLine(settings["port"]?.ToString());
```

- Host filenames use a lowercase label with punctuation other than underscores
  and hyphens replaced by underscores.
- Use lowercase extensions. Resolve accepts one matching `.yaml`, `.yml`,
  `.json` or `.xml` per stem. It returns the preferred filename when none
  exists and rejects competing files. Resolve once before each operation.
- Load and Parse return a case-sensitive `JsonObject`. YAML and XML scalar
  text stays textual. JSON retains native types. Validate the fields your
  application consumes. Use one YAML mapping or JSON object per document.
  JSON comments and trailing commas are accepted.
- For XML use a `Settings` root, child elements for fields and `item` elements
  for list entries. Empty arrays use a `kind="array"` attribute in the
  `urn:powercode:settings` namespace. DTDs are rejected.
- Serialize creates a new camel-case document from a plain settings object.
  Use simple properties, sequences and nested objects with XML-safe names.
  Serialization does not retain comments or formatting from source text.
- File leases coordinate cooperating processes under one local user. External
  editors and remote writers require separate conflict handling.

### Development

Use .NET 10 and DoTask. Compiler and test output follows the user's MSBuild
policy. The host build delivers the library and dependencies in
`artifacts/releases/<os>-<arch>/`. Rebuilding overwrites current distribution
files and leaves unrelated files untouched.

```sh
dotask build
dotask check-format
dotask test --filter 'FullyQualifiedName~SettingsTests' --timeout-seconds 90
git diff --check
```

Use `dotask format` to format sources and `dotask test` for all tests.
