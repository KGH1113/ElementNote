using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AdofaiIpc.Contracts;
using ElementNoteMod.Render;
using Newtonsoft.Json;
using UnityEngine;
using static ElementNoteMod.Tests.LimiterTests;
using static ElementNoteMod.Tests.RenderFixtures;

namespace ElementNoteMod.Tests;

/// <summary>
/// Where a key viewer goes in the video, how its page is cropped and laid over it,
/// how ElementNote's replies are read, and why a render goes without key viewers.
/// </summary>
internal static class RenderTests
{
  internal static void Run()
  {
    PlacesViewersInTheVideo();
    TakesElementsPlaceInTheVideo();
    FollowsTheOverlayIntoTheVideo();
    KeepsViewersInsideTheVideo();
    CropsThePagePadding();
    MapsAFrameTexelForPixel();
    KeepsAHalfPixelPageOneToOne();
    OverlaysEveryViewerOnItsPage();
    RepliesMayArriveBeforeTheWaiter();
    ParsesReplies();
    SpeaksProtocolTwoOnly();
    NeedsARendererThatTakesVideos();
    KeyViewerRenderSessionTests.Run();
  }

  private static void PlacesViewersInTheVideo()
  {
    Near(2, RenderViewerPlacement.VideoScale(960, 540, 1920, 1080), "A video twice the game view doubles everything.");
    // A 200x100 viewer 16 px from the bottom left of a 960x540 game view.
    var screen = new Rect(16, 540 - 100 - 16, 200, 100);
    RenderViewerPlacement placement = RenderViewerPlacement.Create("hand", screen, 960, 540, 2, 120, 70, 1920, 1080);
    Near(4, placement.Scale, "Video pixels per CSS pixel: game pixels per CSS pixel times the video scale.");
    Rect placed = placement.Place(100, 50);
    Near(400f / 1920, placed.width, "Content width in CSS pixels times the scale.");
    Near(32f / 1920, placed.x, "The left margin doubles with the video.");
    Near(1 - 32f / 1080, placed.y + placed.height, "The bottom margin doubles too.");
    // A wider video keeps the center; the size grows by the video scale.
    float k = RenderViewerPlacement.VideoScale(960, 540, 2560, 1080);
    Rect wider = RenderViewerPlacement.Create("hand", screen, 960, 540, 2, 120, 70, 2560, 1080).Place(100, 50);
    Near(Mathf.Round(100 * 2 * k) / 2560, wider.width, "The viewer scales with the video.");
    Check(
      Math.Abs((wider.x + wider.width / 2) * 2560 - 116f / 960 * 2560) <= .5f,
      "Its center stays where the game shows it."
    );
    Check(
      RenderViewerPlacement.Create("hand", screen, 0, 540, 2, 120, 70, 1920, 1080) == null,
      "No game view, no placement."
    );
    Check(
      RenderViewerPlacement.Create("hand", new Rect(0, 0, 0, 100), 960, 540, 2, 120, 70, 1920, 1080) == null,
      "A viewer without a size has no placement."
    );
  }

  // A viewer in the bottom left corner of a 16:9 game, in a 21:9 video.
  private static void TakesElementsPlaceInTheVideo()
  {
    const int width = 2560;
    const int height = 1080;
    float k = RenderViewerPlacement.VideoScale(1920, 1080, width, height);
    RenderViewerPlacement placement = RenderViewerPlacement.Create(
      "hand",
      new Rect(0, 1080 - 270, 430, 270),
      1920,
      1080,
      1,
      430,
      270,
      width,
      height
    );
    Rect guessed = placement.Place(430, 270);
    Check((guessed.y + guessed.height) * height > height + 10, "By its center alone the viewer leaves the video.");
    var corner = new Rect(0, height - 270 * k, 430 * k, 270 * k);
    RenderViewerPlacement placed = placement.CenteredOn(corner);
    Rect shown = placed.Place(430, 270);
    Near(0, shown.x * width, "It sits in the corner of the video, as Element lays it out.", 1);
    Near(height, (shown.y + shown.height) * height, "Down to the bottom edge.", 1);
    Near(placement.Scale, placed.Scale, "Its page is already drawn at the scale.");
    Check(placed.CenteredOn(corner) != null, "Placing it again works the same.");
    Check(placement.CenteredOn(new Rect(0, 810, 430, 270)) == null, "The game view's pixels are not the video's.");
    Check(placement.CenteredOn(default) == null, "Nor is a viewer without a size.");
    Check(placement.CenteredOn(new Rect(float.NaN, 0, 430 * k, 270 * k)) == null, "Nor one without a place.");
  }

