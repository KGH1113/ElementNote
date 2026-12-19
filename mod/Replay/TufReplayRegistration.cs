using System;

namespace ElementNoteMod.Replay;

/// <summary>
/// Keeps ElementNoteMod's provider registered with TUFReplay: once TUFReplay loads, and
/// again after it is turned off and on. TUFReplay takes the providers registered when a
/// replay begins, so this checks every couple of seconds. Unity main thread.
/// </summary>
internal sealed class TufReplayRegistration : IDisposable
{
  private static readonly TimeSpan RegisterInterval = TimeSpan.FromSeconds(2);

  private readonly TufReplayApi _api;
  private readonly string _id;
  private readonly object _provider;
  private readonly Action<string> _log;
  private DateTime _nextRegisterCheck;
  private bool _announced;
  private bool _disposed;

  /// <param name="api">TUFReplay's API; its owner disposes it.</param>
  /// <param name="id">The id TUFReplay keeps the provider and its saved values under.</param>
  public TufReplayRegistration(TufReplayApi api, string id, object provider, Action<string> log)
  {
    _api = api ?? throw new ArgumentNullException(nameof(api));
    _id = id ?? throw new ArgumentNullException(nameof(id));
    _provider = provider ?? throw new ArgumentNullException(nameof(provider));
    _log = log ?? (_ => { });
  }

  /// <summary>Unity's per-frame update; cheap until TUFReplay loads and between checks.</summary>
  public void Tick()
  {
    if (_disposed)
      return;
    DateTime now = DateTime.UtcNow;
    if (now < _nextRegisterCheck)
      return;
    _nextRegisterCheck = now + RegisterInterval;
    if (!_api.TryResolve() || _api.IsRegistered(_id) || !_api.Register(_id, _provider) || _announced)
      return;
    _announced = true;
    _log("[TUFReplay] ElementNote key viewers follow TUFReplay's renders.");
  }

  public void Dispose()
  {
    if (_disposed)
      return;
    _disposed = true;
    if (_api.Resolved)
      _api.Unregister(_id);
  }
}
