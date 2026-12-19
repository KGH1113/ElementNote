using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Element.Infrastructure.Game.Input;
using ElementNoteMod.Render;
using UnityEngine;

namespace ElementNoteMod.Replay;

/// <summary>
/// The object ElementNoteMod registers with TUFReplay's ReplayApi, which calls these public
/// methods by name on the Unity main thread. A run saves ElementNote's key counts as it starts.
/// A render draws ElementNote's key viewers into videos the renderer lays over the finished
/// video, counting on from those saved counts, and hides the live viewers over the game
/// meanwhile. A replay in the game counts its presses from them, apart from the player's totals.
/// </summary>
internal sealed class ReplayRenderProvider
{
  /// <summary>Saved with every run that has a state; never change it.</summary>
  public const string Id = "ElementNote.Render";

  // TUFReplay saves the result if it arrives before the run ends.
  private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);

  // The key viewers are videos, not canvases; one empty list serves every call.
  private static readonly Canvas[] NoCanvases = Array.Empty<Canvas>();

  private readonly IRenderOverlay _render;
  private readonly KeyCounterIpc _counters;
  private readonly RecordedKeyCounts _recordedCounts;
  private readonly Action<bool> _hideLiveViewers;
  private bool _replaying;
  private bool _rendering;

  /// <param name="recordedCounts">Where a rendered run's saved counts go for <paramref name="render"/>.</param>
  /// <param name="hideLiveViewers">Hides the in-game viewers over the game window while true.</param>
  public ReplayRenderProvider(
    IRenderOverlay render,
    KeyCounterIpc counters,
    RecordedKeyCounts recordedCounts,
    Action<bool> hideLiveViewers
  )
  {
    _render = render ?? throw new ArgumentNullException(nameof(render));
    _counters = counters ?? throw new ArgumentNullException(nameof(counters));
    _recordedCounts = recordedCounts ?? throw new ArgumentNullException(nameof(recordedCounts));
    _hideLiveViewers = hideLiveViewers ?? (_ => { });
  }

  /// <summary>ElementNote's counts as a run starts, before its first recorded key; null without ElementNote.</summary>
  public Task<KeyCountRunState> CaptureRunState()
  {
    if (!_counters.Available)
      return Task.FromResult<KeyCountRunState>(null);
    return _counters
      .ReadAsync(ReadTimeout)
      .ContinueWith(
        read =>
          read.Status == TaskStatus.RanToCompletion && read.Result != null
            ? new KeyCountRunState { ByTab = read.Result }
            : null,
        TaskContinuationOptions.ExecuteSynchronously
      );
  }

  public void OnReplayBegin(bool render)
  {
    if (_rendering)
      _render.End();
    _replaying = true;
    _rendering = render;
    _recordedCounts.Counts = null;
    _hideLiveViewers(render);
    if (render)
      _render.Begin();
  }

  /// <summary>
  /// The counts the replayed run was recorded at, or null for a run recorded without them.
  /// TUFReplay hands them over right after <see cref="OnReplayBegin"/>, and again after a
  /// timeline seek, which starts the run over: ElementNote then counts the replay from them
  /// again instead of adding to them.
  /// </summary>
  public void OnReplayState(KeyCountRunState state, long ticks)
  {
    if (!_replaying)
      return;
    // A render's key viewers read them when the video is first used.
    if (_rendering)
      _recordedCounts.Counts = state?.ByTab;
    else
      _counters.BeginReplay(state?.ByTab);
  }

  public void OnReplayClock(long ticks)
  {
    if (_rendering)
      _render.Clock(ticks);
  }

  public void OnReplayKey(KeyCode key, int? nativeKey, bool down, long ticks)
  {
    // A key Unity cannot name means nothing to ElementNote without the platform
    // it was recorded on, so ElementNote would skip it anyway.
    if (_rendering && key != KeyCode.None)
      _render.Input(KeyNames.UnityName(key), down, ticks);
  }

  // TUFReplay asks once, as the video starts: its size and rate are final from here on.
  public IEnumerable<Canvas> GetReplayCanvases()
  {
    if (_rendering)
      _render.Prepare();
    return NoCanvases;
  }

  public void OnBeforeFrameCapture()
  {
    if (_rendering)
      _render.BeforeCapture();
  }

  // Once, after the last frame of a completed render; it may wait for ElementNote, off the main thread.
  public void AddReplayOverlayVideos(Action<string, RectInt, RectInt> add)
  {
    if (_rendering && add != null)
      _render.AddVideos(add);
  }

  public void OnReplayEnd()
  {
    bool rendering = _rendering;
    _replaying = false;
    _rendering = false;
    _recordedCounts.Counts = null;
    _counters.EndReplay();
    if (!rendering)
      return;
    _render.End();
    _hideLiveViewers(false);
  }
}