  private static void FollowsTheOverlayIntoTheVideo()
  {
    float k = RenderViewerPlacement.VideoScale(1920, 1080, 1440, 1080);
    var corner = new Rect(0, 1080 - 270 * k, 430 * k, 270 * k);
    int asked = 0;
    RectInt followed = Target(prepare: true, corner, count => asked = count);
    Check(Math.Abs(followed.x) <= 1, "The viewer keeps its corner in a narrower video: " + followed);
    Check(Math.Abs(followed.y + followed.height - 1080) <= 1, "On both edges: " + followed);
    Check(asked == 2, "Once it has its place it is not asked for again: " + asked);
    RectInt guessed = Target(prepare: true, null, _ => { });
    Check(guessed.x < -20 && guessed.width == followed.width, "Without a place in the video it stays where it was: " + guessed);
    RectInt hidden = Target(prepare: false, corner, count => asked = count);
    Check(hidden.Equals(guessed) && asked == 0, "A video without the overlay has no place to take: " + hidden);
  }

  // ElementNote drawing one 430x270 page without padding into frames of the given size.
  private static object AnswerHandPage(string name, int width, int height)
  {
    var viewport = new { width = 430, height = 270, padding = 0 };
    return name switch
    {
      KeyViewerRenderSession.BeginCommand => new
      {
        ok = true,
        result = new { surfaces = new[] { new { viewerKind = "hand", width, height, viewport } } },
      },
      KeyViewerRenderSession.FinishCommand => new
      {
        ok = true,
        result = new { videos = new[] { new { viewerKind = "hand", path = "/v/hand.mov", width, height, frames = 4 } } },
      },
      _ => null,
    };
  }

  // A 1440x1080 render of a 1920x1080 game with a viewer in the bottom left corner. Element's
  // place for it arrives with the second of four frames. Answers where its video goes.
  private static RectInt Target(bool prepare, Rect? video, Action<int> asked)
  {
    var channel = new FakeChannel { Answer = (name, _) => AnswerHandPage(name, 372, 234) };
    var viewers = new FakeViewers { Screen = new Rect(0, 1080 - 270, 430, 270) };
    using var session = new RenderSession(
      new FakeTarget { RenderWidth = 1440 },
      channel,
      new RecordedKeyCounts(),
      viewers,
      () => true,
      null
    );
    session.Begin();
    if (prepare)
      session.Prepare();
    for (int frame = 0; frame < 4; frame++)
    {
      session.Clock(frame * 166_667L);
      if (frame == 1)
        viewers.Video = video;
      session.BeforeCapture();
    }
    asked(viewers.Asked);
    var targets = new List<RectInt>();
    session.AddVideos((_, _, target) => targets.Add(target));
    session.End();
    return targets.Single();
  }

  private static void KeepsViewersInsideTheVideo()
  {
    // Half off the right edge of the game view: a tenth of it stays in the video.
    RenderViewerPlacement placement = RenderViewerPlacement.Create(
      "foot",
      new Rect(950, 0, 200, 100),
      960,
      540,
      1,
      200,
      100,
      960,
      540
    );
    Rect placed = placement.Place(200, 100);
    Near(940f / 960, placed.x, "Like Element's layout, a tenth of the viewer stays inside.");
  }

  private static void CropsThePagePadding()
  {
    RenderFrameCrop crop = RenderFrameCrop.Of(200, 100, 200, 100, 10);
    Check(crop.X == 10 && crop.Y == 10 && crop.Width == 180 && crop.Height == 80, "The padding goes on every side.");
    // 30 CSS px of padding at 0.75 px per CSS px is 22.5 texels.
    RenderFrameCrop half = RenderFrameCrop.Of(645, 240, 860, 320, 30);
    Check(half.X == 22 && half.Width == 601, "A crop between texels moves to a whole texel.");
    Check(half.Y == 22 && half.Height == 196, "So does the vertical crop.");
    Near(601 / .75f, half.CssWidth, "The shown texels in CSS pixels.");
    RenderFrameCrop tiny = RenderFrameCrop.Of(3, 3, 3, 3, 1.4f);
    Check(tiny.Width == 1 && tiny.Height == 1, "At least one texel stays.");
  }

