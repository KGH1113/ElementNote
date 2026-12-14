using System;
using System.Collections.Generic;
using UnityEngine;

namespace ElementNoteMod.Viewer;

/// <summary>
/// Element's glyphs can sit behind editor panels. Both hosts use even-odd masks,
/// so leave each pixel out once, including where two cutouts overlap.
/// </summary>
internal sealed class CoverBuffer
{
  private readonly List<Rect> _cuts = new();
  public double[] Values { get; private set; } = Array.Empty<double>();

  public int Write(IReadOnlyList<Rect> covers, int width, int height)
  {
    _cuts.Clear();
    for (int i = 0; i < covers.Count; i++)
    {
      Rect r = covers[i];
      if (r.width <= 0 || r.height <= 0)
        continue;
      // Keep the incoming rectangle whole and trim the pieces under it.
      for (int j = _cuts.Count - 1; j >= 0; j--)
      {
        Rect p = _cuts[j];
        if (!r.Overlaps(p))
          continue;
        _cuts[j] = _cuts[_cuts.Count - 1];
        _cuts.RemoveAt(_cuts.Count - 1);
        float top = Math.Max(p.yMin, r.yMin), bottom = Math.Min(p.yMax, r.yMax);
        Add(p.xMin, p.yMin, p.xMax, top);
        Add(p.xMin, bottom, p.xMax, p.yMax);
        Add(p.xMin, top, r.xMin, bottom);
        Add(r.xMax, top, p.xMax, bottom);
      }
      _cuts.Add(r);
    }
    if (Values.Length < _cuts.Count * 4)
      Values = new double[_cuts.Count * 4];
    for (int i = 0; i < _cuts.Count; i++)
    {
      Rect r = _cuts[i];
      Values[i * 4] = r.x / width;
      Values[i * 4 + 1] = r.y / height;
      Values[i * 4 + 2] = r.width / width;
      Values[i * 4 + 3] = r.height / height;
    }
    return _cuts.Count;
  }

  private void Add(float left, float top, float right, float bottom)
  {
    if (left < right && top < bottom)
      _cuts.Add(Rect.MinMaxRect(left, top, right, bottom));
  }
}
