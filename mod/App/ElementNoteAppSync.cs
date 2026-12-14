namespace ElementNoteMod.App;

/// <summary>
/// Installs or updates ElementNote once when the mod starts, so players can open
/// it on their own even with auto open off. Opens it then, and again when auto
/// open is switched on; other settings changes do not start the app check again.
/// </summary>
internal sealed class ElementNoteAppSync
{
  private readonly ElementNoteAppLauncher _launcher;
  private bool _checked;
  private bool _autoOpen;

  public ElementNoteAppSync(ElementNoteAppLauncher launcher) => _launcher = launcher;

  public void Apply(bool autoOpen)
  {
    if (autoOpen && !_autoOpen)
      _launcher.OpenIfClosed();
    else if (!_checked)
      _launcher.InstallIfClosed();
    _checked = true;
    _autoOpen = autoOpen;
  }
}
