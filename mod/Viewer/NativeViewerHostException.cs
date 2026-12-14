using System;

namespace ElementNoteMod.Viewer;

internal sealed class NativeViewerHostException : Exception
{
  public NativeViewerStatus Status { get; }

  public NativeViewerHostException(NativeViewerStatus status, string message)
    : base(message) => Status = status;
}
