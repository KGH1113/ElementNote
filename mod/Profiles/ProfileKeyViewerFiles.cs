using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ElementNoteMod.Profiles;

/// <summary>
/// The key viewers of the Element profiles ElementNote doesn't show, one ElementNote
/// "Save all" file per profile in this mod's Profiles folder, next to its Settings.xml.
/// Key viewers no profile keeps go to Profiles/Backups; ElementNote's "Load all" opens them.
/// </summary>
/// <remarks>
/// Element kept these files itself until ElementNote moved out; a profile's file left
/// there moves here the first time that profile comes into use.
/// </remarks>
internal sealed class ProfileKeyViewerFiles
{
  public const string FolderName = "Profiles";
  private const string BackupFolder = "Backups";
  private const string BackupPrefix = "KeyViewers-";
  private const int BackupsKept = 10;

  private readonly string _directory;
  private readonly string _backups;
  private readonly string _element;

  public ProfileKeyViewerFiles(string modPath)
  {
    string mod = Path.GetFullPath(modPath);
    _directory = Path.Combine(mod, FolderName);
    _backups = Path.Combine(_directory, BackupFolder);
    string mods = Directory.GetParent(mod.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)).FullName;
    _element = Path.Combine(mods, "Element", FolderName);
  }

  public string PathOf(string profileId) => Path.Combine(_directory, FileStem(profileId) + ".json");

  public bool Exists(string profileId) => File.Exists(PathOf(profileId));

  /// <summary>The profile's file to show, moving one Element left behind in first; null when it has none.</summary>
  public string ToLoad(string profileId)
  {
    string path = PathOf(profileId);
    if (File.Exists(path))
      return path;
    string left = Path.Combine(_element, FileStem(profileId) + ".json");
    if (!File.Exists(left))
      return null;
    Directory.CreateDirectory(_directory);
    File.Move(left, path);
    return path;
  }

  public string SavePathOf(string profileId)
  {
    Directory.CreateDirectory(_directory);
    return PathOf(profileId);
  }

  public string NewBackupPath()
  {
    Directory.CreateDirectory(_backups);
    string stamp = BackupPrefix + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
    string path = Path.Combine(_backups, stamp + ".json");
    for (int copy = 2; File.Exists(path); copy++)
      path = Path.Combine(_backups, stamp + "-" + copy + ".json");
    foreach (
      FileInfo old in new DirectoryInfo(_backups)
        .GetFiles(BackupPrefix + "*.json")
        .OrderByDescending(file => file.Name, StringComparer.Ordinal)
        .Skip(BackupsKept - 1)
    )
      old.Delete();
    return path;
  }

  public void Delete(string path)
  {
    if (File.Exists(path))
      File.Delete(path);
  }

  // Profile ids are 32 hex digits; a hand-edited one still names a file in this folder.
  // Element named its files the same way.
  private static string FileStem(string profileId)
  {
    string id = profileId ?? "";
    if (id.Length > 0 && id.Length <= 64 && id.All(c => (c < 128 && char.IsLetterOrDigit(c)) || c == '-' || c == '_'))
      return id;
    using SHA1 hash = SHA1.Create();
    return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-", "").ToLowerInvariant();
  }
}
