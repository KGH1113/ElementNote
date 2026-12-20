using System;
using System.Collections.Generic;
using System.Threading;
using Element.Application.KeyLimiter;
using Element.Domain.KeyLimiter;

namespace ElementNoteMod.Limiter;

/// <summary>Only the current connection may supply keys. Disconnects run on
/// the IPC thread. The game thread reads one immutable reference per frame.</summary>
internal sealed class KeyLimiterSession
{
  internal const string Blocked = "element_enabled";
  private readonly object _gate = new();
  // A reconnect can deliver its first command before the old socket closes.
  // A newer socket takes over only after sending a valid profile.
  private readonly List<string> _peers = new();
  private readonly IKeyLimiterKeyResolver _resolver;
  private volatile KeyLimiterSnapshot _current = KeyLimiterSnapshot.Disabled;
  private volatile bool _elementEnabled;
  private string _owner;
  private string _session;
  private long _revision;

  public KeyLimiterSession(IKeyLimiterKeyResolver resolver) => _resolver = resolver;

  public KeyLimiterSnapshot Current => _current;
  public bool ElementEnabled => _elementEnabled;

  public void Connect(string peer)
  {
    lock (_gate)
      if (!string.IsNullOrWhiteSpace(peer) && !_peers.Contains(peer))
        _peers.Add(peer);
  }

  public bool SetElementEnabled(bool value)
  {
    lock (_gate)
    {
      if (_elementEnabled == value)
        return false;
      _elementEnabled = value;
      // A paused app may have switched tabs. Wait for its fresh profile on
      // release, even when it has the same revision as the old one.
      Clear();
      return true;
    }
  }

  public string Apply(string peer, KeyProfile profile, CancellationToken token, out KeyLimiterSnapshot result)
  {
    lock (_gate)
    {
      token.ThrowIfCancellationRequested();
      result = KeyLimiterSnapshot.Disabled;
      if (string.IsNullOrWhiteSpace(peer) || profile == null || !profile.Valid())
        return "invalid_profile";
      if (_elementEnabled)
        return Blocked;
      int position = _peers.IndexOf(peer);
      if (position < 0)
        return "profile_owned_by_another_app";
      bool continuing = _owner == peer && _session == profile.SessionId;
      if (continuing && profile.Revision < _revision)
        return "stale_revision";
      if (continuing && profile.Revision == _revision)
      {
        result = _current;
        return "duplicate";
      }

      KeyLimiterKeySelection keys = _resolver.Resolve(profile.Keys, profile.Enabled);
      token.ThrowIfCancellationRequested();
      result = new KeyLimiterSnapshot(
        profile.Enabled && keys.Supported.Length > 0, keys.Supported, keys.Unsupported,
        keys.AllowedKeys, keys.AllowedAsyncKeys
      );
      if (position > 0)
        _peers.RemoveRange(0, position);
      _owner = peer;
      _session = profile.SessionId;
      _revision = profile.Revision;
      _current = result;
      return "applied";
    }
  }

  public void Disconnect(string peer)
  {
    lock (_gate)
    {
      if (peer == null)
        _peers.Clear();
      else
        _peers.Remove(peer);
      if (peer == _owner || peer == null)
        Clear();
    }
  }

  public void Failed()
  {
    lock (_gate)
      Clear();
  }

  private void Clear()
  {
    _current = KeyLimiterSnapshot.Disabled;
    _owner = _session = null;
    _revision = 0;
  }
}
