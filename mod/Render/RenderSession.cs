using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ElementNoteMod.Render;

/// <summary>
/// ElementNote's key viewers in the videos TUFReplay renders. ElementNote draws them from
/// the run's recorded keys into videos alongside the render, never holding a frame up, and
/// the renderer lays those videos over the finished video.
/// </summary>
internal sealed class RenderSession : IRenderOverlay, IDisposable
{
  // ElementNote opens its pages and loads fonts before the first frame.
  private static readonly TimeSpan BeginTimeout = TimeSpan.FromSeconds(30);

  // Pulses go out about once a second; the session spaces them.
  private static readonly TimeSpan LeaseTick = TimeSpan.FromMilliseconds(500);

  private readonly IReplayRenderTarget _target;
  private readonly IKeyViewerRenderApp _app;
  private readonly KeyViewerRenderSession _session;
  private readonly IRenderViewers _overlay;
  private readonly Func<bool> _appConnected;
  private readonly RecordedKeyCounts _recordedCounts;
  private readonly Action<string> _logWarning;
  private RenderViewerPlacement[] _viewers;

  // The viewers still placed by the game view, waiting for their place in the video.
  private bool[] _unsettled;
  private RenderFailure _startFailure;
  private System.Threading.Timer _lease;
  private bool _pending;

  // The renderer draws the overlay into the video, so Element lays the viewers out there.
  private bool _overlayInVideo;
  private long _ticks;
  private bool _disposed;

  /// <param name="target">TUFReplay's API, for the video's size and rate; its owner disposes it.</param>
  /// <param name="recordedCounts">The key counts of the run TUFReplay renders, if it saved them.</param>
  /// <param name="overlay">The key viewers to show in the video.</param>
  /// <param name="appConnected">ElementNote is connected for the in-game viewers.</param>
  /// <param name="logWarning">Says why a render lacks the key viewers, after the render.</param>
  public RenderSession(
    IReplayRenderTarget target,
    IKeyViewerRenderApp app,
    RecordedKeyCounts recordedCounts,
    IRenderViewers overlay,
    Func<bool> appConnected,
    Action<string> logWarning
  )
  {
    _target = target ?? throw new ArgumentNullException(nameof(target));
    _app = app ?? throw new ArgumentNullException(nameof(app));
    _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
    _recordedCounts = recordedCounts;
    _appConnected = appConnected;
    _logWarning = logWarning ?? (_ => { });
    _session = new KeyViewerRenderSession(app, app.Replies);
  }

  // TUFReplay begins its providers one after another, so the key viewers start once the
  // video is used: by then the run's recorded counts are in and the video has its size.
  public void Begin()
  {
    StopKeyViewers();
    _startFailure = null;
    _ticks = 0;
    _pending = true;
  }

  public void Prepare()
  {
    _overlayInVideo = true;
    StartIfPending();
  }

  public void Clock(long ticks)
  {
    _ticks = ticks;
    StartIfPending();
  }

  public void Input(string key, bool down, long ticks) => _session.Input(key, down, ticks);

  // Sends the frame's keys and moves on; ElementNote draws it in its own time.
  public void BeforeCapture()
  {
    StartIfPending();
    if (!_session.Running)
      return;
    PlaceInVideo();
    _session.SendFrame(_ticks, BeginTimeout);
  }

  // The pages start before the overlay moves into the video, so a viewer's place there comes
  // with a later frame. It is only needed at the end; without it the first placement stays.
  private void PlaceInVideo()
  {
    if (!_overlayInVideo || _unsettled == null)
      return;
    bool waiting = false;
    for (int i = 0; i < _viewers.Length; i++)
    {
      if (!_unsettled[i])
        continue;
      RenderViewerPlacement placed =
        _overlay.VideoBounds(_viewers[i]) is Rect bounds ? _viewers[i].CenteredOn(bounds) : null;
      if (placed == null)
      {
        waiting = true;
        continue;
      }
      _viewers[i] = placed;
      _unsettled[i] = false;
    }
    if (!waiting)
      _unsettled = null;
  }

  // After the last frame of a completed render. Waits until ElementNote has drawn every frame.
  public void AddVideos(Action<string, RectInt, RectInt> add)
  {
    IReadOnlyList<RenderViewerPlacement> viewers = _viewers;
    if (viewers == null || !_session.Running)
      return;
    IReadOnlyList<RenderVideo> videos = _session.Finish(KeyViewerRenderSession.FinishTimeout(_session.FramesSpanned));
    foreach (KeyViewerOverlay overlay in KeyViewerRenderPlan.Overlays(viewers, _session.Surfaces, videos))
      add(overlay.Path, overlay.Source, overlay.Target);
  }

  // After the renderer laid the videos over the video: ElementNote may delete them now.
  public void End()
  {
    _pending = false;
    RenderFailure failure = _startFailure ?? _session.Failure;
    _startFailure = null;
    StopKeyViewers();
    if (failure != null)
      _logWarning("[Render] Key viewers left the render (" + failure.Code + "): " + failure.Message);
  }

  public void Dispose()
  {
    if (_disposed)
      return;
    _disposed = true;
    _pending = false;
    StopKeyViewers();
  }

  private void StartIfPending()
  {
    if (!_pending)
      return;
    _pending = false;
    int width = _target.RenderWidth;
    int height = _target.RenderHeight;
    IReadOnlyList<RenderViewerPlacement> placements =
      width > 0 && height > 0 ? _overlay.Placements(width, height) : Array.Empty<RenderViewerPlacement>();
    if (placements.Count == 0)
      return;
    _startFailure = KeyViewerRenderPlan.Blocker(_target, _app.Available, _appConnected?.Invoke() == true);
    if (_startFailure != null)
      return;
    // Several viewers of a kind share one page, drawn at the largest of their sizes.
    RenderSurfaceRequest[] surfaces = placements
      .GroupBy(placement => placement.ViewerKind)
      .Select(kind => new RenderSurfaceRequest(
        kind.Key,
        KeyViewerRenderPlan.PageScale(kind, kind.Key),
        kind.First().ViewportWidth,
        kind.First().ViewportHeight
      ))
      .ToArray();
    // An ElementNote that can't take recorded counts continues from the player's totals.
    Dictionary<string, Dictionary<string, int>> recorded = _app.TakesRecordedCounts ? _recordedCounts?.Counts : null;
    if (!_session.Start(surfaces, _target.RenderFps, _target.RenderFfmpegPath, recorded))
    {
      _startFailure = _session.Failure;
      return;
    }
    _viewers = placements.ToArray();
    _unsettled = Enumerable.Repeat(true, _viewers.Length).ToArray();
    // The game thread blocks while finish waits; the lease must not run out meanwhile.
    _lease = new System.Threading.Timer(_ => Pulse(), null, TimeSpan.Zero, LeaseTick);
  }

  private void Pulse()
  {
    try
    {
      _session.Pulse(DateTime.UtcNow);
    }
    catch (Exception)
    {
      // A timer thread must never throw; a missed pulse is caught up by the next one.
    }
  }

  private void StopKeyViewers()
  {
    _lease?.Dispose();
    _lease = null;
    _session.Stop();
    _viewers = null;
    _unsettled = null;
    _overlayInVideo = false;
  }
}
