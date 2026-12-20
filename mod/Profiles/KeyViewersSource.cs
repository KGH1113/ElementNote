namespace ElementNoteMod.Profiles;

/// <summary>Where the key viewers of the profile coming into use come from.</summary>
internal readonly struct KeyViewersSource
{
  private KeyViewersSource(string path) => Path = path;

  /// <summary>The profile's own file; null to keep the key viewers on screen.</summary>
  public string Path { get; }

  public static KeyViewersSource File(string path) => new(path);

  /// <summary>A profile ElementNote hasn't shown yet starts with what is on screen.</summary>
  public static KeyViewersSource Keep => default;
}
