#pragma once

// macOS: libElementGameWebView.dylib (WKWebView, macOS 11+).
// Windows: ElementGameWebView.dll (WebView2 composition hosting, Windows 10+).
#if defined(_WIN32)
#define IRP_WEBVIEW_API __declspec(dllexport)
#else
#define IRP_WEBVIEW_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

// Call every function on the game's main thread. macOS marshals AppKit work to
// the main thread; Windows requires the Unity window's thread. Keep the library
// loaded until process exit, including across mod reloads.
IRP_WEBVIEW_API int irp_webview_supported(void);

// width/height are the original CSS viewport dimensions, not device pixels.
// Initial display fits within 430x270 points (DIPs on Windows). That reference
// scale stays fixed as content grows. A null/empty URL removes only this viewer.
// viewer_kind is "hand", "foot", or "hand:<instance>" / "foot:<instance>".
// Every instance owns independent geometry and lifetime. Success means attached and navigation
// scheduled; it does not confirm page load or inclusion in a capture source.
IRP_WEBVIEW_API int irp_webview_set_surface(const char *viewer_kind, const char *url, int width,
                                            int height);
IRP_WEBVIEW_API void irp_webview_set_visible(int visible);
// Hide a single placed element without losing its page or hiding other copies.
IRP_WEBVIEW_API void irp_webview_set_surface_visible(const char *viewer_kind, int visible);
// Layout centers are normalized to the game content view, with a top-left
// origin. Scale uniformly multiplies the normal fitted viewer size. Passing
// customized=0 restores automatic bottom placement. No page reload occurs.
IRP_WEBVIEW_API int irp_webview_set_layout(const char *viewer_kind, int customized,
                                           double center_x, double center_y, double scale);
// New layouts are resolved in shared managed game-viewport coordinates. This
// receives the final cropped content rectangle normalized to that viewport;
// the host only converts it to view units and preserves the CSS viewport.
IRP_WEBVIEW_API int irp_webview_set_bounds(const char *viewer_kind, double x, double y,
                                           double width, double height, double effective_scale);
// Cropped content size in 1920x1080 reference units, multiplied by the initial
// attachment's fixed fit factor. Independent of host size and display scale.
IRP_WEBVIEW_API int irp_webview_get_reference_size(const char *viewer_kind, double *width,
                                                   double *height);
// Cropped content at its natural CSS size, without the initial fit factor. The
// separate ElementNote window shows it at one CSS pixel per desktop unit.
IRP_WEBVIEW_API int irp_webview_get_content_size(const char *viewer_kind, double *width,
                                                 double *height);
// The game view in desktop units: AppKit points on macOS, DIPs (client pixels
// at the window's DPI) on Windows. Works before any viewer attaches.
IRP_WEBVIEW_API int irp_webview_get_view_size(double *width, double *height);
// The size the game is drawn at, in Unity pixels (Screen.width, Screen.height);
// zero clears it. Drawn at another aspect than its window (fullscreen at a
// lower resolution), the game is fitted and centered with bars beside it: the
// host then covers only the game, so normalized positions, editor cutouts and
// the pointer match Unity's. macOS only for now; callers treat it as optional.
IRP_WEBVIEW_API void irp_webview_set_game_size(double width, double height);
// Changes only when external geometry changes (source, padding, host, backing),
// never for set_bounds. Cheap enough to poll once per frame.
IRP_WEBVIEW_API unsigned long long irp_webview_geometry_revision(void);
// Actual normalized top-left bounds, including any viewport-size clamping.
// effective_scale reports the actual multiplier of the normal fitted size.
IRP_WEBVIEW_API int irp_webview_get_bounds(const char *viewer_kind, double *x, double *y,
                                           double *width, double *height,
                                           double *effective_scale);
// Tight visible key/stat content, excluding the reserved note animation area.
// Uses the same coordinate space as get_bounds. Selected editing uses get_bounds.
IRP_WEBVIEW_API int irp_webview_get_selection_bounds(const char *viewer_kind, double *x,
                                                     double *y, double *width, double *height,
                                                     double *effective_scale);
// Current pointer in the exact same normalized top-left host space as bounds.
// This avoids Unity/native drawable-origin differences (title bars, display scale).
IRP_WEBVIEW_API int irp_webview_get_pointer(double *x, double *y);
// Draw click-through white dashed bounds and handles above web content.
IRP_WEBVIEW_API void irp_webview_set_editing(int editing);
// Native owns the only selection outline for this viewer; Unity does not draw it.
IRP_WEBVIEW_API void irp_webview_set_selected(const char *viewer_kind, int selected);
// Compatibility no-op. OBS key/stat/graph colors and alpha belong to the page,
// not the mod's highlight theme. Kept for existing managed ABI callers.
IRP_WEBVIEW_API void irp_webview_set_highlight(double red, double green, double blue);
// Cut out a normalized top-left rectangle from all native content/chrome during
// editing so Unity's layout toolbar stays visible above freely moved viewers.
// Kept for existing managed callers; it sets one square cutout.
IRP_WEBVIEW_API void irp_webview_set_editor_exclusion(double x, double y, double width,
                                                      double height);
// Cut out every Unity editor panel at once, each with its own rounded corners.
// values holds count groups of x, y, width, height (normalized, top-left
// origin) and corner radius (normalized to the view height). Cutouts must not
// overlap; count = 0 clears them.
IRP_WEBVIEW_API void irp_webview_set_editor_exclusions(const double *values, int count);
// Hide the parts of one viewer that overlay elements drawn in front of it
// cover, so those elements show instead of the viewer above them. viewer_kind
// is a set_surface identifier; values holds count groups of x, y, width and
// height, normalized to the game view with a top-left origin like editor
// cutouts. Rectangles must not overlap; the host keeps only what falls on the
// viewer's content. count = 0 shows the whole viewer again. Covers are kept by
// viewer_kind until replaced or dispose, also before its surface attaches and
// across a page reload, and apply in and out of editing. The viewer is hidden
// where either covers or editor cutouts are; native selection chrome stays.
// Added after set_editor_exclusions: managed callers treat it as optional.
IRP_WEBVIEW_API void irp_webview_set_covers(const char *viewer_kind, const double *values, int count);
IRP_WEBVIEW_API void irp_webview_dispose(void);

// The latest host error (a failed call, the window, the web engine); if none, the
// first viewer whose page is still failing. A successful set_surface clears host
// errors; a viewer's fault clears when its page loads, its source changes or it
// is removed. Empty when everything is attached.
// Thread-local copy; valid until this thread next calls last_error. Diagnostics
// never contain a URL or its authentication token.
IRP_WEBVIEW_API const char *irp_webview_last_error(void);

#ifdef __cplusplus
}
#endif
