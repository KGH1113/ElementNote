using System;
using System.IO;
using Element.Updates;

namespace ElementNoteMod.Ipc;

/// <summary>
/// ADOFAI-IPC finds runtimes at Mods/&lt;mod&gt;/ipc/manifest.json, so the bundle
/// this version ships is copied from its version folder to the mod root.
/// </summary>
internal static class BundledIpcFiles
{
  private static readonly string[] Files =
  {
    "AdofaiIpc.Contracts.dll",
    "AdofaiIpc.Loader.dll",
    "ipc/AdofaiIpc.Runtime.dll",
    "ipc/manifest.json",
  };

  public static void PublishToModRoot(string versionFolder, string modRoot, Action<string> warn)
  {
    if (string.Equals(Full(versionFolder), Full(modRoot), StringComparison.OrdinalIgnoreCase))
      return;
    foreach (string file in Files)
    {
      string source = Path.Combine(versionFolder, file);
      if (!File.Exists(source))
        continue;
      try
      {
        // An unchanged file is left alone.
        AtomicFile.Copy(source, Path.Combine(modRoot, file));
      }
      catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
      {
        // Another mod may already run the IPC runtime from this folder; it
        // stays loaded until the game closes, and the next start copies it.
        warn("The ADOFAI-IPC files in the mod folder are in use; the next start updates them. " + exception.Message);
      }
    }
  }

  private static string Full(string path) =>
    Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
