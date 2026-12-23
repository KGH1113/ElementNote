using System;
using System.Collections.Generic;
using System.Linq;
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
    public static int Loads;
    public static int Cuts;

    public static void Connect()
    {
      SessionProbes.Run();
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
    // A hidden page keeps its place, as a real web view does.
    private readonly Dictionary<string, Rect> _placed = new Dictionary<string, Rect>();
    public ulong GeometryRevision => 1;
    public void Fit(int width, int height) { }
    public NativeViewerStatus Check(NativeViewerErrorLog log) => NativeViewerStatus.Attached;
    public void Load(string id, NativeViewerSurface page)
    {
      Main.Calls++;
      Main.Loads++;
    }

    public void Remove(string id) => Main.Pages.Remove(id);
    public void Show(string id, bool visible)
    {
      Main.Calls++;
      if (!visible) Main.Pages.Remove(id);
      else if (_placed.TryGetValue(id, out Rect rect)) Main.Pages[id] = rect;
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
      Main.Pages[id] = _placed[id] = rect;
    }

    public void Cover(string id, IReadOnlyList<Rect> covers, int width, int height)
    {
      Main.Calls++;
      Main.Cuts = new CoverBuffer().Write(covers, width, height);
    }
    public void Dispose() => Main.Pages.Clear();
  }
}

namespace ElementNoteMod.Viewer
{
  // Deterministic checks of the describe session's peer and timing rules: every time
  // is passed in, nothing sleeps, and a failed check throws.
  internal static class SessionProbes
  {
    private static readonly DateTime Start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static int _checks;
    private static int _requests;
    private static string _requestedFrom;

    public static int Run()
    {
      _checks = 0;
      Reconnect();
      Unsupported();
      StaleReplies();
      Timeout();
      BadDescriptors();
      return _checks;
    }

    private static void Check(bool ok, string what)
    {
      _checks++;
      if (!ok)
        throw new InvalidOperationException("Session probe failed: " + what);
    }

    private static DateTime At(double seconds) => Start.AddSeconds(seconds);

    private static PeerEvent Event(string peer, string name, object payload, string correlation = null) =>
      new PeerEvent(peer, "link", name, "id", correlation, payload as string ?? JsonConvert.SerializeObject(payload));

    private static PeerEvent Available(string peer, bool push = true, int version = 1) =>
      Event(peer, "mirror.available", new { nativeProtocolVersion = version, nativePush = push, nativeEdit = true });

    private static object Page(string kind, string url = "http://127.0.0.1:1234/") =>
      new { viewerKind = kind, url, width = 800, height = 400 };

    private static object Pages(string session, params object[] surfaces) => new { sessionId = session, surfaces };

    // Returns the id the request got, or null when none was due.
    private static string Ask(NativeViewerSession session, DateTime now)
    {
      _requestedFrom = null;
      session.RequestIfDue(now, (peer, json) =>
      {
        _requestedFrom = peer;
        return "request-" + ++_requests;
      });
      return _requestedFrom == null ? null : "request-" + _requests;
    }

    private static NativeViewerSession Connected(string peer, bool push = true)
    {
      var session = new NativeViewerSession(true);
      session.OnPeerEvent(Available(peer, push), At(0));
      session.SetActive(true, At(0));
      return session;
    }

    private static void Reconnect()
    {
      NativeViewerSession session = Connected("old");
      string first = Ask(session, At(0));
      Check(first != null && _requestedFrom == "old", "the first peer is asked");
      session.OnPeerEvent(Event("old", "mirror.native.ready", Pages(session.SessionId, Page("hand")), first), At(1));
      Check(session.TakeWork().Surfaces?.Length == 1, "the first peer's pages are taken");

      // The app reconnects; its old socket is still open.
      session.OnPeerEvent(Available("new"), At(2));
      Check(session.EditPeer == "new" && session.Connected, "a newer announcement takes over without waiting for the old detach");
      string second = Ask(session, At(2));
      Check(second != null && _requestedFrom == "new", "the new peer is asked at once");

      session.OnPeerEvent(Available("old"), At(3));
      Check(session.EditPeer == "new", "the old socket's re-announcement does not take the session back");
      session.OnPeerEvent(Event("old", "mirror.native.changed", Pages(session.SessionId, Page("hand"), Page("foot"))), At(3));
      session.OnPeerEvent(Event("old", "mirror.native.unavailable", new { sessionId = session.SessionId, code = "in-game-disabled" }), At(3));
      session.OnPeerEvent(Event("old", "mirror.native.ready", Pages(session.SessionId), second), At(3));
      NativeViewerWork stale = session.TakeWork();
      Check(stale.Surfaces == null && !stale.ResetHost && !stale.HideHost, "nothing from the old socket reaches the pages");

      session.OnPeerDisconnected("old");
      Check(session.EditPeer == "new" && session.Connected, "the old detach leaves the new peer alone");
      session.OnPeerEvent(Event("new", "mirror.native.ready", Pages(session.SessionId, Page("foot")), second), At(4));
      Check(session.TakeWork().Surfaces?.Single().ViewerKind == "foot", "the new peer's answer is taken");
      session.OnPeerDisconnected("new");
      Check(!session.Connected && session.EditPeer == null, "the current peer's detach is still honoured");
    }

