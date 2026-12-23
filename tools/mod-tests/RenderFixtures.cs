using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ElementNoteMod.Render;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ElementNoteMod.Tests;

/// <summary>
/// What the render tests share: a TUFReplay render and an ElementNote channel that
/// answer like the real ones.
/// </summary>
internal static class RenderFixtures
{
  internal static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(200);

  internal const string Ffmpeg = "/mods/OrbitRender/FFmpeg/ffmpeg";

  internal static JObject[] Frames(FakeChannel channel) =>
    channel
      .Snapshot()
      .Where(sent => sent.Name == KeyViewerRenderSession.FrameCommand)
      .Select(sent => sent.Payload)
      .ToArray();

  internal static object AnswerBegin(string name, JObject payload)
  {
    if (name != KeyViewerRenderSession.BeginCommand)
      return null;
    return new
    {
      ok = true,
      result = new
      {
        surfaces = payload["surfaces"]
          .Select(surface => new
          {
            viewerKind = (string)surface["viewerKind"],
            width = 400,
            height = 250,
            viewport = new
            {
              width = 400,
              height = 250,
              padding = 10,
            },
          })
          .ToArray(),
      },
    };
  }

  internal static object AnswerBeginAndFinish(string name, JObject payload) =>
    name == KeyViewerRenderSession.FinishCommand
      ? new
      {
        ok = true,
        result = new
        {
          videos = new[] { "hand", "foot" }
            .Select(kind => new
            {
              viewerKind = kind,
              path = "/render/s/" + kind + ".mov",
              width = 400,
              height = 250,
              frames = 2,
            })
            .ToArray(),
        },
      }
      : AnswerBegin(name, payload);

  internal sealed class FakeTarget : IReplayRenderTarget
  {
    public int RenderWidth { get; set; } = 1920;
    public int RenderHeight { get; set; } = 1080;
    public int Fps { get; set; } = 60;
    public bool TakesVideos { get; set; } = true;
    public string Ffmpeg { get; set; } = RenderFixtures.Ffmpeg;
    public int RenderFps => Fps;
    public bool RenderTakesOverlayVideos => TakesVideos;
    public string RenderFfmpegPath => Ffmpeg;
  }

  // One viewer the game shows at Screen; Video is where Element lays it out once the overlay is in the video.
  internal sealed class FakeViewers : IRenderViewers
  {
    private RenderViewerPlacement _placed;

    public Rect Screen { get; set; } = new(100, 700, 430, 270);
    public int ScreenWidth { get; set; } = 1920;
    public int ScreenHeight { get; set; } = 1080;
    public Rect? Video { get; set; }
    public int Asked { get; private set; }

    public IReadOnlyList<RenderViewerPlacement> Placements(int videoWidth, int videoHeight)
    {
      _placed = RenderViewerPlacement.Create(
        "hand",
        Screen,
        ScreenWidth,
        ScreenHeight,
        Screen.width / 430,
        430,
        270,
        videoWidth,
        videoHeight
      );
      return new[] { _placed };
    }

    public Rect? VideoBounds(RenderViewerPlacement placement)
    {
      Asked++;
      return ReferenceEquals(placement, _placed) ? Video : null;
    }
  }

  // Answers each command from another thread, like ElementNote's reply command.
  internal sealed class FakeChannel : IKeyViewerRenderApp
  {
    private readonly object _gate = new();
    private int _sequence;

    public RenderReplies Replies { get; } = new();
    public List<(string Name, JObject Payload)> Sent { get; } = new();
    public bool Connected { get; set; } = true;
    public bool Available => Connected;
    public bool TakesRecordedCounts { get; set; } = true;
    public Func<string, JObject, object> Answer { get; set; } = (_, _) => null;

    public (string Name, JObject Payload)[] Snapshot()
    {
      lock (_gate)
        return Sent.ToArray();
    }

    public string Send(string name, object payload)
    {
      if (!Connected)
        return null;
      JObject json = JObject.FromObject(payload);
      string id;
      lock (_gate)
      {
        Sent.Add((name, json));
        id = "command-" + ++_sequence;
      }
      object answer = Answer(name, json);
      if (answer != null)
      {
        JObject reply = JObject.FromObject(answer);
        reply["requestId"] = id;
        var thread = new Thread(() => Replies.Post(KeyViewerRenderIpc.Parse(reply.ToString())));
        thread.Start();
      }
      return id;
    }
  }
}
