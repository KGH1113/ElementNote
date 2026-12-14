using System;
using ElementNoteMod.App;
using ElementNoteMod.Ipc;
using ElementNoteMod.Settings;
using UnityModManagerNet;

namespace ElementNoteMod;

/// <summary>
/// ElementNoteMod carries ElementNote into the game: it installs the app this mod
/// ships, opens it with the game, and keeps the <c>element-note</c> IPC namespace
/// ElementNote connects to. The in-game viewer joins later (see <c>Viewer/</c>).
/// </summary>
public static class Main
{
  private static UnityModManager.ModEntry _mod;
  private static ElementNoteModSettings _settings;
  private static ElementNoteAppLauncher _launcher;
  private static ElementNoteAppSync _app;
  private static ElementNoteIpcChannel _ipc;

  public static bool Load(UnityModManager.ModEntry mod)
  {
    _mod = mod;
    _settings = UnityModManager.ModSettings.Load<ElementNoteModSettings>(mod);
    _launcher = ElementNoteAppLauncher.Create(mod.Path, Log, LogWarning, LogError);
    mod.OnToggle = Toggle;
    mod.OnGUI = _ =>
    {
      if (SettingsView.Draw(_settings))
        _app?.Apply(_settings.AutoOpenCloseApp);
    };
    mod.OnSaveGUI = entry => _settings.Save(entry);
    mod.OnUnload = entry =>
    {
      Toggle(entry, false);
      return true;
    };
    // UMM doesn't always call OnToggle(true) for a mod that starts enabled.
    Toggle(mod, true);
    return true;
  }

  private static bool Toggle(UnityModManager.ModEntry mod, bool on)
  {
    if (on)
      Enable(mod);
    else
      Disable();
    return true;
  }

  private static void Enable(UnityModManager.ModEntry mod)
  {
    if (_app != null)
      return;
    try
    {
      _ipc = new ElementNoteIpcChannel(mod.Path, mod.Info.Version, Log);
      _ipc.Enable();
    }
    catch (Exception exception)
    {
      // ElementNote still opens; it shows that the game is not connected.
      LogError("Open the element-note IPC namespace", exception);
      _ipc?.Dispose();
      _ipc = null;
    }
    _app = new ElementNoteAppSync(_launcher);
    _app.Apply(_settings.AutoOpenCloseApp);
  }

  // An ElementNote the game opened quits a few seconds after the namespace closes.
  private static void Disable()
  {
    _app = null;
    _ipc?.Dispose();
    _ipc = null;
  }

  internal static void Log(string message) => _mod?.Logger.Log(message);

  internal static void LogWarning(string message) => _mod?.Logger.Warning(message);

  internal static void LogError(string action, Exception exception) =>
    _mod?.Logger.Error(action + " failed: " + exception);
}
