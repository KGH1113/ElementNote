using System;
using System.Runtime.CompilerServices;
using ElementKit;

namespace ElementNoteMod.Profiles;

/// <summary>Keep the optional Kit dependency out of the standalone mod's startup path.</summary>
internal sealed class ElementProfileWatch : IDisposable
{
  private readonly IDisposable _watch;

  /// <summary>Calls <paramref name="set"/> with Element's profile in use: now, on each switch
  /// or rename, and with nulls as Element stops. Game thread.</summary>
  [MethodImpl(MethodImplOptions.NoInlining)]
  public ElementProfileWatch(Action<string, string> set) =>
    _watch = Kit.Watch(e => e.Profile, (_, profile) => set(profile?.Id, profile?.Name));

  public void Dispose() => _watch.Dispose();
}
