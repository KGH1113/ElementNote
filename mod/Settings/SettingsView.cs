using ElementNoteMod.Updates;
using UnityEngine;

namespace ElementNoteMod.Settings;

/// <summary>The UMM settings panel.</summary>
internal static class SettingsView
{
  private static readonly bool Korean = UnityEngine.Application.systemLanguage == SystemLanguage.Korean;

  /// <summary>Draws the panel and saves the update switch itself. True when the player changed <paramref name="settings"/>.</summary>
  /// <param name="waitsForElement">Element is too old, so the mod stays off.</param>
  public static bool Draw(ElementNoteModSettings settings, ModUpdates updates, bool waitsForElement)
  {
    if (waitsForElement)
      GUILayout.Label(Korean ? "Element를 업데이트하면 켜져요." : "Update Element to turn this on.");
    bool autoOpen = GUILayout.Toggle(
      settings.AutoOpenCloseApp,
      Korean ? " 게임과 함께 ElementNote 열고 닫기" : " Open and close ElementNote with the game"
    );
    updates.Automatic = GUILayout.Toggle(updates.Automatic, Korean ? " 자동 업데이트" : " Automatic updates");
    GUILayout.Label(UpdateStatusText.For(updates.Report, updates.Automatic, Korean));
    if (autoOpen == settings.AutoOpenCloseApp)
      return false;
    settings.AutoOpenCloseApp = autoOpen;
    return true;
  }
}
