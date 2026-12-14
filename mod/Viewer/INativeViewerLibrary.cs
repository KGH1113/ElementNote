using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ElementNoteMod.Viewer;

/// <summary>Resolves exports from a loaded native viewer library.</summary>
internal interface INativeViewerLibrary
{
  IntPtr Symbol(string name);
}
