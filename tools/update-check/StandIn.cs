using System;
using System.IO;
using ElementNoteMod.Ipc;
using ElementNoteMod.Updates;
using UnityModManagerNet;

namespace ElementNoteMod;

/// <summary>
/// Stands in for the mod itself, which needs Unity: the launcher and the
/// updater around it are the real ones, and so is what the mod does first.
/// A <c>start.txt</c> in its version folder makes it fail the way it says.
/// </summary>
public static class Main
{
  public static bool Load(UnityModManager.ModEntry mod)
  {
    string folder = Path.GetDirectoryName(typeof(Main).Assembly.Location);
    string start = Path.Combine(folder, "start.txt");
    switch (File.Exists(start) ? File.ReadAllText(start) : "")
    {
      case "throws":
        throw new InvalidOperationException("This version doesn't start.");
      case "refuses":
        return false;
    }
    ModEntryAssembly.Use(mod, typeof(Main).Assembly, Console.WriteLine);
    BundledIpcFiles.PublishToModRoot(folder, mod.Path, Console.WriteLine);
    AppDomain.CurrentDomain.SetData("ElementNoteMod.StandIn", Path.GetFileName(folder));
    return true;
  }
}
