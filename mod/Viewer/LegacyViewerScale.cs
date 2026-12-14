using UnityEngine;

namespace ElementNoteMod.Viewer;

/// <summary>
/// The size a viewer moved from Element's old ElementNote viewer was seen at.
/// Element drew the page's CSS pixels in desktop units (points or DIPs) times
/// its saved Scale; this element draws them in 1080p layout units times its
/// own scale, so the same size on screen needs a scale that differs by the ratio.
/// </summary>
internal static class LegacyViewerScale
{
  private const float ReferenceWidth = 1920,
    ReferenceHeight = 1080;

  /// <param name="legacy">The old viewer's Scale.</param>
  /// <param name="desktopUnit">Screen pixels per desktop unit of the game view.</param>
  public static float Convert(float legacy, float desktopUnit, int screenWidth, int screenHeight)
  {
    float layoutUnit = Mathf.Sqrt(screenWidth / ReferenceWidth * (screenHeight / ReferenceHeight));
    if (!(legacy > 0) || !(desktopUnit > 0) || !(layoutUnit > 0))
      return 1;
    float scale = legacy * desktopUnit / layoutUnit;
    return float.IsInfinity(scale) || float.IsNaN(scale) ? 1 : scale;
  }
}
