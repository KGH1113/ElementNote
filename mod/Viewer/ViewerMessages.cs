namespace ElementNoteMod.Viewer;

/// <summary>What to do when a page cannot appear, in the language of the overlay editor.</summary>
internal static class ViewerMessages
{
  public static string For(NativeViewerStatus status, bool korean)
  {
    string L(string ko, string en) => korean ? ko : en;
    return status switch
    {
      NativeViewerStatus.Attached => "",
      NativeViewerStatus.WaitingForApp => L("키뷰어 편집을 눌러 ElementNote를 여세요.", "Choose Edit key viewer to open ElementNote."),
      NativeViewerStatus.HiddenInApp or NativeViewerStatus.ObsModeOff => L("ElementNote 설정에서 ‘얼불춤 안’을 켜세요.", "Turn on Inside ADOFAI in ElementNote settings."),
      NativeViewerStatus.NoViewerTab => L("ElementNote에서 이 키뷰어의 탭을 추가하세요.", "Add a tab for this viewer in ElementNote."),
      NativeViewerStatus.ReplayRendering => L("영상 렌더가 끝나면 다시 보여요.", "The viewer returns when rendering finishes."),
      NativeViewerStatus.ComponentMissing => L("키뷰어 파일이 없어요. ElementNoteMod를 다시 설치하세요.", "Viewer files are missing. Reinstall ElementNoteMod."),
      NativeViewerStatus.WebViewRuntimeMissing => L("Microsoft Edge WebView2 런타임을 설치하세요.", "Install the Microsoft Edge WebView2 Runtime."),
      NativeViewerStatus.UnsupportedPlatform or NativeViewerStatus.UnsupportedSystem => L("macOS 11 또는 Windows 10 이상에서 쓸 수 있어요.", "In-game viewers need macOS 11 or Windows 10 or later."),
      NativeViewerStatus.Incompatible or NativeViewerStatus.HostIncompatible => L("ElementNote와 ElementNoteMod를 업데이트하세요.", "Update ElementNote and ElementNoteMod."),
      NativeViewerStatus.PageUnavailable or NativeViewerStatus.WindowUnavailable => L("키뷰어를 표시하지 못했어요. 다시 연결할게요.", "Couldn’t show the viewer. Reconnecting…"),
      _ => L("ElementNote에 연결하고 있어요.", "Connecting to ElementNote…")
    };
  }
}
