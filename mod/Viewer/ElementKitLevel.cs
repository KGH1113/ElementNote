namespace ElementNoteMod.Viewer;

/// <summary>
/// The in-game viewer is an ElementKit overlay element that Element places,
/// scales and lets players switch between hand and foot (Task 9c, see README.md
/// here). Until it lands, this keeps the compile-only ElementKit reference honest:
/// a constant, so nothing touches ElementKit while the game runs.
/// </summary>
internal static class ElementKitLevel
{
  /// <summary>The ElementKit this build was compiled against.</summary>
  public const int CompiledAgainst = ElementKit.Kit.ApiLevel;
}
