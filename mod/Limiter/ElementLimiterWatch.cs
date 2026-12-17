using System;
using System.Runtime.CompilerServices;
using ElementKit;

namespace ElementNoteMod.Limiter;

/// <summary>Keep the optional Kit dependency out of the standalone mod's startup path.</summary>
internal sealed class ElementLimiterWatch : IDisposable
{
  private readonly Action<bool> _set;

  [MethodImpl(MethodImplOptions.NoInlining)]
  public ElementLimiterWatch(Action<bool> set)
  {
    _set = set;
    Read();
    Kit.Changed += Read;
  }

  // The option owns the decision even while an empty viewer uses ADOFAI's keys.
  private void Read() => _set(Kit.Current?.Settings.KeyViewerOnlyInput == true);

  public void Dispose() => Kit.Changed -= Read;
}
