using System.Collections.Generic;
using UnityEngine;

namespace ElementNoteMod.Render;

/// <summary>The key viewers on the overlay, as a render needs them. Unity main thread.</summary>
internal interface IRenderViewers
{
  /// <summary>Each key viewer the player sees, placed in a video of the given size from where the game shows it.</summary>
  IReadOnlyList<RenderViewerPlacement> Placements(int videoWidth, int videoHeight);

  /// <summary>
  /// Where Element lays out the viewer of <paramref name="placement"/> since the overlay draws
  /// into the video, in video pixels from the top left; null before its first frame there.
  /// </summary>
  Rect? VideoBounds(RenderViewerPlacement placement);
}
