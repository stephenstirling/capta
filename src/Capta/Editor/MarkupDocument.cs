using System.Collections.Immutable;
using System.Numerics;

namespace Capta.Editor;

/// <summary>Everything the editor has done to a capture: the marks, bottom to top, and the crop (null: the whole image).</summary>
public sealed record MarkupState(ImmutableList<Mark> Marks, MarkRect? Crop)
{
    public static readonly MarkupState Empty = new([], null);

    public bool IsEmpty => Marks.IsEmpty && Crop is null;
}

/// <summary>
/// The editor's model for one capture of <see cref="Width"/> × <see cref="Height"/> pixels: the current
/// <see cref="MarkupState"/> with undo and redo. Every change is one step to undo; a drag that moves a mark is
/// committed once when it ends, not once per pointer move.
/// </summary>
public sealed class MarkupDocument(int width, int height)
{
    private readonly Stack<MarkupState> _undo = new();
    private readonly Stack<MarkupState> _redo = new();

    public int Width { get; } = width;
    public int Height { get; } = height;

    public MarkupState State { get; private set; } = MarkupState.Empty;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Raised after every change, undo and redo included.</summary>
    public event Action? Changed;

    /// <summary>The part of the image that is exported: the crop, or the whole image.</summary>
    public (int X, int Y, int Width, int Height) OutputArea =>
        (State.Crop ?? new MarkRect(0, 0, Width, Height)).ToPixels(Width, Height);

    public void Commit(MarkupState next)
    {
        if (next == State) return;
        _undo.Push(State);
        _redo.Clear();
        State = next;
        Changed?.Invoke();
    }

    public void Add(Mark mark) => Commit(State with { Marks = State.Marks.Add(mark) });

    public void Replace(Mark old, Mark updated)
    {
        var index = State.Marks.IndexOf(old);
        if (index >= 0) Commit(State with { Marks = State.Marks.SetItem(index, updated) });
    }

    public void Remove(IEnumerable<Mark> marks)
    {
        var remaining = State.Marks.RemoveRange(marks);
        if (remaining.Count != State.Marks.Count) Commit(State with { Marks = remaining });
    }

    /// <summary>
    /// Crops to <paramref name="area"/>, given in image pixels and kept inside the image (snapped to whole pixels).
    /// An area smaller than 2 × 2 pixels is ignored, so a click with the crop tool does nothing.
    /// </summary>
    public bool CropTo(MarkRect area)
    {
        var (x, y, w, h) = area.ToPixels(Width, Height);
        if (w < 2 || h < 2) return false;
        Commit(State with { Crop = new MarkRect(x, y, w, h) });
        return true;
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        _redo.Push(State);
        State = _undo.Pop();
        Changed?.Invoke();
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Push(State);
        State = _redo.Pop();
        Changed?.Invoke();
    }

    /// <summary>The top-most mark within <paramref name="tolerance"/> pixels of <paramref name="p"/>, or null.</summary>
    public Mark? HitTest(Vector2 p, float tolerance)
    {
        for (var i = State.Marks.Count - 1; i >= 0; i--)
        {
            var mark = State.Marks[i];
            if (mark.Bounds.Inflate(tolerance).Contains(p) && mark.DistanceTo(p) <= tolerance) return mark;
        }
        return null;
    }

    /// <summary>The number a step shows: its place among the steps, from 1.</summary>
    public int StepNumber(StepMark step)
    {
        var n = 0;
        foreach (var mark in State.Marks)
        {
            if (mark is not StepMark s) continue;
            n++;
            if (ReferenceEquals(s, step)) return n;
        }
        return n + 1;
    }

    /// <summary>The number the next step placed will show.</summary>
    public int NextStepNumber => State.Marks.Count(m => m is StepMark) + 1;
}
