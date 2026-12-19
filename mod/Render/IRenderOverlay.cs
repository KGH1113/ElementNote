using System;
using UnityEngine;

namespace ElementNoteMod.Render;

/// <summary>What ElementNoteMod does while TUFReplay renders a run to video. Unity main thread.</summary>
internal interface IRenderOverlay
{
  void Begin();
  void End();

  /// <summary>The video's size and rate are final; the key viewers may start.</summary>
  void Prepare();

  /// <summary>Video time in 100 ns units.</summary>
  void Clock(long ticks);
  void Input(string key, bool down, long ticks);

  /// <summary>Runs right before a video frame is captured.</summary>
  void BeforeCapture();

  /// <summary>
  /// After the last frame: hands over the videos to lay over the finished video, each as
  /// <c>add(path, source, target)</c> in pixels from the top left. May run off the main thread.
  /// </summary>
  void AddVideos(Action<string, RectInt, RectInt> add);
}
