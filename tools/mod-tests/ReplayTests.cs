using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AdofaiIpc.Contracts;
using ElementNoteMod.Ipc;
using ElementNoteMod.Render;
using ElementNoteMod.Replay;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static ElementNoteMod.Tests.LimiterTests;
using static ElementNoteMod.Tests.RenderFixtures;

namespace ElementNoteMod.Tests;

/// <summary>
/// TUFReplay's provider: rendered runs deliver recorded keys and hand over videos, runs save
/// ElementNote's counts, and the whole render goes through element-note like ElementNote speaks it.
/// </summary>
internal static class ReplayTests
{
  private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance;

  internal static void Run()
  {
    FollowsTheContract();
    LeavesReplaysInTheGameAlone();
    DeliversRenderedKeys();
    HandsOverVideosOnlyWhileRendering();
    KeepsTheRunsCountsForItsRender();
    RendersThroughElementNoteIpc();
  }

  // TUFReplay's ReplayApi finds the provider's methods by name and signature
  // (TUFReplay/ModApi/Providers/ReplayProvider.cs), so these look them up the same way.
  private static void FollowsTheContract()
  {
    Type type = typeof(ReplayRenderProvider);
    Has(type, "CaptureRunState", typeof(Task<KeyCountRunState>));
    Has(type, "OnReplayBegin", typeof(void), typeof(bool));
    Has(type, "OnReplayState", typeof(void), typeof(KeyCountRunState), typeof(long));
    Has(type, "OnReplayEnd", typeof(void));
    Has(type, "OnReplayClock", typeof(void), typeof(long));
    Has(type, "OnReplayKey", typeof(void), typeof(KeyCode), typeof(int?), typeof(bool), typeof(long));
    Has(type, "GetReplayCanvases", typeof(IEnumerable<Canvas>));
    Has(type, "OnBeforeFrameCapture", typeof(void));
    Has(type, "AddReplayOverlayVideos", typeof(void), typeof(Action<string, RectInt, RectInt>));
    Check(type.GetMethod("OnReplayEvent", Public) == null, "the provider takes no events");
    Check(ReplayRenderProvider.Id == "ElementNote.Render", "the provider keeps its id, which runs save");
    Check(ReplayRenderProvider.Id != "Element.Render", "Element's provider stays registered beside this one");
    FieldInfo counts = typeof(KeyCountRunState).GetField(nameof(KeyCountRunState.ByTab));
    Check(
      counts != null && !counts.IsInitOnly && counts.FieldType == typeof(Dictionary<string, Dictionary<string, int>>),
      "the saved counts are a type TUFReplay can store"
    );
  }

  private static void LeavesReplaysInTheGameAlone()
  {
    var overlay = new FakeOverlay();
    var hidden = new List<bool>();
    var provider = new ReplayRenderProvider(overlay, new KeyCounterIpc(), new RecordedKeyCounts(), hidden.Add);
    provider.OnReplayBegin(false);
    provider.OnReplayState(null, 0);
    provider.OnReplayClock(100);
    provider.OnReplayKey(KeyCode.Space, 49, true, 100);
    provider.OnBeforeFrameCapture();
    provider.OnReplayEnd();
    Check(overlay.Calls.Count == 0, "a replay in the game reaches no render code");
    Check(hidden.SequenceEqual(new[] { false }), "a replay in the game keeps the live viewers");
  }

  private static void DeliversRenderedKeys()
  {
    var overlay = new FakeOverlay();
    var hidden = new List<bool>();
    var provider = new ReplayRenderProvider(overlay, new KeyCounterIpc(), new RecordedKeyCounts(), hidden.Add);
    provider.OnReplayBegin(true);
    IEnumerable<Canvas> canvases = provider.GetReplayCanvases();
    provider.OnReplayClock(50);
    provider.OnReplayKey(KeyCode.RightAlt, 21, true, 100);
    provider.OnReplayKey(KeyCode.None, 21, true, 150);
    provider.OnReplayKey(KeyCode.RightAlt, null, false, 200);
    provider.OnBeforeFrameCapture();
    // A new replay ends the one TUFReplay did not end.
    provider.OnReplayBegin(true);
    provider.OnReplayEnd();
    provider.OnReplayEnd();
    Check(canvases != null && !canvases.Any(), "the key viewers are videos, not canvases");
    Check(
      overlay.Calls.SequenceEqual(
        new[] { "begin", "prepare", "clock 50", "RightAlt down 100", "RightAlt up 200", "capture", "end", "begin", "end" }
      ),
      "a rendered replay begins, keys arrive by their Unity name, keys without one are skipped, and it ends once: "
        + string.Join(", ", overlay.Calls)
    );
    Check(
      hidden.SequenceEqual(new[] { true, true, false }),
      "the live viewers hide for the render and come back after it: " + string.Join(", ", hidden)
    );
  }

