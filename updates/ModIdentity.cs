namespace Element.Updates;

/// <summary>
/// ElementNoteMod, to the launcher and updater it shares with Element
/// (Element.Launcher and Element.Updater in Element's repository).
/// </summary>
internal static class ModIdentity
{
  /// <summary>Its UMM id, which also names its folder, its assemblies and its release packages.</summary>
  public const string Id = "ElementNoteMod";

  /// <summary>What starts a version once the launcher has picked it.</summary>
  public const string EntryMethod = "ElementNoteMod.Main.Load";

  /// <summary>ElementNote's GitHub releases.</summary>
  public const string Releases = "https://github.com/KGH1113/ElementNote/releases/";

  /// <summary>The manifest its latest release carries; Element's install window reads the same one.</summary>
  public const string Manifest = "ElementNoteMod.update.json";

  /// <summary>Files 1.0.0 kept at the mod root, besides its assembly.</summary>
  public static readonly string[] OldFiles = { "ElementNoteMod.pdb" };

  /// <summary>Folders 1.0.0 kept there. The players' own Profiles stays.</summary>
  public static readonly string[] OldFolders = { "native", "ElementNote" };
}
