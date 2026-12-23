# ElementNoteMod viewer

In Element’s layout editor, choose **Add Element → More → ElementNote key viewer**.
Add a second copy to show both Hand and Foot. **Edit key viewer** opens the
selected tab in ElementNote.

## Saved layout

Element owns the position and scale. Use `TemplateId = "ElementNoteMod/viewer"`
and store one of these JSON strings in `Mod.Data`.

| Viewer | Mod.Data |
| --- | --- |
| Hand | `{"Limb":0}` |
| Foot | `{"Limb":1}` |

A viewer Element moved from its old ElementNote viewer also carries
`"LegacyScale"`: the old Scale, which counted the page's CSS pixels in desktop
units (points or DIPs). Element saves such a viewer at scale 1. The first time
its page and the game view are known outside the layout editor, ElementNoteMod
works out the scale players saw (`LegacyViewerScale`), keeps it with
ElementKit's `e.Keep(scale)` and sets `LegacyScale` to 0.

For example, a customized placement with `LayoutVersion = 1`, `Anchor = Center`,
`OffsetX = 120`, `OffsetY = 80`, `Scale = 1` keeps the offsets on the layout.
Preserve the original anchor, offsets, scale and Grow from setting when migrating.
The element follows the page’s cropped content size in 1080p units.

## Pages

On the `element-note` IPC channel, `mirror.available` announces capabilities.
The game asks for `mirror.native.describe`, accepts matching `mirror.native.ready`
replies and follows `mirror.native.changed` and `mirror.native.unavailable`.
The toolbar sends `mirror.native.edit` after passing focus to the app.

Each copy keeps its own native page, including when two copies show the same
limb. ElementKit supplies screen bounds, visibility and cutouts. The mod
sends placement changes on the main thread and checks for content size
changes ten times a second.

A page loads as soon as ElementNote is connected and Element has placed the copy,
which it does right after the mods loaded. It waits hidden until a play or the
layout editor shows it, so starting a play loads nothing.

## Replay renders

ElementNoteMod registers `ElementNote.Render` with TUFReplay's ReplayApi
(`mod/Replay`), bound by reflection so it runs without TUFReplay. A recorded
run saves ElementNote's key counts (`counters.read`). When TUFReplay renders a
run, the mod sends the copies' placement and the recorded keys over
`element-note` (`render.begin`, `render.frame`, `render.finish`, `render.end`),
ElementNote draws each page into a video, and the mod hands those videos to
OrbitRender to lay over the finished video. The in-game pages hide meanwhile.

## Checks

Set `ELEMENT_REPO` to the Element checkout. Run `./scripts/run.sh mod-build`,
`./scripts/run.sh ui-check` and on macOS `./scripts/run.sh native-webview-check`.
The Unity preview under `build/ui-preview` uses a simulated IPC reply and a
stand-in for the web layer. The standalone probe runs real WebKit in a test window.
For Windows packages set `ELEMENTNOTE_WINDOWS_WEBVIEW` to the matching DLL.
