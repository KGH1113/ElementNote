using System;
using System.Collections.Generic;
using AdofaiIpc.Contracts;
using ElementNoteMod.Viewer;
using Newtonsoft.Json;
using UnityEngine;

namespace ElementNoteMod
{
  // A batch editor has no game window. Keep the real session and replace only the platform and web view.
  public static class Main
  {
    internal static ViewerRuntime Viewers { get; private set; }
    public static readonly Dictionary<string, Rect> Pages = new Dictionary<string, Rect>();
    public static int Calls;
    public static int Cuts;

    public static void Connect()
    {
      Viewers = new ViewerRuntime("", null, (_, error) => Debug.LogException(error), Debug.LogWarning);
      var session = (NativeViewerSession)typeof(ViewerRuntime).GetField("_session",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(Viewers);
      void Send(string name, object payload, string correlation = null) =>
        Viewers.Endpoint.OnPeerEvent(new PeerEvent("app", "link", name, "id", correlation, JsonConvert.SerializeObject(payload)));
      Send("mirror.available", new { nativeProtocolVersion = 1, nativePush = true, nativeEdit = true });
      session.SetActive(true, DateTime.UtcNow);
      session.RequestIfDue(DateTime.UtcNow, (_, _) => "describe");
      Send("mirror.native.ready", new { sessionId = session.SessionId, surfaces = new[] {
        new { viewerKind = "hand", url = "http://127.0.0.1:1234/hand", width = 800, height = 400 },
        new { viewerKind = "foot", url = "http://127.0.0.1:1234/foot", width = 400, height = 400 }
      } }, "describe");
    }

    public static void Tick() => Viewers.Tick();
    public static void Close() => Viewers.Dispose();
  }
}

namespace ElementNoteMod.Viewer
{
  internal static class NativeViewerPlatform
  {
    public static bool IsSupported => true;
    public static GameWebView CreateHost(string path) => new GameWebView();
  }

  internal sealed class GameWebView
  {
    public ulong GeometryRevision => 1;
    public void Fit(int width, int height) { }
    public NativeViewerStatus Check(NativeViewerErrorLog log) => NativeViewerStatus.Attached;
    public void Load(string id, NativeViewerSurface page) => Main.Calls++;
    public void Remove(string id) => Main.Pages.Remove(id);
    public void Show(string id, bool visible)
    {
      Main.Calls++;
      if (!visible) Main.Pages.Remove(id);
    }

    public Vector2 Size(string id, NativeViewerSurface page) => new Vector2(page.Width / 2, page.Height / 2);
    // A Retina-like game view: two screen pixels per point.
    public bool TryGetViewSize(out Vector2 size)
    {
      size = new Vector2(Screen.width / 2f, Screen.height / 2f);
      return true;
    }
    public void Place(string id, Rect rect, int width, int height, float naturalWidth)
    {
      Main.Calls++;
      Main.Pages[id] = rect;
    }

    public void Cover(string id, IReadOnlyList<Rect> covers, int width, int height)
    {
      Main.Calls++;
      Main.Cuts = new CoverBuffer().Write(covers, width, height);
    }
    public void Dispose() => Main.Pages.Clear();
  }
}
