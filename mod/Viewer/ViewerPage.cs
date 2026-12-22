using System;
using System.Collections.Generic;
using ElementNoteMod.Render;
using UnityEngine;

namespace ElementNoteMod.Viewer;

/// <summary>One placed copy, including its last placement while the app reconnects.</summary>
internal sealed class ViewerPage
{
  private readonly string _suffix = ":" + Guid.NewGuid().ToString("N");
  private Rect _rect;
  private int _screenWidth, _screenHeight;
  private IReadOnlyList<Rect> _covers;
  private bool _shown;
  private int _width, _height;
  private bool? _visible;
  private Rect _placed;
  private IReadOnlyList<Rect> _sentCovers;
  private NativeViewerSurface _source;
  private int _followedFrame;

  // Its place in the last render, and the frame it was worked out in.
  private RenderViewerPlacement _placement;
  private int _placementFrame;

  // Element can discard a placed copy on profile change. Never keep it alive here.
  public readonly WeakReference Owner;
  public string Kind { get; private set; }
  public string Id { get; private set; }
  public Vector2 Size { get; private set; }
  public bool Loaded => _source != null;

  public ViewerPage(object owner) => Owner = new WeakReference(owner);

  public bool Follow(string kind, Rect rect, bool shown, IReadOnlyList<Rect> covers)
  {
    _followedFrame = Time.frameCount;
    bool switched = Kind != kind;
    if (switched)
    {
      Kind = kind;
      Size = new Vector2(kind == "foot" ? 210 : 430, 270);
    }
    if (!switched && _rect.Equals(rect) && _shown == shown && ReferenceEquals(covers, _covers))
      return false;
    _rect = rect;
    _shown = shown;
    _covers = covers;
    // The screen the rect counts in; a render may start after the game view changed.
    _screenWidth = Screen.width;
    _screenHeight = Screen.height;
    return true;
  }

  /// <summary>
  /// This copy in a video of the given size where the game shows it, at the size of its
  /// page; null while it doesn't show. Before ElementNote describes the page, its viewport
  /// is guessed from the copy's size.
  /// </summary>
  public RenderViewerPlacement RenderPlacement(int videoWidth, int videoHeight)
  {
    _placement = null;
    if (!_shown || Kind == null || !(Size.x > 0))
      return null;
    _placementFrame = Time.frameCount;
    return _placement = RenderViewerPlacement.Create(
      Kind,
      _rect,
      _screenWidth,
      _screenHeight,
      _rect.width / Size.x,
      _source?.Width ?? Size.x,
      _source?.Height ?? Size.y,
      videoWidth,
      videoHeight
    );
  }

  /// <summary>
  /// Where Element shows this copy in the video <paramref name="placement"/> was made for. The
  /// renderer moves the overlay into its video in the frame it asks for the placement, so
  /// every place Element gives after that frame counts in the video's pixels.
  /// </summary>
  public bool TryGetVideoBounds(RenderViewerPlacement placement, out Rect bounds)
  {
    bounds = _rect;
    return placement != null && ReferenceEquals(placement, _placement) && _shown && _followedFrame > _placementFrame;
  }

  public void Detach(GameWebView host)
  {
    if (Id != null)
      host?.Remove(Id);
    Id = null;
    _source = null;
    _visible = false;
  }

  public void Attach(GameWebView host, NativeViewerSurface source, bool retry)
  {
    if (source == null || _source?.ViewerKind != Kind)
      Detach(host);
    if (source == null || (!retry && source.SameAs(_source)))
      return;
    Id ??= Kind + _suffix;
    host.Load(Id, source);
    _source = source;
    ReadSize(host);
    // A reload can reuse a hidden web view. Always send the first placement's visibility.
    _visible = null;
    _width = _height = 0;
  }

  public void ReadSize(GameWebView host)
  {
    if (Loaded)
      Size = host.Size(Id, _source);
  }

  public void Apply(GameWebView host, bool suspended, int width, int height)
  {
    if (!Loaded)
      return;
    bool show = _shown && !suspended && width > 0 && height > 0 && _rect.width > 0 && _rect.height > 0;
    if (show)
    {
      bool resized = width != _width || height != _height;
      if (resized || !_placed.Equals(_rect))
        host.Place(Id, _rect, width, height, Size.x);
      if (resized || !ReferenceEquals(_sentCovers, _covers))
        host.Cover(Id, _covers, width, height);
      _placed = _rect;
      _sentCovers = _covers;
      _width = width;
      _height = height;
    }
    if (_visible == show)
      return;
    _visible = show;
    host.Show(Id, show);
  }
}
