using System;
using System.Collections.Generic;
using System.Linq;
using AdofaiIpc.Contracts;
using Newtonsoft.Json;

namespace ElementNoteMod.Viewer;

/// <summary>
/// The ElementNote describe session, free of Unity and AppKit so it can be tested.
/// IPC callbacks arrive on a worker thread; every member locks.
/// </summary>
internal sealed class NativeViewerSession
{
  public const string DescribeCommand = "mirror.native.describe";

  /// <summary>Shows the tab a viewer kind displays in ElementNote. The app sends no reply.</summary>
  public const string EditCommand = "mirror.native.edit";
  // A request nobody answered is asked again after this, whatever the poll interval.
  private static readonly TimeSpan PendingTimeout = TimeSpan.FromSeconds(10);

  // Pauses after replies that cannot be used, growing from 2 s to this, so a bad
  // answer never blocks the next one for good and never makes a hot loop.
  private static readonly TimeSpan BackOffStart = TimeSpan.FromSeconds(2);
  private static readonly TimeSpan BackOffLimit = TimeSpan.FromSeconds(30);

  private static readonly TimeSpan PollWithoutPush = TimeSpan.FromSeconds(2);

  // Apps that push descriptor changes are still asked occasionally, in case an
  // event was lost while the connection recovered.
  private static readonly TimeSpan PollWithPush = TimeSpan.FromSeconds(30);

  // Replaced sockets still open, remembered so their late announcements cannot take
  // the session back. A peer leaves the list when it detaches.
  private const int RetiredLimit = 8;

  private readonly object _gate = new();
  private readonly bool _supported;
  private string _peerId;
  private readonly List<string> _retired = new();
  private int _failures;
  private bool _pushSupported;
  private string _sessionId;
  private string _pendingId;
  private DateTime _pendingAt;
  private DateTime _nextRequestAt;
  private NativeViewerSurface[] _surfaces;
  private bool _active;
  private bool _closed;
  private bool _reset;
  private bool _hide;
  private volatile bool _hiddenInApp;
  private volatile bool _connected;
  private bool _editSupported;
  private NativeViewerStatus _status;

  public NativeViewerSession(bool supported)
  {
    _supported = supported;
    _status = supported ? NativeViewerStatus.WaitingForApp : NativeViewerStatus.UnsupportedPlatform;
  }

  public NativeViewerStatus Status
  {
    get
    {
      lock (_gate)
        return _status;
    }
  }

  /// <summary>
  /// ElementNote's "Show inside ADOFAI" is off. Read every frame without a lock;
  /// a stale frame only delays hiding by one frame.
  /// </summary>
  public bool HiddenInApp => _hiddenInApp;

  /// <summary>
  /// ElementNote has announced its viewers and not disconnected. Read every frame
  /// without a lock, like <see cref="HiddenInApp"/>.
  /// </summary>
  public bool Connected => _connected;

  public bool PushSupported
  {
    get
    {
      lock (_gate)
        return _pushSupported;
    }
  }

  /// <summary>The connected ElementNote when it takes <see cref="EditCommand"/>; otherwise null.</summary>
  public string EditPeer
  {
    get
    {
      lock (_gate)
        return _editSupported ? _peerId : null;
    }
  }

  public static string EditPayload(string viewerKind) => JsonConvert.SerializeObject(new { viewerKind });

  internal string SessionId
  {
    get
    {
      lock (_gate)
        return _sessionId;
    }
  }

  public void SetActive(bool active, DateTime now)
  {
    lock (_gate)
    {
      if (_closed || _active == active)
        return;
      _active = active;
      _sessionId = active ? Guid.NewGuid().ToString("N") : null;
      _pendingId = null;
      _surfaces = null;
      _nextRequestAt = now;
      // Viewers live only while active; a new session starts with fresh pages.
      _reset = true;
      if (active && _supported)
        _status = _peerId == null ? NativeViewerStatus.WaitingForApp : NativeViewerStatus.Connecting;
    }
  }

  public void Close()
  {
    lock (_gate)
    {
      _closed = true;
      _active = false;
      _surfaces = null;
    }
  }

  public void OnPeerEvent(PeerEvent message, DateTime now)
  {
    lock (_gate)
    {
      if (_closed)
        return;
      switch (message.Name)
      {
        case "mirror.available":
          OnAvailable(message, now);
          return;
        // Pushed changes are uncorrelated; match them by peer and session.
        case "mirror.native.changed":
          if (IsCurrentPush(message))
          {
            // What the app pushed is newer than any answer still on its way.
            _pendingId = null;
            AcceptSurfaces(message.Json, now);
          }
          return;
        case "mirror.native.unavailable":
          if (IsCurrentPush(message))
          {
            _pendingId = null;
            AcceptFailure(Read<FailurePayload>(message.Json)?.Code, now);
          }
          return;
      }
      if (!_active || message.PeerId != _peerId || message.CorrelationId == null || message.CorrelationId != _pendingId)
        return;
      if (message.Name != "mirror.native.ready" && message.Name != "mirror.failed")
        return;
      _pendingId = null;
      if (message.Name == "mirror.failed")
        AcceptFailure(Read<FailurePayload>(message.Json)?.Code, now);
      else
        AcceptSurfaces(message.Json, now);
    }
  }

  public void OnPeerDisconnected(string peerId)
  {
    lock (_gate)
    {
      _retired.Remove(peerId);
      if (peerId != _peerId)
        return;
      _peerId = null;
      _connected = false;
      _pushSupported = false;
      _editSupported = false;
      _hiddenInApp = false;
      _pendingId = null;
      _surfaces = null;
      _reset = true;
      if (_supported)
        _status = NativeViewerStatus.WaitingForApp;
    }
  }

