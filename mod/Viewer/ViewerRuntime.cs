using System;
using System.Collections.Generic;
using ElementNoteMod.App;
using ElementNoteMod.Render;
using UnityEngine;

namespace ElementNoteMod.Viewer;

/// <summary>One connection to ElementNote, with a separate page for each copy on the overlay.</summary>
internal sealed class ViewerRuntime : IRenderViewers, IDisposable
{
  private readonly string _versionFolder;
  private readonly Action _open;
  private readonly NativeViewerSession _session = new(NativeViewerPlatform.IsSupported);
  private readonly NativeViewerErrorLog _log;
  private readonly ElementNoteTabOpener _tabs;
  private readonly List<ViewerPage> _pages = new();
  private NativeViewerSurface[] _sources = Array.Empty<NativeViewerSurface>();
  private GameWebView _host;
  private bool _suspended;
  private bool _rendering;
  private float _nextCheck, _nextErrorCheck;
  private ulong _revision;
  private string _pendingEdit;
  private float _editUntil;
  private int _width, _height;

  public NativeViewerIpcEndpoint Endpoint { get; }
  public NativeViewerStatus Status { get; private set; }

  /// <summary>ElementNote is connected for the in-game viewers, whatever its version.</summary>
  public bool AppConnected => _session.Connected;

  // The pages stay loaded and placed while hidden, so they come back at once.
  private bool Hidden => _suspended || _rendering;

  /// <param name="versionFolder">Where this version keeps its web layer.</param>
  public ViewerRuntime(string versionFolder, Action open, Action<string, Exception> error, Action<string> warning)
  {
    _versionFolder = versionFolder;
    _open = open;
    Endpoint = new NativeViewerIpcEndpoint(_session);
    _log = new NativeViewerErrorLog(error, warning);
    _tabs = new ElementNoteTabOpener(_session, Endpoint, ElementNoteAppFocus.ForCurrentPlatform(), _log);
    Status = _session.Status;
  }

  /// <summary>
  /// Screen pixels per desktop unit (point or DIP) of the game view, the unit
  /// ElementNote pages are drawn in; false until the web layer knows the view.
  /// </summary>
  public bool TryGetDesktopUnit(out float unit)
  {
    unit = 0;
    if (_host == null || !_host.TryGetViewSize(out Vector2 view) || Screen.width <= 0)
      return false;
    unit = Screen.width / view.x;
    return unit > 0 && !float.IsInfinity(unit);
  }

  public KeyViewerEditResult Edit(string kind)
  {
    KeyViewerEditResult result = _tabs.Open(kind);
    if (result == KeyViewerEditResult.AppClosed)
    {
      _pendingEdit = kind;
      _editUntil = Time.unscaledTime + 15;
      _open();
    }
    return result;
  }

  /// <summary>
  /// Hides the pages over the game window while TUFReplay renders a run: the video gets
  /// its own key viewers, and these would show live keys over the render.
  /// </summary>
  public void HideForRender(bool hidden)
  {
    if (_rendering == hidden)
      return;
    _rendering = hidden;
    if (_host == null)
      return;
    try
    {
      foreach (ViewerPage page in _pages)
        page.Apply(_host, Hidden, _width, _height);
    }
    catch (Exception error)
    {
      Failed(error);
    }
  }

  public IReadOnlyList<RenderViewerPlacement> Placements(int videoWidth, int videoHeight)
  {
    var placements = new List<RenderViewerPlacement>(_pages.Count);
    foreach (ViewerPage page in _pages)
    {
      RenderViewerPlacement placement = page.Owner.IsAlive ? page.RenderPlacement(videoWidth, videoHeight) : null;
      if (placement != null)
        placements.Add(placement);
    }
    return placements;
  }

  public Rect? VideoBounds(RenderViewerPlacement placement)
  {
    foreach (ViewerPage page in _pages)
      if (page.Owner.IsAlive && page.TryGetVideoBounds(placement, out Rect bounds))
        return bounds;
    return null;
  }

