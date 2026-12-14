using System.Text.Json.Nodes;
using Weekend.PowerCode.Settings;
using Xunit;

namespace Settings.Tests;

public sealed class SettingsTests {
  [Theory]
  [InlineData("  EXAMPLE.Name-01_Ab ", "example_name-01_ab")]
  [InlineData("   ", "host")]
  public void UsesPortableHostNames( string input, string expected ) {
    Assert.Equal(expected, SettingsLoader.NormalizeHostName(input));
    Assert.Equal($"prefs.{SettingsLoader.GetHostName()}.xml", SettingsLoader.GetHostFilePath("prefs.xml"));
  }

  [Theory]
  [InlineData(".yaml")]
  [InlineData(".yml")]
  [InlineData(".json")]
  [InlineData(".xml")]
  public void RoundTripsCommonSettingsAndDiscoversExtension( string extension ) {
    var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
    try {
      var preferred = Path.Combine(directory.FullName, "prefs.yaml");
      Assert.Equal(preferred, SettingsLoader.Resolve(preferred));
      var path = Path.ChangeExtension(preferred, extension);
      var settings = new { Name = "Test & <node>", Server = new { Port = 7031 }, Devices = new[] { "TEST01", "DEV01" }, Empty = Array.Empty<int>() };
      File.WriteAllText(path, SettingsLoader.Serialize(settings, path));
      Assert.Equal(path, SettingsLoader.Resolve(preferred));
      var read = SettingsLoader.Load(path);
      Assert.Equal(settings.Name, read["name"]?.ToString());
      Assert.Equal("7031", read["server"]?["port"]?.ToString());
      Assert.Equal("DEV01", read["devices"]?[1]?.ToString());
      Assert.Empty(Assert.IsType<JsonArray>(read["empty"]));
      File.WriteAllText(Path.ChangeExtension(path, extension == ".xml" ? ".yaml" : ".xml"), "");
      Assert.Throws<InvalidDataException>(() => SettingsLoader.Resolve(preferred));
    } finally {
      directory.Delete(true);
    }
  }

  [Theory]
  [InlineData("one.yaml", "key: a\nkey: b")]
  [InlineData("one.yml", "key: value\n---\nkey: other")]
  [InlineData("one.json", "{\"x\":1,\"x\":2}")]
  [InlineData("one.json", "{} {}")]
  [InlineData("one.xml", "<Settings><x/><x/></Settings>")]
  [InlineData("one.xml", "<!DOCTYPE Settings><Settings/>")]
  [InlineData("one.xml", "<wrong/>")]
  public void RejectsAmbiguousOrInvalidInput( string name, string text ) {
    Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse(text, name));
  }

  [Fact]
  public async Task LeaseSupportsCancellationAndReacquisition() {
    var path = Path.Combine(AppContext.BaseDirectory, "lease.yaml");
    await using (await SettingsFileLease.AcquireAsync(path)) {
      using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SettingsFileLease.AcquireAsync(path, stop.Token));
    }
    await using var next = await SettingsFileLease.AcquireAsync(path);
  }
}
