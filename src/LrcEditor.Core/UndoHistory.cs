// Undo and redo stacks of whole states. The current state sits between them, and a new state cuts off the redo stack.
namespace LrcEditor.Core;

/// <summary>Keeps the states before and after the current one.</summary>
public sealed class UndoHistory<T>
{
    private readonly LinkedList<T> _undo = [];
    private readonly Stack<T> _redo = [];
    private readonly int _capacity;
    private readonly Func<T, T, bool> _same;
    private object? _group;

    /// <summary>
    /// Starts at <paramref name="initial"/>. <paramref name="same"/> decides when a recorded state is no change. At
    /// most <paramref name="capacity"/> undo steps stay; the oldest goes first.
    /// </summary>
    public UndoHistory(T initial, int capacity, Func<T, T, bool> same)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Current = initial;
        _capacity = capacity;
        _same = same;
    }

    public T Current { get; private set; }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// Makes state the current state. The old state becomes an undo step, and the redo steps go. Records in a row with
    /// an equal group become one step.
    /// </summary>
    public void Record(T state, object? group = null)
    {
        if (_same(state, Current)) return;
        var joins = group is not null && group.Equals(_group);
        _group = group;
        if (joins)
        {
            Current = state;
            // A group that ends where it started is no change.
            if (_undo.Last is { } last && _same(last.Value, state))
            {
                _undo.RemoveLast();
                _group = null;
            }
            return;
        }
        _undo.AddLast(Current);
        if (_undo.Count > _capacity) _undo.RemoveFirst();
        _redo.Clear();
        Current = state;
    }

    /// <summary>Goes back one step and returns the new current state. With no step, it returns Current.</summary>
    public T Undo()
    {
        if (_undo.Last is not { } last) return Current;
        _group = null;
        _undo.RemoveLast();
        _redo.Push(Current);
        Current = last.Value;
        return Current;
    }

    /// <summary>Goes forward one step and returns the new current state. With no step, it returns Current.</summary>
    public T Redo()
    {
        if (!_redo.TryPop(out var next)) return Current;
        _group = null;
        _undo.AddLast(Current);
        Current = next;
        return Current;
    }

    /// <summary>Starts again from state, with no undo or redo steps.</summary>
    public void Reset(T state)
    {
        _group = null;
        _undo.Clear();
        _redo.Clear();
        Current = state;
    }

    /// <summary>
    /// Changes every state, for a value that arrives late but counts from the start. It adds no step.
    /// </summary>
    public void Transform(Func<T, T> change)
    {
        for (var node = _undo.First; node is not null; node = node.Next) node.Value = change(node.Value);
        T[] redo = [.. _redo.Reverse().Select(change)];
        _redo.Clear();
        foreach (var state in redo) _redo.Push(state);
        Current = change(Current);
    }
}
