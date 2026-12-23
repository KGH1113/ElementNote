using System;
using System.IO;
using ElementNoteMod.App;
using ElementNoteMod.Ipc;
using ElementNoteMod.Limiter;
using ElementNoteMod.Profiles;
using ElementNoteMod.Replay;
using ElementNoteMod.Settings;
using ElementNoteMod.Updates;
using ElementNoteMod.Viewer;
using UnityModManagerNet;

namespace ElementNoteMod;

/// <summary>
/// ElementNoteMod carries ElementNote into the game: it installs the app this mod
/// ships, opens it with the game, and keeps the <c>element-note</c> IPC namespace
/// ElementNote connects to. Element places the in-game viewers; TUFReplay's
/// renders get them from this mod directly, and each Element profile keeps its
/// own key viewers through it.
/// </summary>
public static class Main
{
  private static UnityModManager.ModEntry _mod;

  // This version's folder (Runtime/versions/<v>): its web layer, the ElementNote
  // it ships and the IPC bundle. What belongs to the player stays at the mod root.
  private static string _versionFolder;
  private static ElementNoteModSettings _settings;
  private static ModUpdates _updates;
  private static ElementNoteAppLauncher _launcher;
  private static ElementNoteAppSync _app;
  private static ElementNoteIpcChannel _ipc;
  private static KeyLimiterRuntime _limiter;
  private static ReplayRuntime _replay;
  private static ProfileKeyViewers _profiles;
  private static bool _waitsForElement;
  internal static ViewerRuntime Viewers { get; private set; }

  public static bool Load(UnityModManager.ModEntry mod)
  {
    _mod = mod;
    ModEntryAssembly.Use(mod, typeof(Main).Assembly, LogWarning);
    // UMM loads a mod that has no launcher from its root.
    string location = typeof(Main).Assembly.Location;
    _versionFolder = string.IsNullOrEmpty(location) ? mod.Path : Path.GetDirectoryName(location);
    _settings = UnityModManager.ModSettings.Load<ElementNoteModSettings>(mod);
    _updates = new ModUpdates(mod.Path, LogError);
    _launcher = ElementNoteAppLauncher.Create(_versionFolder, Log, LogWarning, LogError);
    mod.OnToggle = Toggle;
    mod.OnUpdate = (_, _) =>
    {
      _limiter?.Tick();
      Viewers?.Tick();
      _replay?.Tick();
      _profiles?.Tick();
    };
    mod.OnGUI = _ =>
    {
      if (SettingsView.Draw(_settings, _updates, _waitsForElement))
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
    _waitsForElement = OldElement.IsRunning();
    if (_waitsForElement)
    {
      LogWarning("This Element is older than ElementNoteMod needs. ElementNoteMod stays off until Element is updated.");
      return;
    }
    try
    {
      BundledIpcFiles.PublishToModRoot(_versionFolder, mod.Path, LogWarning);
      Viewers = new ViewerRuntime(_versionFolder, _launcher.OpenIfClosed, LogError, LogWarning);
      _limiter = new KeyLimiterRuntime(LogError);
      _replay = new ReplayRuntime(Viewers, Log, LogWarning);
      UnityModManager.ModEntry element = UnityModManager.FindMod("Element");
      _profiles = new ProfileKeyViewers(mod.Path, () => element?.Active == true, LogError, LogWarning);
      _ipc = new ElementNoteIpcChannel(
        mod.Path,
        mod.Info.Version,
        Log,
        Viewers.Endpoint,
        _limiter.Endpoint,
        _replay.Renders,
        _replay.Counters,
        _profiles.Endpoint
      );
      _ipc.Enable();
    }
    catch (Exception exception)
    {
      // ElementNote still opens; it shows that the game is not connected.
      LogError("Open the element-note IPC namespace", exception);
      _ipc?.Dispose();
      _ipc = null;
      _profiles?.Dispose();
      _profiles = null;
      _replay?.Dispose();
      _replay = null;
      _limiter?.Dispose();
      _limiter = null;
    }
    _app = new ElementNoteAppSync(_launcher);
    _app.Apply(_settings.AutoOpenCloseApp);
  }

  // An ElementNote the game opened quits a few seconds after the namespace closes.
  private static void Disable()
  {
    _app = null;
    _profiles?.Dispose();
    _profiles = null;
    _replay?.Dispose();
    _replay = null;
    Viewers?.Dispose();
    Viewers = null;
    _ipc?.Dispose();
    _ipc = null;
    _limiter?.Dispose();
    _limiter = null;
  }

  internal static void Log(string message) => _mod?.Logger.Log(message);

  internal static void LogWarning(string message) => _mod?.Logger.Warning(message);

  internal static void LogError(string action, Exception exception) =>
    _mod?.Logger.Error(action + " failed: " + exception);
}
