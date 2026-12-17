using System;
using System.Threading.Tasks;
using AdofaiIpc.Contracts;
using Element.Domain.KeyLimiter;
using ElementNoteMod.Ipc;
using Newtonsoft.Json;

namespace ElementNoteMod.Limiter;

/// <summary>Lives on element-note with the viewer. Both the initial event
/// and every reply report priority, so a late subscriber cannot miss it.</summary>
internal sealed class KeyLimiterEndpoint : IElementNoteIpcEndpoint
{
  private const string StateEvent = "key-limiter.state.changed";
  private readonly KeyLimiterSession _session;
  private readonly Func<bool> _apply;
  private volatile IFeatureRegistration _ipc;

  public KeyLimiterEndpoint(KeyLimiterSession session, Func<bool> apply)
  {
    _session = session;
    _apply = apply;
  }

  public void AddCommands(IFeatureBuilder builder) =>
    builder.OnCommand("key-limiter.profile.set", IpcExecutionContext.GameThread, message =>
    {
      Set(message);
      return Task.CompletedTask;
    });

  public void Attach(IFeatureRegistration ipc)
  {
    _ipc = ipc;
    if (ipc == null)
      _session.Disconnect(null);
  }

  public void OnPeerAttached(IClientConnection peer)
  {
    _session.Connect(peer.PeerId);
    _ipc?.SendToPeer(peer.PeerId, StateEvent, State());
  }

  public void OnPeerDetached(IClientConnection peer) => _session.Disconnect(peer.PeerId);
  public void OnPeerEvent(PeerEvent message) { }

  public void SetElementEnabled(bool enabled)
  {
    if (!_session.SetElementEnabled(enabled))
      return;
    _apply();
    _ipc?.Publish(StateEvent, State());
  }

  private string State() => JsonConvert.SerializeObject(new { elementEnabled = _session.ElementEnabled });

  private void Set(IIncomingMessage message)
  {
    message.CancellationToken.ThrowIfCancellationRequested();
    KeyProfile profile;
    try
    {
      profile = JsonConvert.DeserializeObject<KeyProfile>(message.Json);
    }
    catch (JsonException)
    {
      message.Reject("invalid_profile", "Select the key viewer again in ElementNote.");
      return;
    }
    string reason = _session.Apply(message.Client.PeerId, profile, message.CancellationToken, out KeyLimiterSnapshot result);
    if (reason != "applied" && reason != "duplicate" && reason != KeyLimiterSession.Blocked)
    {
      message.Reject(reason, reason == "profile_owned_by_another_app"
        ? "Another copy of ElementNote is connected. Close it and reconnect."
        : "Select the key viewer again in ElementNote.");
      return;
    }
    if (reason != KeyLimiterSession.Blocked && !_apply())
    {
      message.Reject("limiter_unavailable", "The game could not apply these keys. Check the mod log.");
      return;
    }
    message.Reply("key-limiter.profile.applied", JsonConvert.SerializeObject(new
    {
      ok = true,
      applied = reason == "applied",
      reason,
      elementEnabled = _session.ElementEnabled,
      enabled = result.Enabled,
      sessionId = profile.SessionId,
      revision = profile.Revision,
      supportedKeys = result.SupportedKeys,
      unsupportedKeys = result.UnsupportedKeys,
    }));
  }
}