  private static void HandsOverVideosOnlyWhileRendering()
  {
    var overlay = new FakeOverlay();
    var provider = new ReplayRenderProvider(overlay, new KeyCounterIpc(), new RecordedKeyCounts(), null);
    var added = new List<string>();
    Action<string, RectInt, RectInt> add = (path, source, target) => added.Add(path + " " + source + " -> " + target);
    provider.AddReplayOverlayVideos(add);
    Check(added.Count == 0, "no render, no videos");
    provider.OnReplayBegin(true);
    provider.AddReplayOverlayVideos(add);
    provider.AddReplayOverlayVideos(null);
    provider.OnReplayEnd();
    provider.AddReplayOverlayVideos(add);
    Check(added.Count == 1 && added[0].StartsWith("/v/hand.mov "), "a render's videos go to TUFReplay once");
  }

  private static void KeepsTheRunsCountsForItsRender()
  {
    var recorded = new RecordedKeyCounts();
    var provider = new ReplayRenderProvider(new FakeOverlay(), new KeyCounterIpc(), recorded, null);
    Task<KeyCountRunState> capture = provider.CaptureRunState();
    Check(capture.IsCompleted && capture.Result == null, "without ElementNote a run saves no counts, at once");
    var state = new KeyCountRunState { ByTab = new() { ["hand"] = new() { ["A"] = 40 } } };
    provider.OnReplayState(state, 0);
    Check(recorded.Counts == null, "no replay, no counts");
    provider.OnReplayBegin(true);
    provider.OnReplayState(state, 0);
    Check(recorded.Counts?["hand"]["A"] == 40, "a render counts on from the run's counts");
    provider.OnReplayEnd();
    Check(recorded.Counts == null, "and forgets them after");
  }

  // ElementNote's side as the app speaks it, over the IPC runtime the mod ships.
  private static void RendersThroughElementNoteIpc()
  {
    const string channel = ElementNoteIpcChannel.Namespace;
    var renders = new KeyViewerRenderIpc();
    var counters = new KeyCounterIpc();
    var endpoints = new IElementNoteIpcEndpoint[] { renders, counters };
    IIpcRuntime runtime = ElementKitTests.LocalRuntime();
    using IFeatureRegistration registration = runtime.RegisterFeature(
      new FeatureDescription(channel, "1.6.0", ElementNoteIpcChannel.ProtocolMajor),
      builder =>
      {
        foreach (IElementNoteIpcEndpoint endpoint in endpoints)
          endpoint.AddCommands(builder);
        builder.OnClientAttached(peer => Array.ForEach(endpoints, endpoint => endpoint.OnPeerAttached(peer)));
        builder.OnClientDetached(peer => Array.ForEach(endpoints, endpoint => endpoint.OnPeerDetached(peer)));
        builder.OnEvent(message => Array.ForEach(endpoints, endpoint => endpoint.OnPeerEvent(message)));
      }
    );
    Array.ForEach(endpoints, endpoint => endpoint.Attach(registration));
    registration.MarkReady();

    using var inbox = new BlockingCollection<LocalMessage>();
    using ILocalPeer app = runtime.CreateLocalPeer("app");
    app.Message += inbox.Add;
    app.Subscribe(channel);
    Check(!renders.Available && !counters.Available, "nothing renders before ElementNote says it can");
    app.SendEvent(channel, KeyViewerRenderIpc.AvailableEvent, "{\"protocolVersion\":2,\"recordedCounters\":true}");
    app.SendEvent(channel, KeyCounterIpc.AvailableEvent, "{\"protocolVersion\":1}");
    Check(renders.Available && renders.TakesRecordedCounts && counters.Available, "ElementNote announced both");

    var received = new ConcurrentQueue<(string Name, JObject Payload)>();
    using var stop = new CancellationTokenSource();
    var answering = new Thread(() => Answer(app, inbox, received, stop.Token));
    answering.Start();
    try
    {
      var hidden = new List<bool>();
      var recorded = new RecordedKeyCounts();
      var target = new FakeTarget();
      var viewers = new[]
      {
        RenderViewerPlacement.Create("hand", new Rect(100, 700, 430, 270), 1920, 1080, 1, 430, 270, 1920, 1080),
      };
      using var session = new RenderSession(target, renders, recorded, (_, _) => viewers, () => true, null);
      var provider = new ReplayRenderProvider(session, counters, recorded, hidden.Add);

      KeyCountRunState state = provider.CaptureRunState().Result;
      Check(state?.ByTab?["hand"]["A"] == 7, "a run saves the counts ElementNote has as it starts");

      provider.OnReplayBegin(true);
      provider.OnReplayState(state, 0);
      provider.GetReplayCanvases();
      for (int frame = 0; frame < 3; frame++)
      {
        long ticks = frame * 166_667L;
        provider.OnReplayClock(ticks);
        if (frame == 1)
          provider.OnReplayKey(KeyCode.Z, null, true, ticks);
        provider.OnBeforeFrameCapture();
      }
      var added = new List<(string Path, RectInt Source, RectInt Target)>();
      // TUFReplay may ask from a worker thread while the game shows its progress.
      var finishing = new Thread(() => provider.AddReplayOverlayVideos((path, source, to) => added.Add((path, source, to))));
      finishing.Start();
      Check(finishing.Join(TimeSpan.FromSeconds(10)), "finish answers");
      provider.OnReplayEnd();

      JObject begin = Wait(received, KeyViewerRenderSession.BeginCommand);
      Check((string)begin["counterBaseline"]["mode"] == "recorded", "the video counts from the run's counts");
      Check((int)begin["counterBaseline"]["counters"]["hand"]["A"] == 7, "the very counts the run saved");
      Check((string)begin["surfaces"][0]["viewerKind"] == "hand" && (int)begin["fps"] == 60, "one page at the video's rate");
      JObject[] frames = received.Where(sent => sent.Name == KeyViewerRenderSession.FrameCommand)
        .Select(sent => sent.Payload).ToArray();
      Check(frames.Length == 3, "every captured frame went to ElementNote: " + frames.Length);
      Check((string)frames[1]["events"].Single()["key"] == "Z", "keys go by KeyCode name");
      Check(added.Count == 1 && added[0].Path == "/render/hand.mov", "the page's video goes to TUFReplay");
      Check(
        added[0].Source.Equals(new RectInt(10, 10, 410, 250)) && added[0].Target.width == 410,
        "cropped and laid one to one: " + added[0].Source + " -> " + added[0].Target
      );
      Wait(received, KeyViewerRenderSession.EndCommand);
      Check(hidden.SequenceEqual(new[] { true, false }), "the live viewers came back after the render");

      app.SendEvent(channel, "unrelated", "{}");
      registration.Dispose();
      Array.ForEach(endpoints, endpoint => endpoint.Attach(null));
      Check(!renders.Available && !counters.Available, "the channel closed with the mod");
    }
    finally
    {
      stop.Cancel();
      answering.Join();
    }
    Console.WriteLine("Checked a TUFReplay render through element-note with a local ElementNote peer.");
  }