    private static void Unsupported()
    {
      NativeViewerSession session = Connected("old");
      foreach (PeerEvent bad in new[]
      {
        Available("new", version: 2),
        Event("new", "mirror.available", "not json"),
        Event("new", "mirror.available", "{\"nativeProtocolVersion\":\"one\"}"),
        Event("new", "mirror.available", "[1]"),
        Event("", "mirror.available", new { nativeProtocolVersion = 1 }),
      })
      {
        session.OnPeerEvent(bad, At(1));
        Check(session.EditPeer == "old", "an unsupported announcement does not take over");
      }
      // A client that was never announced is not trusted with anything.
      var fresh = new NativeViewerSession(true);
      fresh.SetActive(true, At(0));
      fresh.OnPeerEvent(Event("stranger", "mirror.native.changed", Pages(fresh.SessionId, Page("hand"))), At(0));
      fresh.OnPeerEvent(Event("stranger", "mirror.native.ready", Pages(fresh.SessionId, Page("hand")), "request-1"), At(0));
      Check(!fresh.Connected && fresh.TakeWork().Surfaces == null && Ask(fresh, At(0)) == null, "an unannounced peer is not trusted");
    }

    private static void StaleReplies()
    {
      NativeViewerSession session = Connected("app");
      string id = Ask(session, At(0));
      // A change is pushed while the answer to an older read is still on its way.
      session.OnPeerEvent(Event("app", "mirror.native.changed", Pages(session.SessionId, Page("hand"), Page("foot"))), At(1));
      session.OnPeerEvent(Event("app", "mirror.native.ready", Pages(session.SessionId, Page("hand")), id), At(1.1));
      Check(session.TakeWork().Surfaces?.Length == 2, "an older answer does not undo a newer push");
      Check(Ask(session, At(30.9)) == null && Ask(session, At(31)) != null, "pushes keep the 30 s poll");

      // Not even a failure that was on its way after the push.
      string again = Ask(session, At(61));
      Check(again != null, "a poll is sent");
      session.OnPeerEvent(Event("app", "mirror.native.changed", Pages(session.SessionId, Page("foot"))), At(61.1));
      session.OnPeerEvent(Event("app", "mirror.failed", new { code = "in-game-disabled" }, again), At(61.2));
      NativeViewerWork work = session.TakeWork();
      Check(work.Surfaces?.Single().ViewerKind == "foot" && !work.ResetHost, "a late failure does not undo a newer push");
    }

    private static void Timeout()
    {
      NativeViewerSession session = Connected("app");
      Check(Ask(session, At(0)) != null, "the request is sent");
      Check(Ask(session, At(9.9)) == null, "it is not repeated before the timeout");
      Check(Ask(session, At(10)) != null, "an unanswered request is asked again after 10 s, not 30 s");

      // An answer for another session frees the slot too.
      string id = "request-" + _requests;
      session.OnPeerEvent(Event("app", "mirror.native.ready", Pages("0123456789abcdef0123456789abcdef", Page("hand")), id), At(11));
      Check(session.TakeWork().Surfaces == null, "an answer for another session is dropped");
      Check(Ask(session, At(19.9)) == null && Ask(session, At(20)) != null, "and asked again within the timeout");
    }

    private static void BadDescriptors()
    {
      NativeViewerSession session = Connected("app");
      double now = 0;
      double previous = 0;
      for (int round = 0; round < 8; round++)
      {
        string id = Ask(session, At(now));
        Check(id != null, "a request is due after a bad descriptor (round " + round + ")");
        object bad = round % 2 == 0
          ? Pages(session.SessionId, Page("hand", "http://example.com/"))
          : Pages(session.SessionId, Page("hand"), Page("hand"));
        session.OnPeerEvent(Event("app", "mirror.native.ready", bad, id), At(now));
        Check(session.Status == NativeViewerStatus.Incompatible && session.TakeWork().ResetHost, "a bad descriptor is refused and the host reset");
        double wait = Math.Min(2 * Math.Pow(2, round), 30);
        Check(Ask(session, At(now + wait - .1)) == null, "no request before the pause of " + wait + " s");
        Check(wait >= previous && wait <= 30, "pauses grow to 30 s and stop there");
        previous = wait;
        now += wait;
      }
      string unreadable = Ask(session, At(now));
      session.OnPeerEvent(Event("app", "mirror.native.ready", "{\"sessionId\":", unreadable), At(now));
      Check(session.Status == NativeViewerStatus.Incompatible, "an unreadable descriptor is refused");
      Check(Ask(session, At(now + 29.9)) == null, "and waits like the others");
      now += 30;

      // The app saying the session is invalid gets a fresh one, slowly, not never.
      string before = session.SessionId;
      string asked = Ask(session, At(now));
      Check(asked != null, "an unreadable descriptor does not block for good");
      session.OnPeerEvent(Event("app", "mirror.failed", new { code = "invalid-session" }, asked), At(now));
      Check(session.SessionId != before && session.SessionId != null, "an invalid session is replaced");
      Check(Ask(session, At(now + 29.9)) == null && Ask(session, At(now + 30)) != null, "and asked again, not for good");
      now += 30;

      // A good descriptor starts the pauses over.
      session.OnPeerEvent(Event("app", "mirror.native.ready", Pages(session.SessionId, Page("hand")), "request-" + _requests), At(now + 1));
      Check(session.TakeWork().Surfaces?.Length == 1, "a good descriptor is taken after bad ones");
      string next = Ask(session, At(now + 31));
      session.OnPeerEvent(Event("app", "mirror.native.ready", Pages(session.SessionId, Page("hand", "ftp://127.0.0.1/")), next), At(now + 31));
      Check(Ask(session, At(now + 32.9)) == null && Ask(session, At(now + 33)) != null, "the pauses start again at 2 s");
    }
  }
}
