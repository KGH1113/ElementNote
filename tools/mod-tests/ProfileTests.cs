using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AdofaiIpc.Contracts;
using ElementKit;
using ElementNoteMod.Ipc;
using ElementNoteMod.Profiles;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static ElementNoteMod.Tests.LimiterTests;

namespace ElementNoteMod.Tests;

/// <summary>
/// Each Element profile's key viewers, with a local ElementNote that keeps one set on
/// screen the way the app does: it saves the screen to the file it is given, loads the
/// file it is given, and says whose key viewers it shows.
/// </summary>
internal static class ProfileTests
{
  private const string Channel = ElementNoteIpcChannel.Namespace;

  internal static void Run()
  {
    string root = Path.Combine(Path.GetTempPath(), "elementnote-profiles-" + Guid.NewGuid().ToString("N"));
    string mod = Path.Combine(root, "Mods", "ElementNoteMod");
    string own = Path.Combine(mod, ProfileKeyViewerFiles.FolderName);
    string left = Path.Combine(root, "Mods", "Element", "Profiles");
    Directory.CreateDirectory(own);
    Directory.CreateDirectory(left);
    try
    {
      Swaps(mod, own, left);
      FollowsElement();
    }
    finally
    {
      Directory.Delete(root, true);
    }
    Console.WriteLine("Checked each Element profile's key viewers through element-note with a local ElementNote peer.");
  }

