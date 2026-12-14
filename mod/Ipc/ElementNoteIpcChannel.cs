using System;
using System.IO;
using AdofaiIpc.Contracts;
using AdofaiIpc.Loader;

namespace ElementNoteMod.Ipc;

/// <summary>
/// The <c>element-note</c> IPC namespace, which ElementNote connects to. While it
/// is open, an ElementNote the game opened stays open; once it has been gone a
/// few seconds, that ElementNote quits. Endpoints add their commands, and get the
/// peers and events, in the order they are given.
/// </summary>
internal sealed class ElementNoteIpcChannel : IDisposable
{
  /// <summary>ElementNote's side names the same one (<c>app/src/renderer/ipc/namespaces.ts</c>).</summary>
  public const string Namespace = "element-note";

  /// <summary>Raised only for changes ElementNote cannot understand without an update.</summary>
  public const int ProtocolMajor = 1;

  private readonly string _modPath;
  private readonly string _version;
  private readonly Action<string> _log;
  private readonly IElementNoteIpcEndpoint[] _endpoints;
  private IFeatureRegistration _ipc;

  public ElementNoteIpcChannel(
    string modPath,
    string version,
    Action<string> log,
    params IElementNoteIpcEndpoint[] endpoints
  )
  {
    _modPath = modPath;
    _version = version;
    _log = log ?? (_ => { });
    _endpoints = endpoints;
  }

  public void Enable()
  {
    if (_ipc != null)
      return;
    // The loader picks the newest runtime any mod ships under Mods/<mod>/ipc.
    string mods = Directory
      .GetParent(Path.GetFullPath(_modPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
      .FullName;
    IIpcRuntime runtime = IpcLoader.GetRuntime(
      mods,
      new RuntimeRequirements(
        minimumRuntimeVersion: "2.1.0",
        requiredCapabilities: new[] { "commands", "game-thread", "snapshots" }
      )
    );
    _ipc = runtime.RegisterFeature(
      new FeatureDescription(
        Namespace,
        _version,
        protocolMajor: ProtocolMajor,
        displayName: "ElementNoteMod",
        allowedOrigins: new[]
        {
          "tauri://localhost",
          "http://tauri.localhost",
          "https://tauri.localhost",
          "http://localhost",
          "http://127.0.0.1",
        }
      ),
      builder =>
      {
        foreach (IElementNoteIpcEndpoint endpoint in _endpoints)
          endpoint.AddCommands(builder);
        builder.OnClientAttached(OnPeerAttached);
        builder.OnClientDetached(OnPeerDetached);
        builder.OnEvent(OnPeerEvent);
      }
    );
    foreach (IElementNoteIpcEndpoint endpoint in _endpoints)
      endpoint.Attach(_ipc);
    _ipc.MarkReady();
    _log("[IPC] WebSocket namespace ready: " + Namespace);
  }

  public void Dispose()
  {
    foreach (IElementNoteIpcEndpoint endpoint in _endpoints)
      endpoint.Attach(null);
    if (_ipc == null)
      return;
    _ipc.Dispose();
    _ipc = null;
  }

  private void OnPeerAttached(IClientConnection peer)
  {
    foreach (IElementNoteIpcEndpoint endpoint in _endpoints)
      endpoint.OnPeerAttached(peer);
  }

  private void OnPeerEvent(PeerEvent message)
  {
    foreach (IElementNoteIpcEndpoint endpoint in _endpoints)
      endpoint.OnPeerEvent(message);
  }

  private void OnPeerDetached(IClientConnection peer)
  {
    foreach (IElementNoteIpcEndpoint endpoint in _endpoints)
      endpoint.OnPeerDetached(peer);
  }
}
