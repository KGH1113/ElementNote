using System.IO;
using UnityEngine;

namespace ElementNoteMod.Viewer;

/// <summary>Chooses the native viewer library for the running player.</summary>
internal static class NativeViewerPlatform
{
  public const string MacLibrary = "libElementGameWebView.dylib";
  public const string WindowsLibrary = "ElementGameWebView.dll";

  /// <summary>Platforms where the game can display the native layer.</summary>
  public static bool IsSupported =>
    UnityEngine.Application.platform == RuntimePlatform.OSXPlayer
    || UnityEngine.Application.platform == RuntimePlatform.WindowsPlayer;

  public static GameWebView CreateHost(string versionFolder) =>
    UnityEngine.Application.platform switch
    {
      RuntimePlatform.OSXPlayer or RuntimePlatform.OSXEditor => new GameWebView(
        MacNativeLibrary.Load(Path.Combine(versionFolder, "native", MacLibrary))
      ),
      RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor => new GameWebView(
        WindowsNativeLibrary.Load(Path.Combine(versionFolder, "native", WindowsLibrary))
      ),
      _ => throw new NativeViewerHostException(
        NativeViewerStatus.UnsupportedPlatform,
        "Native viewers are available only on macOS and Windows."
      ),
    };
}
