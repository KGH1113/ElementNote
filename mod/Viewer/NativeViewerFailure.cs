using System;

namespace ElementNoteMod.Viewer;

/// <summary>How the game should react to a <c>mirror.failed</c> code from ElementNote.</summary>
internal readonly struct NativeViewerFailure
{
  public readonly NativeViewerStatus Status;

  /// <summary>Destroy the WebKit host. Only dead page URLs or a broken session need it.</summary>
  public readonly bool ResetHost;

  /// <summary>Keep the host but hide it until the app reports surfaces again.</summary>
  public readonly bool HideHost;

  /// <summary>
  /// Describe again after a growing pause (<see cref="NativeViewerSession"/> owns the
  /// schedule) instead of <see cref="RetryAfter"/>: the app cannot read what the game
  /// sends, or the game cannot read what the app sent, and repeating at once cannot help.
  /// </summary>
  public readonly bool BackOff;

  /// <summary>Ask again with a fresh session id: the app refused the one in use.</summary>
  public readonly bool NewSession;

  public readonly TimeSpan RetryAfter;

  private NativeViewerFailure(
    NativeViewerStatus status,
    bool resetHost,
    bool hideHost,
    bool backOff,
    TimeSpan retryAfter,
    bool newSession = false
  )
  {
    Status = status;
    ResetHost = resetHost;
    HideHost = hideHost;
    BackOff = backOff;
    NewSession = newSession;
    RetryAfter = retryAfter;
  }

  // Transient codes keep the WebKit host: recreating it reloads both pages and
  // starts a new web content process for a condition that clears in seconds.
  public static NativeViewerFailure From(string code, bool pushSupported)
  {
    TimeSpan idle = pushSupported ? TimeSpan.FromSeconds(30) : TimeSpan.FromSeconds(2);
    return code switch
    {
      "mirror-busy" => new(NativeViewerStatus.Preparing, false, false, false, TimeSpan.FromSeconds(1)),
      "obs-not-ready" => new(NativeViewerStatus.Preparing, false, false, false, TimeSpan.FromSeconds(1)),
      "native-unavailable" => new(NativeViewerStatus.Preparing, false, false, false, TimeSpan.FromSeconds(2)),
      "replay-render-active" => new(NativeViewerStatus.ReplayRendering, false, true, false, idle),
      "obs-required" => new(NativeViewerStatus.ObsModeOff, true, false, false, idle),
      "in-game-disabled" => new(NativeViewerStatus.HiddenInApp, true, false, false, idle),
      "invalid-session" => new(NativeViewerStatus.Incompatible, true, false, true, TimeSpan.Zero, newSession: true),
      _ => new(NativeViewerStatus.Preparing, false, false, false, idle),
    };
  }

  public static NativeViewerFailure Incompatible =>
    new(NativeViewerStatus.Incompatible, true, false, true, TimeSpan.Zero);
}
