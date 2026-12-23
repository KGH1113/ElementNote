using System;
using Element.Updates;

namespace ElementNoteMod.Updates;

/// <summary>
/// Automatic updates as the settings panel shows them: the switch the launcher
/// reads at the next start, and what the launcher and the updater did at this one.
/// </summary>
internal sealed class ModUpdates
{
  private readonly string _modRoot;
  private readonly Action<string, Exception> _logError;
  private bool _automatic;
  private string _reportJson;
  private UpdateReport _report;

  public ModUpdates(string modRoot, Action<string, Exception> logError)
  {
    _modRoot = modRoot;
    _logError = logError;
    _automatic = UpdatePreferences.Load(modRoot).AutomaticUpdates;
  }

  /// <summary>Takes effect the next time the game starts.</summary>
  public bool Automatic
  {
    get => _automatic;
    set
    {
      if (value == _automatic)
        return;
      try
      {
        UpdatePreferences preferences = UpdatePreferences.Load(_modRoot);
        preferences.AutomaticUpdates = value;
        preferences.Save(_modRoot);
        _automatic = value;
      }
      catch (Exception exception)
      {
        _logError("Save the update setting", exception);
      }
    }
  }

  /// <summary>What happened to updates this start; null when UMM loaded the mod without its launcher.</summary>
  public UpdateReport Report
  {
    get
    {
      // The panel asks every frame; an unchanged report is the same string.
      string json = UpdateReport.CurrentJson();
      if (!ReferenceEquals(json, _reportJson))
      {
        _reportJson = json;
        _report = UpdateReport.Parse(json);
      }
      return _report;
    }
  }
}
