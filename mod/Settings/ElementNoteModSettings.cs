using UnityModManagerNet;

namespace ElementNoteMod.Settings;

/// <summary>Saved by UMM as Settings.xml in the mod folder.</summary>
public sealed class ElementNoteModSettings : UnityModManager.ModSettings
{
  /// <summary>Opens ElementNote with the game; an app opened this way quits once the game is gone.</summary>
  public bool AutoOpenCloseApp = true;

  public override void Save(UnityModManager.ModEntry modEntry) => Save(this, modEntry);
}