  private static void Swaps(string mod, string own, string left)
  {
    var warnings = new List<string>();
    var profiles = new ProfileKeyViewers(
      mod,
      () => false,
      (what, error) => throw new InvalidOperationException(what, error),
      warnings.Add
    );
    ProfileKeyViewerIpc endpoint = profiles.Endpoint;
    IIpcRuntime runtime = ElementKitTests.LocalRuntime();
    using IFeatureRegistration registration = runtime.RegisterFeature(
      new FeatureDescription(Channel, "1.6.0", ElementNoteIpcChannel.ProtocolMajor),
      builder =>
      {
        endpoint.AddCommands(builder);
        builder.OnClientAttached(endpoint.OnPeerAttached);
        builder.OnClientDetached(endpoint.OnPeerDetached);
        builder.OnEvent(endpoint.OnPeerEvent);
      }
    );
    endpoint.Attach(registration);
    registration.MarkReady();
    using var inbox = new BlockingCollection<LocalMessage>();
    using ILocalPeer app = runtime.CreateLocalPeer("app");
    app.Message += inbox.Add;
    app.Subscribe(Channel);

    string screen = "A";
    string owner = "a1";
    string Mine(string id) => Path.Combine(own, id + ".json");
    // The swap the mod asks for next, answered as ElementNote would; null when none comes.
    JObject Answer(Func<JObject, object> reply = null)
    {
      for (int i = 0; i < 50; i++)
      {
        profiles.Tick();
        if (!inbox.TryTake(out LocalMessage message, 10) || message.Name != ProfileKeyViewerIpc.SwapCommand)
          continue;
        JObject swap = JObject.Parse(message.Json);
        object result = reply?.Invoke(swap);
        if (result == null)
        {
          if ((string)swap["save"] is { } save)
            File.WriteAllText(save, screen);
          if ((string)swap["load"]["kind"] == "file")
            screen = File.ReadAllText((string)swap["load"]["path"]);
          owner = (string)swap["owner"];
          result = new { ok = true, owner };
        }
        app.SendEvent(Channel, ProfileKeyViewerIpc.SwapResultEvent, JsonConvert.SerializeObject(result), message.Id);
        for (int j = 0; j < 3; j++)
          profiles.Tick();
        return swap;
      }
      return null;
    }
    void Connect() =>
      app.SendEvent(Channel, ProfileKeyViewerIpc.AvailableEvent, JsonConvert.SerializeObject(new { protocolVersion = 1, owner }));

    Connect();
    Check(endpoint.Connected && endpoint.Owner == "a1", "ElementNote said whose key viewers it shows");
    Check(Answer() == null, "nothing to swap before Element says its profile");

    File.WriteAllText(Mine("a1"), "stale");
    profiles.Use("a1", "First");
    Check(Answer() == null && !File.Exists(Mine("a1")), "the profile on screen keeps no file");

    profiles.Use("b2", "Second");
    JObject swapped = Answer();
    Check((string)swapped["save"] == Mine("a1") && (string)swapped["load"]["kind"] == "keep", "a new profile keeps the screen");
    Check((string)swapped["owner"] == "b2" && (string)swapped["expected"] == "a1", "the swap names both profiles");
    Check(File.ReadAllText(Mine("a1")) == "A" && screen == "A", "the first profile's key viewers wait in its file");

    screen = "B";
    profiles.Use("a1", "First");
    swapped = Answer();
    Check((string)swapped["load"]["path"] == Mine("a1") && screen == "A", "back to the first profile's own");
    Check(File.ReadAllText(Mine("b2")) == "B" && !File.Exists(Mine("a1")), "the shown file is gone, the other waits");

    File.WriteAllText(Path.Combine(left, "c3.json"), "C");
    profiles.Use("c3", "Third");
    swapped = Answer();
    Check(screen == "C" && !File.Exists(Path.Combine(left, "c3.json")), "a file Element left behind moves here");
    Check(!File.Exists(Mine("c3")) && File.ReadAllText(Mine("a1")) == "A", "and is shown like any other");

    profiles.Use("b2", "Second");
    swapped = Answer(_ => new { ok = false, code = "key-viewers-owner-changed", owner = "zz" });
    Check(swapped != null && endpoint.Owner == "zz", "ElementNote showed someone else's");
    swapped = Answer();
    Check((string)swapped["expected"] == "zz" && (string)swapped["save"] == Mine("zz"), "planned again on whose it said");
    Check(screen == "B" && warnings.Count == 0, "quietly");

    profiles.Use("a1", "First");
    Answer(_ => new { ok = false, code = "key-viewers-failed", message = "disk full", owner });
    Check(warnings.Count == 2 && warnings[1].Contains("'First'"), "a failure goes to the game's log: " + string.Join(" | ", warnings));
    Check(Answer() == null, "and waits for the next profile or connection");

    owner = null;
    Connect();
    swapped = Answer();
    string backup = (string)swapped["save"];
    Check(backup.StartsWith(Path.Combine(own, "Backups", "KeyViewers-")), "key viewers of nobody go to Backups");
    Check(screen == "A" && File.ReadAllText(backup) == "B", "and the profile in use shows its own");

    profiles.Use(null, null);
    owner = "q";
    Connect();
    Check(Answer() == null, "without Element nothing swaps");

    app.Dispose();
    Check(!endpoint.Connected && endpoint.Owner == null, "ElementNote left");
    profiles.Dispose();
    endpoint.Attach(null);
  }

  private static void FollowsElement()
  {
    var seen = new List<string>();
    CurrentProfile one = Profile("p1", "One");
    Publish(State(one));
    using (new ElementProfileWatch((id, name) => seen.Add(id + ":" + name)))
    {
      // Element keeps the same profile object while the profile stays.
      Publish(State(one));
      Publish(State(Profile("p2", "Two")));
      Publish(null);
    }
    Publish(State(Profile("p3", "Three")));
    Publish(null);
    Check(seen.SequenceEqual(new[] { "p1:One", "p2:Two", ":" }), "follows Element's profile: " + string.Join(", ", seen));
  }

  private static CurrentProfile Profile(string id, string name) =>
    (CurrentProfile)Activator.CreateInstance(
      typeof(CurrentProfile),
      BindingFlags.Instance | BindingFlags.NonPublic,
      null,
      new object[] { id, name },
      null
    );

  private static CurrentElement State(CurrentProfile profile) =>
    (CurrentElement)Activator.CreateInstance(
      typeof(CurrentElement),
      BindingFlags.Instance | BindingFlags.NonPublic,
      null,
      new object[] { profile, default(KeyLimiterState) },
      null
    );

  private static void Publish(CurrentElement state) =>
    typeof(Kit).GetMethod("Publish", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { state, null });
}
