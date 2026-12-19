using System;
using ElementNoteMod.Render;
using ElementNoteMod.Viewer;

namespace ElementNoteMod.Replay;

/// <summary>
/// ElementNoteMod in TUFReplay's runs, talking to TUFReplay directly: the key counts each run
/// was recorded at, and ElementNote's key viewers in the videos TUFReplay renders. Runs
/// without TUFReplay, and registers with it whenever it loads. Unity main thread.
/// </summary>
internal sealed class ReplayRuntime : IDisposable
{
  private readonly TufReplayApi _api = new();
  private readonly RenderSession _render;
  private readonly TufReplayRegistration _registration;
  private bool _disposed;

  public ReplayRuntime(ViewerRuntime viewers, Action<string> log, Action<string> logWarning)
  {
    if (viewers == null)
      throw new ArgumentNullException(nameof(viewers));
    var recordedCounts = new RecordedKeyCounts();
    _render = new RenderSession(
      _api,
      Renders,
      recordedCounts,
      viewers.RenderPlacements,
      () => viewers.AppConnected,
      logWarning
    );
    var provider = new ReplayRenderProvider(_render, Counters, recordedCounts, viewers.HideForRender);
    _registration = new TufReplayRegistration(_api, ReplayRenderProvider.Id, provider, log);
  }

  /// <summary>The ElementNote that draws a render's key viewers.</summary>
  public KeyViewerRenderIpc Renders { get; } = new();

  /// <summary>ElementNote's key counts.</summary>
  public KeyCounterIpc Counters { get; } = new();

  public void Tick() => _registration.Tick();

  public void Dispose()
  {
    if (_disposed)
      return;
    _disposed = true;
    _registration.Dispose();
    _render.Dispose();
    _api.Dispose();
  }
}