  // A 5K Retina game view (2 screen pixels per CSS pixel) rendered to 1080p draws the
  // viewer at 0.75 video pixels per CSS pixel. ElementNote draws the 860x320 page into
  // 645x240 pixels; the video must show those pixels one to one, or they blur.
  private static void MapsAFrameTexelForPixel()
  {
    var screen = new Rect(17.3f, 2880 - 600 - 41.7f, 1600, 600);
    RenderViewerPlacement placement = RenderViewerPlacement.Create("hand", screen, 5120, 2880, 2, 860, 320, 1920, 1080);
    Near(.75f, placement.Scale, "Video pixels per CSS pixel.");
    RenderFrameCrop crop = RenderFrameCrop.Of(645, 240, 860, 320, 30);
    Rect placed = placement.Place(crop.CssWidth, crop.CssHeight);
    Pixels(crop.Width, placed.width * 1920, "One video pixel per texel across.");
    Pixels(crop.Height, placed.height * 1080, "And down.");
    Whole(placed.x * 1920, "The left edge sits on a pixel boundary.");
    Whole(placed.y * 1080, "So does the top edge.");

    RenderOverlayRects rects = RenderOverlayRects.Of(placement, placement.Scale, 645, 240, 860, 320, 30);
    Check(
      rects.Source.Equals(new RectInt(22, 22, 601, 196)),
      "The video shows the page minus its padding: " + rects.Source
    );
    Check(
      rects.Target.width == rects.Source.width && rects.Target.height == rects.Source.height,
      "And lays it one pixel per pixel: " + rects.Target
    );
    Check(
      rects.Target.x == (int)Math.Round(placed.x * 1920) && rects.Target.y == (int)Math.Round(placed.y * 1080),
      "At the viewer's place: " + rects.Target
    );
    Check(rects.Target.y + rects.Target.height <= 1080 && rects.Target.x >= 0, "Inside the video.");
  }

  // A 200 CSS px page at 0.5625 is 112.5 pixels: ElementNote rounds it up to 113, while
  // C# rounds the same half down to 112. Without padding, a target recomputed from CSS
  // pixels came out a pixel narrower than the page, and the compositor rescaled every frame.
  private static void KeepsAHalfPixelPageOneToOne()
  {
    RenderViewerPlacement placement = RenderViewerPlacement.Create(
      "foot",
      new Rect(100, 100, 400, 240),
      5120,
      2880,
      2,
      200,
      120,
      1440,
      810
    );
    Near(.5625f, placement.Scale, "Video pixels per CSS pixel.");
    RenderOverlayRects rects = RenderOverlayRects.Of(placement, placement.Scale, 113, 68, 200, 120, 0);
    Check(
      rects.Source.width == 113 && rects.Target.width == 113 && rects.Target.height == rects.Source.height,
      "A viewer at its page's scale takes the page's pixels one for one: " + rects.Source + " -> " + rects.Target
    );
  }

