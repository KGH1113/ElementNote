using System;
using System.Threading.Tasks;

namespace ElementNoteMod.Profiles;

/// <summary>
/// Each Element profile keeps its own ElementNote key viewers. ElementNote shows one
/// profile's key viewers and says whose; every other profile's wait in a file of this mod.
/// Whenever Element's profile in use isn't the one on screen, ElementNote saves the screen's
/// key viewers to their profile's file and shows the profile in use's. A profile ElementNote
/// hasn't shown yet starts with the key viewers on screen.
/// </summary>
/// <remarks>
/// ElementNote remembers whose key viewers it shows in the same save as the key viewers
/// themselves, so a game that quits halfway through a swap can't file one profile's key
/// viewers under another. A profile's file exists only while ElementNote doesn't show it.
/// Without Element there are no profiles and nothing happens. Game thread, except
/// <see cref="ProfileKeyViewerIpc.Changed"/>; ElementNote does the heavy work in its own
/// process.
/// </remarks>
internal sealed class ProfileKeyViewers : IDisposable
{
  private readonly Func<bool> _elementActive;
  private readonly ProfileKeyViewerFiles _files;
  private readonly Action<string, Exception> _logError;
  private readonly Action<string> _logWarning;
  private IDisposable _watch;
  private bool _tried;
  private volatile bool _dirty = true;
  private string _profileId;
  private string _profileName;
  private Swap _swap;

  public ProfileKeyViewers(
    string modPath,
    Func<bool> elementActive,
    Action<string, Exception> logError,
    Action<string> logWarning
  )
  {
    _elementActive = elementActive ?? (() => false);
    _files = new ProfileKeyViewerFiles(modPath);
    _logError = logError ?? ((_, _) => { });
    _logWarning = logWarning ?? (_ => { });
    Endpoint = new ProfileKeyViewerIpc(_logWarning);
    Endpoint.Changed += Sync;
  }

  public ProfileKeyViewerIpc Endpoint { get; }

  /// <summary>Every frame. Finishes a swap ElementNote answered and starts the next one.</summary>
  public void Tick()
  {
    WatchIfAvailable();
    if (_swap != null)
    {
      if (!_swap.Task.IsCompleted)
        return;
      Finish(_swap);
      _swap = null;
    }
    if (!_dirty)
      return;
    _dirty = false;
    try
    {
      Start();
    }
    catch (Exception exception)
    {
      _logError("Switch ElementNote's key viewers", exception);
    }
  }

  public void Dispose()
  {
    Endpoint.Changed -= Sync;
    _watch?.Dispose();
    _watch = null;
  }

  /// <summary>Element's profile in use; nulls without one. Game thread.</summary>
  internal void Use(string profileId, string profileName)
  {
    _profileId = string.IsNullOrEmpty(profileId) ? null : profileId;
    _profileName = profileName;
    Sync();
  }

  private void Sync() => _dirty = true;

  private void WatchIfAvailable()
  {
    if (_tried || !_elementActive())
      return;
    _tried = true;
    try
    {
      _watch = new ElementProfileWatch(Use);
    }
    catch (Exception error)
    {
      _logError("Follow Element's profiles", error);
    }
  }

  private sealed class Swap
  {
    public Task<bool> Task;
    public string ProfileName;

    // Whose key viewers the swap was planned on.
    public string ExpectedOwner;

    // The profile file ElementNote loaded, now on screen and stale.
    public string LoadedFile;
  }

  private void Start()
  {
    string active = _profileId;
    if (active == null || !Endpoint.Connected)
      return;
    string owner = Endpoint.Owner;
    if (owner == active)
    {
      Settle(active);
      return;
    }
    string file = _files.ToLoad(active);
    KeyViewersSource load = file != null ? KeyViewersSource.File(file) : KeyViewersSource.Keep;
    // Key viewers that belong to no profile yet stay with the profile in use, unless it
    // has its own: then they go to Backups.
    string save = owner != null ? _files.SavePathOf(owner) : file != null ? _files.NewBackupPath() : null;
    _swap = new Swap
    {
      Task = Guarded(() => Endpoint.SwapAsync(save, load, active, owner)),
      ProfileName = _profileName,
      ExpectedOwner = owner,
      LoadedFile = file,
    };
  }

  private void Finish(Swap swap)
  {
    bool shown = swap.Task.Status == TaskStatus.RanToCompletion && swap.Task.Result;
    // ElementNote showed someone else's than planned and said whose: plan again, quietly.
    if (!shown && Endpoint.Connected && Endpoint.Owner != swap.ExpectedOwner)
    {
      Sync();
      return;
    }
    if (!shown)
    {
      _logWarning(
        "ElementNote didn't switch to the key viewers of profile '"
          + swap.ProfileName
          + "'. ElementNoteMod asks again when a profile is chosen or ElementNote reconnects."
      );
      return;
    }
    if (swap.LoadedFile != null)
      TryDelete(swap.LoadedFile);
  }

  // The profile is on screen: a file left from a swap the game didn't see finish is stale.
  private void Settle(string profileId)
  {
    if (_files.Exists(profileId))
      TryDelete(_files.PathOf(profileId));
  }

  private Task<bool> Guarded(Func<Task<bool>> ask)
  {
    try
    {
      return ask() ?? Task.FromResult(false);
    }
    catch (Exception exception)
    {
      _logError("Ask ElementNote to switch key viewers", exception);
      return Task.FromResult(false);
    }
  }

  private void TryDelete(string path)
  {
    try
    {
      _files.Delete(path);
    }
    catch (Exception exception)
    {
      _logError("Remove the key viewer file " + path, exception);
    }
  }
}
