using System;
using System.Linq;
using System.Reflection;
using UnityModManagerNet;

namespace ElementNoteMod.Updates;

/// <summary>
/// UMM starts the launcher, so its entry for this mod names the launcher's
/// assembly. Element looks for a mod's overlay elements in the assembly the
/// entry names and wouldn't find the key viewers there, so the entry is
/// pointed at the version the launcher started.
/// </summary>
internal static class ModEntryAssembly
{
  public static void Use(UnityModManager.ModEntry mod, Assembly started, Action<string> warn)
  {
    if (mod.Assembly == started)
      return;
    // The field behind ModEntry.Assembly, which has no setter: the only one of its type.
    FieldInfo field = typeof(UnityModManager.ModEntry)
      .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
      .FirstOrDefault(candidate => candidate.FieldType == typeof(Assembly));
    field?.SetValue(mod, started);
    if (mod.Assembly != started)
      warn("This UnityModManager doesn't let Element find the key viewers. Update UnityModManager to show them in the game.");
  }
}
