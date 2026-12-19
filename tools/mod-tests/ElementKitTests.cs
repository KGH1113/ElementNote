using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using AdofaiIpc.Contracts;
using AdofaiIpc.Core;
using Element.Infrastructure.Game.Input;
using ElementKit;
using ElementKit.Settings;
using ElementNoteMod.Ipc;
using ElementNoteMod.Limiter;
using Newtonsoft.Json.Linq;
using static ElementNoteMod.Tests.LimiterTests;

namespace ElementNoteMod.Tests;

internal static class ElementKitTests
{
  // The first part of the suite runs before the optional dependency is loaded.
  [MethodImpl(MethodImplOptions.NoInlining)]
  internal static void Run()
  {
    var session = new KeyLimiterSession(new KeyLimiterKeyResolver());
    int changes = 0;
    var endpoint = new KeyLimiterEndpoint(session, () => { changes++; return true; });
    const string channel = ElementNoteIpcChannel.Namespace;
    var runtime = LocalRuntime();
    using var registration = runtime.RegisterFeature(
      new FeatureDescription(channel, "1.6.0", ElementNoteIpcChannel.ProtocolMajor),
      builder =>
      {
        endpoint.AddCommands(builder);
        builder.OnClientAttached(endpoint.OnPeerAttached);
        builder.OnClientDetached(endpoint.OnPeerDetached);
      });
    endpoint.Attach(registration);
    registration.MarkReady();
    using var messages = new BlockingCollection<LocalMessage>();
    using var client = runtime.CreateLocalPeer("test");
    client.Message += messages.Add;
    JObject Next(string correlation = null)
    {
      string expected = correlation == null ? "key-limiter.state.changed" : "key-limiter.profile.applied";
      while (messages.TryTake(out var m, 3000))
      {
        if (m.Name == "command.failed" || m.Name == "command.rejected")
          throw new InvalidOperationException(m.Json);
        if (m.Name == expected && m.CorrelationId == correlation)
          return JObject.Parse(m.Json);
      }
      throw new TimeoutException(expected);
    }

    Publish(WithOption(true));
    using (new ElementLimiterWatch(endpoint.SetElementEnabled))
    {
      client.Subscribe(channel);
      Check(!Kit.Current.KeyLimiter.Active && (bool)Next()["elementEnabled"], "priority with an empty viewer");
      string id = client.SendCommand(channel, "key-limiter.profile.set", Profile());
      Check((bool)Next(id)["elementEnabled"] && !session.Current.Enabled, "blocked reply");
      Publish(WithOption(true));
      Check(changes == 1, "a change in other settings does not reapply keys");
      Publish(WithOption(false));
      Check(!(bool)Next()["elementEnabled"], "Element switched off");
      id = client.SendCommand(channel, "key-limiter.profile.set", Profile("S", 2));
      Check((bool)Next(id)["enabled"] && session.Current.Enabled, "fresh profile accepted");
      Publish(WithOption(true));
      Check((bool)Next()["elementEnabled"] && !session.Current.Enabled, "Element switched on");
      Publish(null);
      Check(!(bool)Next()["elementEnabled"] && changes == 5, "Element unloaded");
    }
    Publish(WithOption(true));
    Check(!session.ElementEnabled && changes == 5, "unsubscribed");
    Publish(null);
    Console.WriteLine("Checked Kit.Changed through the bundled IPC runtime with a local peer.");
  }

  // Use the router bundled with the mod, without a listener or a running game.
  internal static IIpcRuntime LocalRuntime()
  {
    Action<Action> dispatch = action => action();
    var registry = new IpcRegistry(dispatch);
    var router = typeof(IpcRegistry).Assembly.GetType("AdofaiIpc.Runtime.RoutedRuntime", throwOnError: true);
    return (IIpcRuntime)Activator.CreateInstance(router,
      BindingFlags.Instance | BindingFlags.NonPublic, null,
      new object[] { registry, new RuntimeInfo("2.1.0", 1, 3), dispatch, (Func<bool>)(() => true) }, null);
  }

  // Only Element can normally construct or publish a snapshot. Exercise the
  // compiled API here without granting the mod write access to ElementKit.
  private static CurrentElement WithOption(bool enabled)
  {
    var settings = (ElementSettings)Activator.CreateInstance(typeof(ElementSettings), nonPublic: true);
    typeof(ElementSettings).GetProperty(nameof(settings.KeyViewerOnlyInput)).SetValue(settings, enabled);
    var state = (CurrentElement)Activator.CreateInstance(typeof(CurrentElement),
      BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { null, default(KeyLimiterState) }, null);
    typeof(CurrentElement).GetProperty(nameof(state.Settings)).SetValue(state, settings);
    return state;
  }

  private static void Publish(CurrentElement state) =>
    typeof(Kit).GetMethod("Publish", BindingFlags.NonPublic | BindingFlags.Static)
      .Invoke(null, new object[] { state, null });
}
