using System;
using System.Runtime.CompilerServices;
using ElementKit;

namespace ElementNoteMod.Limiter;

/// <summary>Keep the optional Kit dependency out of the standalone mod's startup path.</summary>
internal sealed class ElementLimiterWatch : IDisposable
{
  private readonly IDisposable _watch;

  // The option owns the decision even while an empty viewer uses ADOFAI's keys.
  // Off until Element is ready, and again once it stops.
  [MethodImpl(MethodImplOptions.NoInlining)]
  public ElementLimiterWatch(Action<bool> set) =>
    _watch = Kit.Watch(e => e.Settings.KeyViewerOnlyInput, (_, on) => set(on));

  public void Dispose() => _watch.Dispose();
}
