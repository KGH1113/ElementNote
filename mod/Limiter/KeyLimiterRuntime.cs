using System;
using Element.Infrastructure.Game.Input;
using UnityEngine;
using UnityModManagerNet;

namespace ElementNoteMod.Limiter;

/// <summary>Runs with or without Element. Only the optional subscription
/// touches ElementKit. It can outlive an Element disable/enable cycle.</summary>
internal sealed class KeyLimiterRuntime : IDisposable
{
  private readonly UnityModManager.ModEntry _element = UnityModManager.FindMod("Element");
  private readonly KeyLimiterSession _session = new(new KeyLimiterKeyResolver());
  private readonly Action<string, Exception> _log;
  private GameKeyLimiter _game;
  private IDisposable _watch;
  private bool _tried;
  private bool _disposed;
  public KeyLimiterEndpoint Endpoint { get; }

  public KeyLimiterRuntime(Action<string, Exception> log)
  {
    _log = log;
    Endpoint = new KeyLimiterEndpoint(_session, Apply);
    WatchIfAvailable();
  }

  public void Tick()
  {
    WatchIfAvailable();
    Apply();
  }

  private void WatchIfAvailable()
  {
    if (_tried || _element?.Active != true)
      return;
    _tried = true;
    try
    {
      _watch = new ElementLimiterWatch(Endpoint.SetElementEnabled);
    }
    catch (Exception error)
    {
      // A missing/incompatible kit beside an active Element must not start
      // a second writer to the game's keys.
      Endpoint.SetElementEnabled(true);
      _log("Read Element key limiter settings", error);
    }
  }

  private bool Apply()
  {
    if (_disposed)
      return false;
    if (_game == null && !_session.Current.Enabled)
      return true;
    try
    {
      _game ??= new GameKeyLimiter(() => _session.Current, () => "ElementNote Keys", Description);
      _game.Tick();
      return true;
    }
    catch (Exception error)
    {
      _session.Failed();
      _log("Apply ElementNote key limiter", error);
      return false;
    }
  }

  private static string Description() =>
    RDString.language == SystemLanguage.Korean
      ? "ElementNote 키뷰어의 키만 허용합니다. ElementNote 설정 → 보여 줄 곳에서 끌 수 있습니다."
      : "Only ElementNote viewer keys are allowed. Turn this off in ElementNote settings → Where to show.";

  public void Dispose()
  {
    if (_disposed)
      return;
    _disposed = true;
    _watch?.Dispose();
    _session.Disconnect(null);
    _game?.Dispose();
    _game = null;
  }
}