  // Two hand viewers share one page, drawn at the larger one's scale.
  private static void OverlaysEveryViewerOnItsPage()
  {
    var big = new Rect(20, 2880 - 600 - 40, 1600, 600);
    RenderViewerPlacement large = RenderViewerPlacement.Create("hand", big, 5120, 2880, 2, 860, 320, 1920, 1080);
    RenderViewerPlacement smaller = RenderViewerPlacement.Create(
      "hand",
      new Rect(3000, 100, 800, 300),
      5120,
      2880,
      1,
      860,
      320,
      1920,
      1080
    );
    RenderViewerPlacement foot = RenderViewerPlacement.Create("foot", big, 5120, 2880, 2, 400, 300, 1920, 1080);
    var surfaces = new[]
    {
      new RenderSurface
      {
        ViewerKind = "hand",
        Width = 645,
        Height = 240,
        ViewportWidth = 860,
        ViewportHeight = 320,
        Padding = 30,
      },
      new RenderSurface
      {
        ViewerKind = "foot",
        Width = 300,
        Height = 225,
        ViewportWidth = 400,
        ViewportHeight = 300,
      },
    };
    var videos = new[]
    {
      new RenderVideo
      {
        ViewerKind = "hand",
        Path = "/v/hand.mov",
        Width = 645,
        Height = 240,
        Frames = 10,
      },
      new RenderVideo
      {
        ViewerKind = "foot",
        Path = "/v/foot.mov",
        Width = 300,
        Height = 225,
        Frames = 10,
      },
    };
    IReadOnlyList<KeyViewerOverlay> overlays = KeyViewerRenderPlan.Overlays(
      new[] { large, smaller, foot },
      surfaces,
      videos
    );
    Check(overlays.Count == 3, "Every placed viewer goes over the video.");
    Check(
      overlays[0].Path == "/v/hand.mov" && overlays[1].Path == "/v/hand.mov" && overlays[2].Path == "/v/foot.mov",
      "Viewers of a kind share their page's video."
    );
    Check(overlays[0].Source.Equals(overlays[1].Source), "Both show the same part of the page.");
    Check(
      overlays[1].Target.width < overlays[0].Target.width && overlays[1].Target.height < overlays[0].Target.height,
      "The smaller viewer gets a smaller target: " + overlays[0].Target + " vs " + overlays[1].Target
    );
    Check(
      Math.Abs(overlays[1].Target.width - overlays[0].Source.width / 2) <= 1,
      "Half the scale, half the size: " + overlays[1].Target
    );
    Check(overlays[1].Target.x > 960, "Each viewer keeps its own place.");
    Check(
      KeyViewerRenderPlan.Overlays(new[] { large }, surfaces, Array.Empty<RenderVideo>()).Count == 0,
      "No video, nothing to lay over."
    );
  }

  private static void RepliesMayArriveBeforeTheWaiter()
  {
    var replies = new RenderReplies();
    replies.Post(new RenderReply { RequestId = "early", Ok = true });
    Check(replies.Wait("early", TimeSpan.Zero)?.Ok == true, "A reply that beat its waiter is kept.");
    Check(replies.Wait("early", TimeSpan.Zero) == null, "A reply is taken once.");
    var thread = new Thread(() =>
    {
      Thread.Sleep(30);
      replies.Post(new RenderReply { RequestId = "late", Ok = true });
    });
    thread.Start();
    Check(replies.Wait("late", TimeSpan.FromSeconds(5)) != null, "A waiter wakes when its reply arrives.");
    thread.Join();
    for (int i = 0; i < 20; i++)
      replies.Post(new RenderReply { RequestId = "stale-" + i });
    Check(replies.Wait("stale-0", TimeSpan.Zero) == null, "Unclaimed replies do not pile up.");
    var cleared = new Thread(() =>
    {
      Thread.Sleep(30);
      replies.Clear();
    });
    cleared.Start();
    DateTime start = DateTime.UtcNow;
    Check(replies.Wait("never", TimeSpan.FromSeconds(10)) == null, "Clear releases a waiter.");
    Check(DateTime.UtcNow - start < TimeSpan.FromSeconds(5), "The waiter does not sit out its timeout.");
    cleared.Join();
  }

