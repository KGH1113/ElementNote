using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Element.Infrastructure.Game.Input;
using ElementNoteMod.Limiter;
using Newtonsoft.Json;
using SkyHook;
using UnityEngine;

namespace ElementNoteMod.Tests;

// Exercise the compiled mod with the game's key mapper, without starting Unity.
internal static class LimiterTests
{
  internal static void Check(bool ok, string message)
  {
    if (!ok)
      throw new InvalidOperationException(message);
  }

  internal static string Profile(string key = "A", long revision = 1, bool enabled = true) =>
    JsonConvert.SerializeObject(new
    {
      schemaVersion = 2,
      source = "element-note",
      clientVersion = "1.6.0",
      sessionId = "one",
      revision,
      enabled,
      profile = new { id = "dual:4:foot", name = "4K + Pedal" },
      keys = new[] { key, key.ToLowerInvariant(), "not-a-real-key" },
      excludedGhostKeys = new[] { "Z", key },
    });

  private static void Main()
  {
    // Outside Unity, give the mapper the game's native lookup table explicitly.
    // Only translate key labels. Never start a keyboard hook.
    string managed = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
      .Single(a => a.Key == "GameManaged").Value;
    string native = Path.GetFullPath(Path.Combine(managed, OperatingSystem.IsMacOS()
      ? "../../../PlugIns/skyhook.bundle"
      : "../Plugins/x86_64/skyhook.dll"));
    if (File.Exists(native))
      NativeLibrary.SetDllImportResolver(typeof(SkyHookKeyMapper).Assembly,
        (name, _, _) => name == "skyhook" ? NativeLibrary.Load(native) : IntPtr.Zero);
    var session = new KeyLimiterSession(new KeyLimiterKeyResolver());
    int applications = 0;
    var endpoint = new KeyLimiterEndpoint(session, () => { applications++; return true; });
    var client = new LimiterClient(endpoint, "first");
    Check(!client.ElementEnabled && !session.Current.Enabled, "initially available");
    var reply = client.Set(Profile());
    Check((bool)reply["enabled"] && (bool)reply["applied"] && !(bool)reply["elementEnabled"], "standalone");
    Check(reply["supportedKeys"].Count() == 1 && reply["unsupportedKeys"].Count() == 1, "deduplicated");
    Check(session.Current.Allows(KeyCode.A) && !session.Current.Allows(KeyCode.Z), "no ghost veto or grant");
    if (File.Exists(native))
    {
      Check(session.Current.AllowsAsync(OperatingSystem.IsMacOS() ? (ushort)4 : (ushort)65), "async A");
      Console.WriteLine("Checked asynchronous key mapping with the game's SkyHook library.");
    }
    else
      Console.WriteLine("No native SkyHook in this checkout. Checked Unity key mapping only.");
    var active = session.Current;
    Check((string)client.Set(Profile())["reason"] == "duplicate" && session.Current == active, "deduplication");
    client.Set(Profile("S", 2));
    client.Rejected(Profile(), "stale_revision");
    client.Rejected("{ broken", "invalid_profile");
    client.Rejected(Profile().Replace("\"schemaVersion\":2", "\"schemaVersion\":1"), "invalid_profile");
    client.Rejected(Profile().Replace("\"enabled\":true,", ""), "invalid_profile");
    try
    {
      client.Set(Profile("D", 3), new CancellationToken(true));
      throw new InvalidOperationException("accepted a cancelled command");
    }
    catch (OperationCanceledException) { }
    Check(session.Current.Allows(KeyCode.S) && !session.Current.Allows(KeyCode.A), "invalid commands preserve keys");

    endpoint.SetElementEnabled(true);
    Check(!session.Current.Enabled && client.ElementEnabled, "Element immediately takes over");
    int before = applications;
    endpoint.SetElementEnabled(true);
    reply = client.Set(Profile("D", 3));
    Check((bool)reply["elementEnabled"] && !(bool)reply["enabled"] && !(bool)reply["applied"], "late request");
    Check(applications == before && !session.Current.Enabled, "blocked application");
    endpoint.SetElementEnabled(false);
    Check(!client.ElementEnabled && !session.Current.Enabled, "never replay stale keys");
    Check((bool)client.Set(Profile("S", 2))["applied"], "same revision can resume");
    client.Set(Profile("D", 3));
    Check(session.Current.Allows(KeyCode.D) && !session.Current.Allows(KeyCode.S), "tab changed");

    var newer = new LimiterClient(endpoint, "second");
    newer.Rejected("null", "invalid_profile");
    Check(session.Current.Allows(KeyCode.D), "no takeover by an invalid client");
    newer.Set(Profile("F"));
    client.Rejected(Profile("G", 4), "profile_owned_by_another_app");
    endpoint.OnPeerDetached(client);
    Check(session.Current.Allows(KeyCode.F) && !session.Current.Allows(KeyCode.G), "stale detach");
    newer.Set(Profile("not-a-real-key", 2));
    Check(!session.Current.Enabled, "empty supported set");
    newer.Set(Profile("A", 3, false));
    Check(!session.Current.Enabled && !session.Current.Allows(KeyCode.A), "app switched off");
    newer.Set(Profile("A", 4));
    endpoint.OnPeerDetached(newer);
    Check(!session.Current.Enabled, "disconnect");
    endpoint.SetElementEnabled(true);
    var third = new LimiterClient(endpoint, "third");
    Check(third.ElementEnabled && (bool)third.Set(Profile())["elementEnabled"], "connection during priority");
    endpoint.SetElementEnabled(false);
    third.Set(Profile());
    endpoint.Attach(null);
    Check(!session.Current.Enabled, "shutdown");
    Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name is "Element" or "ElementKit"),
      "standalone limiter loaded Element");
    ElementKitTests.Run();
    ProfileTests.Run();
    Console.WriteLine("LIMITER_TESTS_OK standalone, ElementKit, priority, switching, cancellation, reconnect and shutdown");
    RenderTests.Run();
    ReplayTests.Run();
    Console.WriteLine("RENDER_TESTS_OK placement, crop, replies, session, TUFReplay provider and element-note render");
    UpdateTests.Run();
  }
}
