using System;
using UnityEngine;

namespace ElementNoteMod.Render;

/// <summary>
/// Where a key viewer goes in a rendered video. The viewer keeps its center as a
/// fraction of the frame, and its size scales with the frame's size relative to
/// the game view.
/// </summary>
internal sealed class RenderViewerPlacement
{
  // Like Element's layout: at least this much of a viewer stays inside the frame.
  private const float MinimumVisibleFraction = .1f;

  private readonly float _centerX;
  private readonly float _centerY;

  private RenderViewerPlacement(
    string viewerKind,
    float scale,
    float viewportWidth,
    float viewportHeight,
    float centerX,
    float centerY,
    int videoWidth,
    int videoHeight
  )
  {
    ViewerKind = viewerKind;
    Scale = scale;
    ViewportWidth = viewportWidth;
    ViewportHeight = viewportHeight;
    _centerX = centerX;
    _centerY = centerY;
    VideoWidth = videoWidth;
    VideoHeight = videoHeight;
  }

  public string ViewerKind { get; }

  /// <summary>Video pixels per CSS pixel of the viewer's page.</summary>
  public float Scale { get; }

  /// <summary>A first guess at the page's CSS viewport.</summary>
  public float ViewportWidth { get; }
  public float ViewportHeight { get; }
  public int VideoWidth { get; }
  public int VideoHeight { get; }

  /// <param name="screenBounds">The viewer's content on screen, in pixels from the top left.</param>
  /// <param name="screenPixelsPerCssPixel">Screen pixels one CSS pixel of the page takes in the game.</param>
  public static RenderViewerPlacement Create(
    string viewerKind,
    Rect screenBounds,
    int screenWidth,
    int screenHeight,
    float screenPixelsPerCssPixel,
    float viewportWidth,
    float viewportHeight,
    int videoWidth,
    int videoHeight
  )
  {
    if (
      screenWidth <= 0
      || screenHeight <= 0
      || videoWidth <= 0
      || videoHeight <= 0
      || !Positive(screenBounds.width)
      || !Positive(screenBounds.height)
      || !Positive(screenPixelsPerCssPixel)
      || !Positive(viewportWidth)
      || !Positive(viewportHeight)
    )
      return null;
    float scale = VideoScale(screenWidth, screenHeight, videoWidth, videoHeight) * screenPixelsPerCssPixel;
    return new RenderViewerPlacement(
      viewerKind,
      scale,
      viewportWidth,
      viewportHeight,
      (screenBounds.x + screenBounds.width * .5f) / screenWidth,
      (screenBounds.y + screenBounds.height * .5f) / screenHeight,
      videoWidth,
      videoHeight
    );
  }

  /// <summary>How much larger the video is than the game view, applied to sizes and margins alike.</summary>
  public static float VideoScale(int screenWidth, int screenHeight, int videoWidth, int videoHeight) =>
    (float)Math.Sqrt((double)videoWidth / screenWidth * ((double)videoHeight / screenHeight));

  /// <summary>
  /// The viewer's content, <paramref name="contentWidth"/> by <paramref name="contentHeight"/>
  /// CSS pixels, as fractions of the video from its top left. It covers whole video
  /// pixels, so a frame drawn at this viewer's scale shows one texel per pixel; a
  /// frame between pixels would be resampled and blur.
  /// </summary>
  public Rect Place(float contentWidth, float contentHeight) =>
    PlaceAtSize(WholePixels(contentWidth * Scale), WholePixels(contentHeight * Scale));

  /// <summary>
  /// The viewer as <paramref name="width"/> by <paramref name="height"/> whole video pixels,
  /// placed like <see cref="Place"/>, as fractions of the video from its top left.
  /// </summary>
  public Rect PlaceAtSize(float width, float height)
  {
    float x = KeepVisible(_centerX * VideoWidth - width * .5f, width, VideoWidth);
    float y = KeepVisible(_centerY * VideoHeight - height * .5f, height, VideoHeight);
    return new Rect(
      (float)Math.Round(x) / VideoWidth,
      (float)Math.Round(y) / VideoHeight,
      width / VideoWidth,
      height / VideoHeight
    );
  }

  private static float KeepVisible(float start, float size, float frame) =>
    Math.Max(-size * (1 - MinimumVisibleFraction), Math.Min(frame - size * MinimumVisibleFraction, start));

  private static float WholePixels(float pixels) => Math.Max(1, (float)Math.Round(pixels));

  private static bool Positive(float value) => !float.IsNaN(value) && !float.IsInfinity(value) && value > 0;
}
