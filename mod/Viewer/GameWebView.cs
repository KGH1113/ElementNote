using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ElementNoteMod.Viewer;

/// <summary>
/// The in-game viewer ABI (native/game-webview/GameWebView.h). macOS and Windows
/// ship different libraries behind the same exports; only loading differs.
/// </summary>
internal sealed class GameWebView : IDisposable
{
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate int Supported();

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate int SetSurface(string kind, string url, int width, int height);

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate void SetVisible(string kind, int visible);

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate int SetBounds(string kind, double x, double y, double width, double height, double scale);

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate int GetReferenceSize(string kind, out double width, out double height);

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate ulong GetGeometryRevision();

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate int GetViewSize(out double width, out double height);

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate void SetGameSize(double width, double height);

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate void SetCovers(string kind, [In] double[] values, int count);

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate void DisposeViews();

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate IntPtr LastError();

  private readonly SetSurface _surface;
  private readonly SetVisible _visible;
  private readonly SetBounds _bounds;
  private readonly GetReferenceSize _content;
  private readonly GetGeometryRevision _revision;
  private readonly GetViewSize _viewSize;
  private readonly SetGameSize _fit;
  private readonly SetCovers _covers;
  private readonly DisposeViews _dispose;
  private readonly LastError _lastError;
  private readonly CoverBuffer _buffer = new();

  public GameWebView(INativeViewerLibrary library)
  {
    _surface = Symbol<SetSurface>(library, "irp_webview_set_surface");
    _visible = Symbol<SetVisible>(library, "irp_webview_set_surface_visible");
    _bounds = Symbol<SetBounds>(library, "irp_webview_set_bounds");
    _content = Symbol<GetReferenceSize>(library, "irp_webview_get_content_size");
    _revision = Symbol<GetGeometryRevision>(library, "irp_webview_geometry_revision");
    _fit = OptionalSymbol<SetGameSize>(library, "irp_webview_set_game_size");
    _viewSize = OptionalSymbol<GetViewSize>(library, "irp_webview_get_view_size");
    _covers = Symbol<SetCovers>(library, "irp_webview_set_covers");
    _dispose = Symbol<DisposeViews>(library, "irp_webview_dispose");
    _lastError = Symbol<LastError>(library, "irp_webview_last_error");
    if (Symbol<Supported>(library, "irp_webview_supported")() == 0)
      throw new NativeViewerHostException(NativeViewerErrors.Classify(LastErrorText, NativeViewerStatus.UnsupportedSystem), LastErrorText);
  }

  private string LastErrorText => Marshal.PtrToStringAnsi(_lastError());
  public ulong GeometryRevision => _revision();
  public void Fit(int width, int height) => _fit?.Invoke(width, height);

  public void Load(string id, NativeViewerSurface page)
  {
    if (_surface(id, page.Url, page.Width, page.Height) == 0)
      throw HostError();
  }

  public void Remove(string id)
  {
    _surface(id, null, 0, 0);
    _covers(id, Array.Empty<double>(), 0);
  }

  public void Show(string id, bool visible) => _visible(id, visible ? 1 : 0);

  public Vector2 Size(string id, NativeViewerSurface page) =>
    _content(id, out double w, out double h) != 0 && w > 0 && h > 0
      ? new Vector2((float)w, (float)h) : new Vector2(page.Width, page.Height);

  /// <summary>The game view in desktop units (points or DIPs); false while it is unknown.</summary>
  public bool TryGetViewSize(out Vector2 size)
  {
    size = default;
    if (_viewSize == null || _viewSize(out double width, out double height) == 0 || width <= 0 || height <= 0)
      return false;
    size = new Vector2((float)width, (float)height);
    return true;
  }

  public void Place(string id, Rect rect, int width, int height, float naturalWidth)
  {
    float scale = rect.width / (naturalWidth * Mathf.Sqrt(width / 1920f * (height / 1080f)));
    if (_bounds(id, rect.x / width, rect.y / height, rect.width / width, rect.height / height, scale) == 0)
      throw HostError();
  }

  public void Cover(string id, IReadOnlyList<Rect> covers, int width, int height)
  {
    int count = _buffer.Write(covers, width, height);
    _covers(id, _buffer.Values, count);
  }

  public NativeViewerStatus Check(NativeViewerErrorLog log)
  {
    string message = LastErrorText;
    if (!string.IsNullOrWhiteSpace(message))
      log.PageFault(message);
    return NativeViewerErrors.Classify(message);
  }

  public void Dispose() => _dispose();

  private NativeViewerHostException HostError()
  {
    string message = LastErrorText;
    return string.IsNullOrWhiteSpace(message)
      ? new NativeViewerHostException(NativeViewerStatus.WindowUnavailable, "Could not attach native viewers.")
      : new NativeViewerHostException(NativeViewerErrors.Classify(message), message);
  }

  private static T OptionalSymbol<T>(INativeViewerLibrary library, string name)
    where T : Delegate
  {
    IntPtr address = library.Symbol(name);
    return address == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(address);
  }

  private static T Symbol<T>(INativeViewerLibrary library, string name)
    where T : Delegate
  {
    IntPtr address = library.Symbol(name);
    if (address == IntPtr.Zero)
      throw new NativeViewerHostException(
        NativeViewerStatus.ComponentMissing,
        "Native viewer library is incompatible: missing " + name
      );
    return Marshal.GetDelegateForFunctionPointer<T>(address);
  }
}