  // Answers like ElementNote: counts as a correlated event, begin and finish as render.reply commands.
  private static void Answer(
    ILocalPeer app,
    BlockingCollection<LocalMessage> inbox,
    ConcurrentQueue<(string, JObject)> received,
    CancellationToken stop
  )
  {
    const string channel = ElementNoteIpcChannel.Namespace;
    while (!stop.IsCancellationRequested)
    {
      if (!inbox.TryTake(out LocalMessage message, 50))
        continue;
      if (message.Name == "command.failed" || message.Name == "command.rejected")
        throw new InvalidOperationException(message.Json);
      JObject payload = string.IsNullOrEmpty(message.Json) ? new JObject() : JObject.Parse(message.Json);
      received.Enqueue((message.Name, payload));
      object result = message.Name switch
      {
        KeyViewerRenderSession.BeginCommand => new
        {
          surfaces = new[]
          {
            new { viewerKind = "hand", width = 430, height = 270, viewport = new { width = 430, height = 270, padding = 10 } },
          },
        },
        KeyViewerRenderSession.FinishCommand => new
        {
          videos = new[] { new { viewerKind = "hand", path = "/render/hand.mov", width = 430, height = 270, frames = 3 } },
        },
        _ => null,
      };
      if (message.Name == KeyCounterIpc.ReadCommand)
        app.SendEvent(
          channel,
          KeyCounterIpc.ReadResultEvent,
          "{\"ok\":true,\"counters\":{\"hand\":{\"A\":7}}}",
          message.Id
        );
      else if (result != null)
        app.SendCommand(
          channel,
          KeyViewerRenderIpc.ReplyCommand,
          JsonConvert.SerializeObject(new { requestId = message.Id, sessionId = (string)payload["sessionId"], ok = true, result })
        );
    }
  }

  private static JObject Wait(ConcurrentQueue<(string Name, JObject Payload)> received, string name)
  {
    for (int i = 0; i < 100; i++)
    {
      foreach ((string Name, JObject Payload) sent in received)
        if (sent.Name == name)
          return sent.Payload;
      Thread.Sleep(20);
    }
    throw new TimeoutException(name);
  }

  private static void Has(Type type, string name, Type returns, params Type[] parameters)
  {
    MethodInfo method = type.GetMethod(name, Public, null, parameters, null);
    Check(method != null && method.ReturnType == returns, type.Name + " has " + name + " as TUFReplay binds it");
  }

  private sealed class FakeOverlay : IRenderOverlay
  {
    public readonly List<string> Calls = new();

    public void Begin() => Calls.Add("begin");

    public void End() => Calls.Add("end");

    public void Prepare() => Calls.Add("prepare");

    public void Clock(long ticks) => Calls.Add("clock " + ticks);

    public void Input(string key, bool down, long ticks) => Calls.Add(key + (down ? " down " : " up ") + ticks);

    public void BeforeCapture() => Calls.Add("capture");

    public void AddVideos(Action<string, RectInt, RectInt> add) =>
      add("/v/hand.mov", new RectInt(22, 22, 601, 196), new RectInt(40, 860, 601, 196));
  }
}
