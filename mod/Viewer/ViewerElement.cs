using ElementKit;
using ElementUI;
using UnityEngine;
using static ElementKit.EditorParts;
using static ElementUI.UI;

namespace ElementNoteMod.Viewer;

/// <summary>Element owns placement, scaling and undo. The page draws above the game.</summary>
[Element("viewer", "ElementNote 키뷰어", "ElementNote key viewer", Scales = true, ScreenSurface = true)]
public sealed class ViewerElement : OverlayElement<ViewerSettings>
{
  private readonly ViewerPage _page;
  private readonly State<string> _message = new("");
  private ViewerRuntime _runtime;
  private bool _placed;
  private bool _korean;
  private NativeViewerStatus? _status;

  public ViewerElement() => _page = new ViewerPage(this);

  private static string Kind(int limb) => limb == 1 ? "foot" : "hand";

  protected override View Body(ElementContext<ViewerSettings> e)
  {
    Polled<Vector2> size = e.Poll(() => Follow(e));
    return Rectangle().Fill(Color.clear).Frame(width: () => size.Value.x, height: () => size.Value.y);
  }

  private Vector2 Follow(ElementContext<ViewerSettings> e)
  {
    ViewerRuntime runtime = Main.Viewers;
    bool changed = _page.Follow(Kind(e.Settings.Limb), e.ScreenRect, e.Shown, e.Covers);
    // Only placed elements receive screen coordinates. The separate editor preview has none.
    _placed |= e.ScreenRect.width > 0;
    if (_placed && (changed || runtime != _runtime))
      runtime?.Place(_page);
    _runtime = runtime;
    KeepLegacySize(e, runtime);
    NativeViewerStatus status = runtime?.Status ?? NativeViewerStatus.WaitingForApp;
    if (status == NativeViewerStatus.Attached && !_page.Loaded && e.Shown)
      status = NativeViewerStatus.NoViewerTab;
    if (_status != status || _korean != e.Korean)
    {
      _korean = e.Korean;
      _status = status;
      _message.Value = ViewerMessages.For(status, e.Korean);
    }
    return _page.Size;
  }

  // A viewer Element moved from its old ElementNote viewer comes back at the
  // size players saw, worked out once the page and the game view are known,
  // and kept in the layout from then on.
  private void KeepLegacySize(ElementContext<ViewerSettings> e, ViewerRuntime runtime)
  {
    if (e.Settings.LegacyScale <= 0 || e.IsPreview || !_page.Loaded || runtime == null)
      return;
    if (!runtime.TryGetDesktopUnit(out float unit))
      return;
    float scale = LegacyViewerScale.Convert(e.Settings.LegacyScale, unit, Screen.width, Screen.height);
    e.Settings.LegacyScale = 0;
    e.Keep(scale);
  }

  // Everything the viewer has: ElementNote edits its tab, so it has no editing screen.
  // Why the page doesn't show, or what a press did, reads on the status line over Edit key viewer.
  protected override View Toolbar(EditorViewModel<ViewerSettings> vm)
  {
    string open = vm.L("ElementNote에서 이 탭을 열어요", "Open this tab in ElementNote");
    return Bar(
      Grip(),
      Picker("", new[] { vm.L("손", "Hand"), vm.L("발", "Foot") }, Bind(() => vm.Settings.Limb)),
      Edit(vm).Hint(() => _message.Value.Length > 0 ? _message.Value : open),
      Separator(),
      GrowFromButton()
    );
  }

  private View Edit(EditorViewModel<ViewerSettings> vm) =>
    Button(vm.L("키뷰어 편집", "Edit key viewer"), () =>
    {
      KeyViewerEditResult result = Main.Viewers?.Edit(Kind(vm.Settings.Limb)) ?? KeyViewerEditResult.Failed;
      _message.Value = result switch
      {
        KeyViewerEditResult.Opened => "",
        KeyViewerEditResult.AppClosed => vm.L("ElementNote가 열리면 이 탭을 보여요.", "This tab will open when ElementNote connects."),
        KeyViewerEditResult.AppOutdated => vm.L("ElementNote를 업데이트해 주세요.", "Update ElementNote to open this tab."),
        _ => vm.L("탭을 열지 못했어요. ElementNote를 다시 열어 주세요.", "Couldn’t open this tab. Reopen ElementNote.")
      };
    });
}
