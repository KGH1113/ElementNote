# In-game viewer (Task 9c)

Not built yet. This folder is where ElementNote's viewer joins Element's overlay:

- An ElementKit overlay element (`[Element(..., ScreenSurface = true, Scales = true)]`) whose `Body`
  only holds the space. Element places and scales it in its overlay editor; the element toolbar
  switches hand and foot and opens the viewer's tab in ElementNote ("Edit key viewer").
- The web layer from `native/game-webview` (`libElementGameWebView.dylib`, `ElementGameWebView.dll`)
  draws ElementNote's viewer page at the element's `ElementContext.ScreenRect`, shown while
  `ElementContext.Shown`, and cut around `ElementContext.Covers`.
- An `IElementNoteIpcEndpoint` on `Ipc/ElementNoteIpcChannel` that carries what Element's
  `NativeViewerIpcEndpoint` carries today (viewer URLs, sizes, edit requests). ElementNote's
  `NativeViewerIpcCoordinator` already talks on the `element-note` namespace.
- ElementNoteMod opens ElementNote's window for editing through `App/IElementNoteAppFocus`.

The code to move comes from Element's `Element/Infrastructure/ElementNote/Viewers/`.
