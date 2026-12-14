using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Weekend.PowerCode.Settings;

public static class SettingsFileLease {
  /// <summary>Hold an exclusive handle while checking and replacing a settings file.</summary>
  public static async Task<IAsyncDisposable> AcquireAsync( string path, CancellationToken cancellation = default ) {
    var absolute = Path.GetFullPath(path);
    if (OperatingSystem.IsWindows())
      absolute = absolute.ToUpperInvariant();
    var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(absolute)));
    var parent = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
      Environment.SpecialFolderOption.DoNotVerify);
    if (!Path.IsPathFullyQualified(parent))
      throw new IOException("A local application data directory is required for settings leases.");
    var directory = Directory.CreateDirectory(Path.Combine(parent, "Weekend.PowerCode", "locks"));
    var file = Path.Combine(directory.FullName, key + ".lock");
    var elapsed = Stopwatch.StartNew();
    while (true) {
      cancellation.ThrowIfCancellationRequested();
      try {
        // Let the runtime delete the handle-owned file. A separate delete can race the next writer.
        return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
      } catch (IOException ex) {
        if (elapsed.Elapsed >= TimeSpan.FromSeconds(5))
          throw new TimeoutException($"Could not acquire settings lease for '{path}'.", ex);
        await Task.Delay(40, cancellation);
      }
    }
  }
}
