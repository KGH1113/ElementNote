using UnityEngine;

namespace ElementNoteMod.Settings;

/// <summary>The UMM settings panel. Returns true when the player changed something.</summary>
internal static class SettingsView
{
  private static readonly bool Korean = UnityEngine.Application.systemLanguage == SystemLanguage.Korean;

  public static bool Draw(ElementNoteModSettings settings)
  {
    bool autoOpen = GUILayout.Toggle(
      settings.AutoOpenCloseApp,
      Korean ? " 게임과 함께 ElementNote 열고 닫기" : " Open and close ElementNote with the game"
    );
    if (autoOpen == settings.AutoOpenCloseApp)
      return false;
    settings.AutoOpenCloseApp = autoOpen;
    return true;
  }
}