  /// <summary>Takes pending host work; call once per frame on the main thread.</summary>
  public NativeViewerWork TakeWork()
  {
    lock (_gate)
    {
      var work = new NativeViewerWork(_surfaces, _reset, _hide);
      _surfaces = null;
      _reset = _hide = false;
      return work;
    }
  }

  /// <summary>
  /// Sends a describe request when one is due. The send runs under the lock so a
  /// fast reply cannot arrive before its correlation id is recorded.
  /// </summary>
  public Exception RequestIfDue(DateTime now, Func<string, string, string> send)
  {
    lock (_gate)
    {
      if (!_active || _peerId == null || send == null || now < _nextRequestAt)
        return null;
      if (_pendingId != null && now - _pendingAt < PendingTimeout)
        return null;
      try
      {
        _pendingId = send(_peerId, JsonConvert.SerializeObject(new { sessionId = _sessionId }));
        _pendingAt = now;
        // An answer sets the poll interval; without one the request is asked again
        // after the timeout, not after a poll interval of 30 s.
        _nextRequestAt = now + PendingTimeout;
        return null;
      }
      catch (Exception error)
      {
        _pendingId = null;
        _nextRequestAt = now + PollWithoutPush;
        _status = NativeViewerStatus.Reconnecting;
        return error;
      }
    }
  }

  /// <summary>Records what the main thread observed while applying host work.</summary>
  public void Report(NativeViewerStatus status)
  {
    lock (_gate)
      _status = status;
  }

  private TimeSpan Interval => _pushSupported ? PollWithPush : PollWithoutPush;

  private void OnAvailable(PeerEvent message, DateTime now)
  {
    AvailabilityPayload availability = Read<AvailabilityPayload>(message.Json);
    // A malformed or foreign capability advertisement never selects the native
    // provider, and a socket the app already replaced cannot take it back.
    if (availability?.NativeProtocolVersion != 1 || string.IsNullOrEmpty(message.PeerId) || _retired.Contains(message.PeerId))
      return;
    bool takeover = _peerId != null && _peerId != message.PeerId;
    if (takeover)
    {
      // A newer announcement means the app reconnected; its old socket may still
      // be open, so it is retired rather than awaited.
      Retire(_peerId);
      _pendingId = null;
      _failures = 0;
    }
    _peerId = message.PeerId;
    _connected = true;
    _pushSupported = availability.NativePush;
    _editSupported = availability.NativeEdit;
    // Older apps omit the flag and always show their viewers.
    _hiddenInApp = availability.InGame == false;
    _pendingId = null;
    _nextRequestAt = now;
    if (_active && (takeover || _status == NativeViewerStatus.WaitingForApp))
      _status = NativeViewerStatus.Connecting;
  }

  private void Retire(string peerId)
  {
    _retired.Remove(peerId);
    _retired.Add(peerId);
    if (_retired.Count > RetiredLimit)
      _retired.RemoveAt(0);
  }

  private bool IsCurrentPush(PeerEvent message) =>
    _active
    && _sessionId != null
    && message.PeerId == _peerId
    && Read<FailurePayload>(message.Json)?.SessionId == _sessionId;

  private void AcceptSurfaces(string json, DateTime now)
  {
    ReplyPayload reply = Read<ReplyPayload>(json);
    if (reply == null)
    {
      ApplyFailure(NativeViewerFailure.Incompatible, now);
      return;
    }
    if (reply.SessionId != _sessionId)
      return;
    if (
      reply.Surfaces == null
      || reply.Surfaces.Length > 2
      || reply.Surfaces.Any(surface => surface == null || !surface.IsValid())
      || reply.Surfaces.Select(surface => surface.ViewerKind).Distinct().Count() != reply.Surfaces.Length
    )
    {
      ApplyFailure(NativeViewerFailure.Incompatible, now);
      return;
    }
    _surfaces = reply.Surfaces;
    _failures = 0;
    _nextRequestAt = now + Interval;
  }

  private void AcceptFailure(string code, DateTime now) =>
    ApplyFailure(NativeViewerFailure.From(code, _pushSupported), now);

  private void ApplyFailure(NativeViewerFailure failure, DateTime now)
  {
    _status = failure.Status;
    if (failure.BackOff)
    {
      // Asked again, slowly: the next answer may be fine.
      _nextRequestAt = now + NextBackOff();
      if (failure.NewSession && _active)
        _sessionId = Guid.NewGuid().ToString("N");
    }
    else
      _nextRequestAt = now + failure.RetryAfter;
    if (failure.ResetHost)
    {
      _surfaces = null;
      _reset = true;
    }
    else if (failure.HideHost)
      _hide = true;
  }

  private TimeSpan NextBackOff()
  {
    double seconds = BackOffStart.TotalSeconds * Math.Pow(2, Math.Min(_failures++, 8));
    return TimeSpan.FromSeconds(Math.Min(seconds, BackOffLimit.TotalSeconds));
  }

  private static T Read<T>(string json)
    where T : class
  {
    try
    {
      return string.IsNullOrEmpty(json) ? null : JsonConvert.DeserializeObject<T>(json);
    }
    catch (JsonException)
    {
      return null;
    }
  }

  private sealed class ReplyPayload
  {
    public string SessionId { get; set; }
    public NativeViewerSurface[] Surfaces { get; set; }
  }

  private sealed class FailurePayload
  {
    public string SessionId { get; set; }
    public string Code { get; set; }
  }

  private sealed class AvailabilityPayload
  {
    public int? NativeProtocolVersion { get; set; }
    public bool NativePush { get; set; }
    public bool? InGame { get; set; }
    public bool NativeEdit { get; set; }
  }
}