  private static void ParsesReplies()
  {
    RenderReply begun = KeyViewerRenderIpc.Parse(
      JsonConvert.SerializeObject(
        new
        {
          requestId = "a",
          sessionId = "s",
          ok = true,
          result = new
          {
            surfaces = new[]
            {
              new
              {
                viewerKind = "foot",
                width = 300,
                height = 200,
                viewport = new
                {
                  width = 150,
                  height = 100,
                  padding = 12.5,
                },
              },
            },
          },
        }
      )
    );
    RenderSurface surface = begun?.Surfaces?.SingleOrDefault();
    Check(surface != null && surface.IsValid() && surface.Padding == 12.5f, "Surfaces keep their viewport.");
    RenderVideo video = KeyViewerRenderIpc
      .Parse(
        "{\"requestId\":\"b\",\"ok\":true,\"result\":{\"videos\":[{\"viewerKind\":\"hand\",\"path\":\"/v/hand.mov\",\"width\":645,\"height\":240,\"frames\":3600}]}}"
      )
      ?.Videos?.Single();
    Check(
      video != null && video.IsValid() && video.Path == "/v/hand.mov" && video.Width == 645 && video.Frames == 3600,
      "Videos name their file, size and length."
    );
    RenderVideo pathless = KeyViewerRenderIpc
      .Parse(
        "{\"requestId\":\"c\",\"ok\":true,\"result\":{\"videos\":[{\"viewerKind\":\"hand\",\"width\":1,\"height\":1,\"frames\":1}]}}"
      )
      ?.Videos?.Single();
    Check(pathless != null && !pathless.IsValid(), "A video without a file is not laid over the render.");
    RenderReply failed = KeyViewerRenderIpc.Parse(
      "{\"requestId\":\"d\",\"ok\":false,\"error\":{\"code\":\"render-busy\",\"message\":\"m\"}}"
    );
    Check(failed?.Ok == false && failed.ErrorCode == "render-busy", "Failures keep their code.");
    Check(KeyViewerRenderIpc.Parse("{\"ok\":true}") == null, "A reply names its request.");
    Check(KeyViewerRenderIpc.Parse("{\"requestId\":\"e\"}") == null, "A reply says whether it worked.");
    Check(KeyViewerRenderIpc.Parse("not json") == null, "Garbage is not a reply.");
  }

  // An ElementNote that answers each frame with a file (protocol 1) can't make videos.
  private static void SpeaksProtocolTwoOnly()
  {
    var older = new KeyViewerRenderIpc();
    older.OnPeerEvent(Available("old", 1));
    Check(!older.TakesRecordedCounts, "Protocol 1 is not taken.");
    var current = new KeyViewerRenderIpc();
    current.OnPeerEvent(Available("new", 2));
    Check(current.TakesRecordedCounts, "Protocol 2 is.");
    Check(!current.Available, "Without the game's IPC channel nothing is sent.");
  }

  private static void NeedsARendererThatTakesVideos()
  {
    var ready = new FakeTarget();
    Check(KeyViewerRenderPlan.Blocker(ready, true, true) == null, "Everything is in place.");
    Check(
      KeyViewerRenderPlan.Blocker(new FakeTarget { TakesVideos = false }, true, true)?.Code
        == RenderFailure.RendererOutdated,
      "OrbitRender that can't lay videos over the render needs an update."
    );
    Check(
      KeyViewerRenderPlan.Blocker(new FakeTarget { Ffmpeg = null }, true, true)?.Code == RenderFailure.RendererOutdated,
      "So does a TUFReplay that shares no FFmpeg."
    );
    Check(
      KeyViewerRenderPlan.Blocker(new FakeTarget { Fps = 0 }, true, true)?.Code == RenderFailure.RendererOutdated,
      "Or reports no frame rate."
    );
    Check(
      KeyViewerRenderPlan.Blocker(new FakeTarget { TakesVideos = false }, false, false)?.Code
        == RenderFailure.RendererOutdated,
      "The renderer comes first: opening ElementNote wouldn't help."
    );
    Check(
      KeyViewerRenderPlan.Blocker(ready, false, true)?.Code == RenderFailure.AppOutdated,
      "A connected ElementNote without protocol 2 needs an update."
    );
    Check(
      KeyViewerRenderPlan.Blocker(ready, false, false)?.Code == RenderFailure.AppUnavailable,
      "No ElementNote at all needs opening."
    );
  }

  private static PeerEvent Available(string peer, int protocol) =>
    new(
      peer,
      "connection",
      KeyViewerRenderIpc.AvailableEvent,
      "id",
      null,
      JsonConvert.SerializeObject(new { protocolVersion = protocol, recordedCounters = true })
    );

  internal static void Near(float expected, float actual, string message, float tolerance = 1e-4f) =>
    Check(Math.Abs(expected - actual) < tolerance, message + " Expected " + expected + ", got " + actual + ".");

  // Pixel counts carry float error from fractions of the video.
  private static void Pixels(float expected, float actual, string message) => Near(expected, actual, message, 1e-3f);

  private static void Whole(float pixels, string message) => Pixels((float)Math.Round(pixels), pixels, message);
}
