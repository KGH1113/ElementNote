using System;
using System.Reflection;
using UnityModManagerNet;

namespace ElementNoteMod;

/// <summary>
/// An Element older than the ElementKit this mod was built against. One from
/// before ElementNote moved out still runs its own ElementNote and the
/// element-note IPC namespace, and none of them can show this mod's viewer, so
/// beside it this mod stays off until Element is updated.
/// </summary>
internal static class OldElement
{
  // Inlined when built: the level of the ElementKit this build compiled against.
  private const int BuiltFor = ElementKit.Kit.ApiLevel;

  public static bool IsRunning()
  {
    UnityModManager.ModEntry element = UnityModManager.FindMod("Element");
    if (element == null || !element.Active)
      return false;
    // Element loads its ElementKit before mods that load after it; reading the
    // loaded one by reflection never binds this mod to it.
    foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
    {
      if (assembly.GetName().Name != "ElementKit")
        continue;
      try
      {
        object level = assembly
          .GetType("ElementKit.Kit")
          ?.GetField("ApiLevel", BindingFlags.Public | BindingFlags.Static)
          ?.GetRawConstantValue();
        return level is not int running || running < BuiltFor;
      }
      catch (Exception)
      {
        return true;
      }
    }
    return false;
  }
}
