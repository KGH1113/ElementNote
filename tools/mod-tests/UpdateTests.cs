using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Element.Updates;
using ElementNoteMod.Ipc;
using ElementNoteMod.Updates;
using Newtonsoft.Json.Linq;
using UnityModManagerNet;
using static ElementNoteMod.Tests.LimiterTests;

namespace ElementNoteMod.Tests;

/// <summary>
/// What the mod does as one version among others: Element still finds its key
/// viewers behind the launcher, its IPC files reach the mod root, the settings
/// panel says what happened to updates, and the scripts lay the mod out the way
/// the launcher reads it. tools/update-check runs the launcher and updater themselves.
/// </summary>
internal static class UpdateTests
{
  internal static void Run()
  {
    string root = Path.Combine(Path.GetTempPath(), "elementnote-updates-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
      NamesTheModInItsEntry();
      PublishesTheIpcFiles(Path.Combine(root, "ipc"));
      KeepsTheSwitch(Path.Combine(root, "switch"));
      SaysWhatHappened();
      IsLaidOutAsTheLauncherReadsIt(root);
    }
    finally
    {
      Directory.Delete(root, true);
    }
    Console.WriteLine("Checked the mod behind its launcher: its entry, IPC files, update switch, messages and layout.");
  }

  // UMM's entry says which assembly it started; Element looks for the key viewers in that one.
  private static void NamesTheModInItsEntry()
  {
    var entry = (UnityModManager.ModEntry)RuntimeHelpers.GetUninitializedObject(typeof(UnityModManager.ModEntry));
    var warnings = new List<string>();
    Assembly mod = typeof(Main).Assembly;
    ModEntryAssembly.Use(entry, mod, warnings.Add);
    Check(entry.Assembly == mod && warnings.Count == 0, "UMM's entry names the mod: " + string.Join(" ", warnings));
    ModEntryAssembly.Use(entry, mod, warnings.Add);
    Check(entry.Assembly == mod && warnings.Count == 0, "a mod UMM started itself is left as it is");
  }

  private static void PublishesTheIpcFiles(string mod)
  {
    string version = Path.Combine(mod, "Runtime", "versions", "1.1.0");
    var warnings = new List<string>();
    Write(Path.Combine(version, "AdofaiIpc.Loader.dll"), "new loader");
    Write(Path.Combine(version, "ipc", "manifest.json"), "same");
    Write(Path.Combine(version, "ElementNoteMod.dll"), "mod");
    Write(Path.Combine(mod, "AdofaiIpc.Loader.dll"), "old loader");
    Write(Path.Combine(mod, "ipc", "manifest.json"), "same");
    DateTime before = File.GetLastWriteTimeUtc(Path.Combine(mod, "ipc", "manifest.json"));
    BundledIpcFiles.PublishToModRoot(version, mod + Path.DirectorySeparatorChar, warnings.Add);
    Check(File.ReadAllText(Path.Combine(mod, "AdofaiIpc.Loader.dll")) == "new loader", "this version's bundle is at the root");
    Check(
      File.GetLastWriteTimeUtc(Path.Combine(mod, "ipc", "manifest.json")) == before,
      "an unchanged file, which another mod may hold, isn't written again"
    );
    Check(!File.Exists(Path.Combine(mod, "ElementNoteMod.dll")) && warnings.Count == 0, "nothing else is copied");
    BundledIpcFiles.PublishToModRoot(mod, mod + Path.DirectorySeparatorChar, warnings.Add);
    Check(warnings.Count == 0, "a mod without a launcher has them there already");
  }

  private static void KeepsTheSwitch(string mod)
  {
    Directory.CreateDirectory(mod);
    var errors = new List<string>();
    var updates = new ModUpdates(mod, (action, _) => errors.Add(action));
    Check(updates.Automatic, "updates are on until the player turns them off");
    updates.Automatic = true;
    Check(!File.Exists(UpdatePreferences.PathFor(mod)), "drawing the panel writes nothing");
    new UpdatePreferences { Source = "http://127.0.0.1:8123/" }.Save(mod);
    updates.Automatic = false;
    UpdatePreferences saved = UpdatePreferences.Load(mod);
    Check(!saved.AutomaticUpdates && saved.Source != null, "the launcher reads the switch, and a test server stays");
    Check(!new ModUpdates(mod, null).Automatic, "the next start knows");
    Check(errors.Count == 0, "without an error");
  }

