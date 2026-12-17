using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AdofaiIpc.Contracts;
using ElementNoteMod.Limiter;
using Newtonsoft.Json.Linq;
using static ElementNoteMod.Tests.LimiterTests;

namespace ElementNoteMod.Tests;

/// <summary>Exercises the registered command and events with the actual IPC contracts.</summary>
internal sealed class LimiterClient : IFeatureRegistration, IFeatureBuilder, IClientConnection, IIncomingMessage
{
  private Func<IIncomingMessage, Task> _handler;
  private JObject _reply;
  private string _rejected;
  public string PeerId { get; }
  public string ConnectionId => PeerId;
  public string Origin => "tauri://localhost";
  public string Id => "message";
  public string Name => "key-limiter.profile.set";
  public string Json { get; private set; }
  public CancellationToken CancellationToken { get; private set; }
  public IClientConnection Client => this;
  public bool ElementEnabled { get; private set; }

  public LimiterClient(KeyLimiterEndpoint endpoint, string peer)
  {
    PeerId = peer;
    endpoint.AddCommands(this);
    endpoint.Attach(this);
    endpoint.OnPeerAttached(this);
  }

  public void OnCommand(string name, IpcExecutionContext context, Func<IIncomingMessage, Task> handler)
  {
    Check(name == Name && context == IpcExecutionContext.GameThread, "game-thread command");
    _handler = handler;
  }

  public JObject Set(string json, CancellationToken token = default)
  {
    Json = json;
    CancellationToken = token;
    _reply = null;
    _rejected = null;
    _handler(this).GetAwaiter().GetResult();
    return _reply;
  }

  public void Rejected(string json, string code) =>
    Check(Set(json) == null && _rejected == code, $"expected {code}, got {_rejected}");

  public void Reply(string name, string json)
  {
    Check(name == "key-limiter.profile.applied", name);
    _reply = JObject.Parse(json);
  }

  public void Reject(string code, string message) => _rejected = code;
  public void Reject(string code, string message, string detailsJson) => _rejected = code;

  public void Publish(string name, string json)
  {
    Check(name == "key-limiter.state.changed", name);
    ElementEnabled = (bool)JObject.Parse(json)["elementEnabled"];
  }

  public void SendToPeer(string peerId, string name, string json, string correlationId = null)
  {
    Check(peerId == PeerId, "reply went to the wrong peer");
    Publish(name, json);
  }

  public void OnClientAttached(Action<IClientConnection> handler) => throw new NotSupportedException();
  public void OnClientDetached(Action<IClientConnection> handler) => throw new NotSupportedException();
  public void OnEvent(Action<PeerEvent> handler) => throw new NotSupportedException();
  public void MarkInitializing() => throw new NotSupportedException();
  public void MarkReady() => throw new NotSupportedException();
  public void MarkError(string code, string message) => throw new NotSupportedException();
  public void Send(string name, string json, string correlationId = null) => throw new NotSupportedException();
  public string SendCommand(string name, string json) => throw new NotSupportedException();
  public string SendCommandToPeer(string peerId, string name, string json) => throw new NotSupportedException();
  public void ReplyDownload(string name, Stream source, long byteLength, string fileName, string contentType, string metadataJson) =>
    throw new NotSupportedException();
  public void ReplyDownload(string name, Action<Stream> writer, long byteLength, string fileName, string contentType, string metadataJson) =>
    throw new NotSupportedException();
  public void Dispose() { }
}
