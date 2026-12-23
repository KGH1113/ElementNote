using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityModManagerNet;

namespace ElementNoteMod.UpdateCheck;

/// <summary>
/// One start of the game as far as UnityModManager goes, on Unity's own Mono:
/// UMM's real ModEntry reads and loads every mod in a scratch Mods folder.
/// Nothing of Unity or the game runs.
/// </summary>
/// <remarks>
/// <c>Launch.dll &lt;UMM folder&gt; &lt;Managed folder&gt; &lt;Mods folder&gt; [kit=&lt;version&gt;] [element=&lt;report&gt;] [wait=&lt;seconds&gt;]</c>:
/// <c>kit</c> is the ElementKit an Element that loaded first brought,
/// <c>element</c> what that Element reported about its own update, and
/// <c>wait</c> how long the game goes on after the mods loaded.
/// </remarks>
internal static class Launch
{
  private static string[] _folders;

  private static int Main(string[] arguments)
  {
    _folders = arguments.Take(2).ToArray();
    AppDomain.CurrentDomain.AssemblyResolve += Resolve;
    Run(arguments[2], arguments.Skip(3).ToArray());
    return 0;
  }

  private static Assembly Resolve(object sender, ResolveEventArgs asked)
  {
    string file = new AssemblyName(asked.Name).Name + ".dll";
    string path = _folders.Select(folder => Path.Combine(folder, file)).FirstOrDefault(File.Exists);
    return path == null ? null : Assembly.LoadFrom(path);
  }

  private static void Run(string mods, string[] options)
  {
    if (Option(options, "kit") is { } kit)
      LoadElementKit(int.Parse(kit));
    if (Option(options, "element") is { } report)
      AppDomain.CurrentDomain.SetData("Element.UpdateReport", report);

    Stopwatch clock = Stopwatch.StartNew();
    foreach (string folder in Directory.GetDirectories(mods).OrderBy(name => name, StringComparer.Ordinal))
    {
      string file = Path.Combine(folder, "Info.json");
      if (!File.Exists(file))
        continue;
      var info = JObject.Parse(File.ReadAllText(file)).ToObject<UnityModManager.ModInfo>();
      var entry = new UnityModManager.ModEntry(info, folder + Path.DirectorySeparatorChar);
      UnityModManager.modEntries.Add(entry);
      bool loaded = entry.Load();
      Print("STARTED", new JObject
      {
        ["loaded"] = loaded,
        ["version"] = info.Version,
        ["name"] = info.DisplayName,
        ["assembly"] = entry.Assembly?.GetName().Name,
        ["folder"] = AppDomain.CurrentDomain.GetData("ElementNoteMod.StandIn") as string,
        ["milliseconds"] = clock.ElapsedMilliseconds,
        ["report"] = Report(info.Id),
      });
    }
    Thread.Sleep(TimeSpan.FromSeconds(double.Parse(Option(options, "wait") ?? "0")));
    Print("CLOSED", new JObject { ["report"] = Report("ElementNoteMod") });
  }

  private static JToken Report(string mod) =>
    AppDomain.CurrentDomain.GetData(mod + ".UpdateReport") is string json ? JToken.Parse(json) : JValue.CreateNull();

  private static void Print(string what, JObject value) => Console.WriteLine(what + " " + value.ToString(Formatting.None));

  private static string Option(string[] options, string name) =>
    options.FirstOrDefault(option => option.StartsWith(name + "=", StringComparison.Ordinal))?.Substring(name.Length + 1);

  // Element's ElementKit, as far as the updater looks at it.
  private static void LoadElementKit(int version)
  {
    TypeBuilder kit = AssemblyBuilder
      .DefineDynamicAssembly(new AssemblyName("ElementKit"), AssemblyBuilderAccess.Run)
      .DefineDynamicModule("ElementKit")
      .DefineType("ElementKit.Kit", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
    kit.DefineField("ApiVersion", typeof(int), FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal)
      .SetConstant(version);
    kit.CreateType();
  }
}
