using UnityEngine;

namespace ElementNoteMod.Render;

/// <summary>One key viewer laid over a rendered video.</summary>
internal readonly struct KeyViewerOverlay
{
  public KeyViewerOverlay(string path, RectInt source, RectInt target)
  {
    Path = path;
    Source = source;
    Target = target;
  }

  /// <summary>The page video ElementNote wrote.</summary>
  public string Path { get; }

  /// <summary>The part of each frame to show, in the page video's pixels from the top left.</summary>
  public RectInt Source { get; }

  /// <summary>Where it goes, in the rendered video's pixels from the top left.</summary>
  public RectInt Target { get; }
}