  private static void SaysWhatHappened()
  {
    var updates = new ModUpdates(Path.GetTempPath(), null);
    Check(updates.Report == null, "no launcher, no report");
    UpdateReport.Of(UpdateOutcomes.NeedsElement, "1.1.0", "1.2.0").Publish();
    Check(updates.Report.Outcome == UpdateOutcomes.NeedsElement && ReferenceEquals(updates.Report, updates.Report), "the panel reads the report once");
    string[] outcomes = typeof(UpdateOutcomes)
      .GetFields(BindingFlags.Public | BindingFlags.Static)
      .Select(field => (string)field.GetRawConstantValue())
      .ToArray();
    string[] errors = typeof(UpdateErrors)
      .GetFields(BindingFlags.Public | BindingFlags.Static)
      .Select(field => (string)field.GetRawConstantValue())
      .ToArray();
    foreach (bool korean in new[] { true, false })
    {
      string[] lines = outcomes
        .Where(outcome => outcome != UpdateOutcomes.Error)
        .Select(outcome => Line(UpdateReport.Of(outcome, "1.1.0", "1.2.0"), korean))
        .Concat(errors.Select(error => Line(UpdateReport.Of(UpdateOutcomes.Error, "1.1.0", "1.2.0", error), korean)))
        .Append(UpdateStatusText.For(null, true, korean))
        .Append(UpdateStatusText.For(UpdateReport.Of(UpdateOutcomes.UpToDate, "1.1.0"), false, korean))
        .ToArray();
      Check(lines.All(line => !string.IsNullOrWhiteSpace(line)), "every outcome has its line");
      Check(lines.Distinct().Count() == lines.Length, "and no two are the same: " + string.Join(" | ", lines));
    }
    Check(Line(UpdateReport.Of(UpdateOutcomes.Updated, "1.2.0"), true).Contains("1.2.0"), "an update names its version");
    Check(Line(UpdateReport.Of(UpdateOutcomes.NeedsElement, "1.1.0", "1.2.0"), true).Contains("Element를 업데이트하면 1.2.0"), "a held one says what to do");
  }

  private static string Line(UpdateReport report, bool korean) => UpdateStatusText.For(report, true, korean);

  // scripts/mod-info.mjs writes what the launcher reads.
  private static void IsLaidOutAsTheLauncherReadsIt(string root)
  {
    string repository = typeof(UpdateTests)
      .Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
      .Single(attribute => attribute.Key == "Repository")
      .Value;
    string version = JObject.Parse(File.ReadAllText(Path.Combine(repository, "mod", "Info.json"))).Value<string>("Version");
    JObject Written(string what)
    {
      string file = Path.Combine(root, what + ".json");
      using Process node = Process.Start("node", new[] { Path.Combine(repository, "scripts", "mod-info.mjs"), what, file });
      node.WaitForExit();
      Check(node.ExitCode == 0, "scripts/mod-info.mjs " + what);
      return JObject.Parse(File.ReadAllText(file));
    }
    JObject info = Written("launcher");
    Check(
      info.Value<string>("Id") == ModLayout.ModId
        && info.Value<string>("AssemblyName") == ModLayout.LauncherAssemblyName(version)
        && info.Value<string>("EntryMethod") == ModLayout.LauncherEntry,
      "UMM starts the launcher: " + info
    );
    JObject own = JObject.Parse(File.ReadAllText(Path.Combine(repository, "mod", "Info.json")));
    Check(
      own.Value<string>("AssemblyName") == ModLayout.PayloadAssembly && own.Value<string>("EntryMethod") == ModLayout.PayloadEntry,
      "the launcher starts the mod"
    );
    Check(Written("state").Value<string>("Current") == version, "at this version");
    Check(
      ModIdentity.OldFolders.All(folder => folder is not (Profiles.ProfileKeyViewerFiles.FolderName or "Runtime" or "ipc")),
      "clearing 1.0.0's files away leaves the player's"
    );
  }

  private static void Write(string path, string text)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, text);
  }
}
