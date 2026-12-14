using System;

namespace ElementNoteMod.Viewer;

[Serializable]
public sealed class ViewerSettings
{
  // Saved with this copy of the viewer. Hand is the default.
  public int Limb;

  /// <summary>
  /// The Scale of the ElementNote viewer Element used to draw, when Element
  /// moved it here; 0 once ElementNoteMod has turned it into this element's scale.
  /// </summary>
  public float LegacyScale;
}