  // Called only when a placement, visibility, limb or cover list changed.
  public void Place(ViewerPage page)
  {
    if (!_pages.Contains(page))
    {
      _pages.Add(page);
      _nextCheck = 0;
    }
    if (_host == null)
      return;
    try
    {
      Fit();
      page.Attach(_host, Source(page.Kind), false);
      page.Apply(_host, Hidden, _width, _height);
    }
    catch (Exception error)
    {
      Failed(error);
    }
  }

  private NativeViewerSurface Source(string kind)
  {
    foreach (NativeViewerSurface source in _sources)
      if (source.ViewerKind == kind)
        return source;
    return null;
  }

  // IPC callbacks only record work. Page calls, including focus handoff, stay on the game thread.
  public void Tick()
  {
    if (_pages.Count == 0 && _pendingEdit == null)
      return;
    float now = Time.unscaledTime;
    if (now < _nextCheck)
      return;
    _nextCheck = now + .1f;
    try
    {
      if (_pendingEdit != null && (_session.Connected || now >= _editUntil))
      {
        if (_session.Connected)
          _tabs.Open(_pendingEdit);
        _pendingEdit = null;
      }
      if (now >= _nextErrorCheck)
      {
        _nextErrorCheck = now + .5f;
        for (int i = _pages.Count - 1; i >= 0; i--)
          if (!_pages[i].Owner.IsAlive)
          {
            _pages[i].Detach(_host);
            _pages.RemoveAt(i);
          }
        if (_host != null && !_suspended)
        {
          NativeViewerStatus fault = _host.Check(_log);
          if (fault != NativeViewerStatus.Attached || NativeViewerErrors.NeedsDescriptor(_session.Status))
            _session.Report(fault);
        }
      }
      _session.SetActive(_pages.Count > 0 && NativeViewerPlatform.IsSupported && !_session.HiddenInApp, DateTime.UtcNow);
      NativeViewerWork work = _session.TakeWork();
      if (work.ResetHost)
        CloseHost();
      if (work.HideHost)
        _suspended = true;
      if (work.Surfaces != null)
        Attach(work.Surfaces);
      if (_host != null)
      {
        bool resized = Fit();
        ulong revision = _host.GeometryRevision;
        if (revision != _revision || resized || work.HideHost)
        {
          _revision = revision;
          foreach (ViewerPage page in _pages)
          {
            page.ReadSize(_host);
            page.Apply(_host, Hidden, _width, _height);
          }
        }
      }
      Exception error = Endpoint.RequestDescriptorIfDue();
      if (error != null)
        _log.Error("Request ElementNote viewers", error);
      Status = _session.HiddenInApp ? NativeViewerStatus.HiddenInApp : _session.Status;
    }
    catch (Exception error)
    {
      Failed(error);
    }
  }

  private bool Fit()
  {
    int width = Screen.width, height = Screen.height;
    if (_width == width && _height == height)
      return false;
    _width = width;
    _height = height;
    _host.Fit(width, height);
    return true;
  }

  private void Attach(NativeViewerSurface[] sources)
  {
    bool retry = _host != null && NativeViewerErrors.NeedsDescriptor(_host.Check(_log));
    bool changed = _host == null || !NativeViewerSurface.SameSet(sources, _sources);
    _sources = sources;
    if (changed || retry || _suspended)
    {
      _host ??= NativeViewerPlatform.CreateHost(_versionFolder);
      Fit();
      foreach (ViewerPage page in _pages)
      {
        page.Attach(_host, Source(page.Kind), retry);
        page.Apply(_host, _rendering, _width, _height);
      }
    }
    _suspended = false;
    _session.Report(sources.Length == 0 ? NativeViewerStatus.NoViewerTab : NativeViewerStatus.Attached);
  }

  private void Failed(Exception error)
  {
    CloseHost();
    Status = error is NativeViewerHostException host ? host.Status : NativeViewerStatus.WindowUnavailable;
    _session.Report(Status);
    _log.Error("Show ElementNote viewers", error);
  }

  private void CloseHost()
  {
    foreach (ViewerPage page in _pages)
      page.Detach(null);
    _host?.Dispose();
    _host = null;
    _sources = Array.Empty<NativeViewerSurface>();
    _width = _height = 0;
    _suspended = false;
  }

  public void Dispose()
  {
    _session.Close();
    Endpoint.Attach(null);
    CloseHost();
    _pages.Clear();
  }
}
