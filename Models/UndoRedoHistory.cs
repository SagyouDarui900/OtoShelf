namespace OtoShelf.Models;

public sealed class UndoRedoHistory<T>
{
    private readonly List<T> undoStates = [];
    private readonly List<T> redoStates = [];
    private readonly int capacity;

    public UndoRedoHistory(int capacity = 30)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        this.capacity = capacity;
    }

    public bool CanUndo => undoStates.Count > 0;
    public bool CanRedo => redoStates.Count > 0;

    public void Push(T state)
    {
        AddBounded(undoStates, state);
        redoStates.Clear();
    }

    public bool TryUndo(T currentState, out T previousState)
    {
        if (undoStates.Count == 0)
        {
            previousState = default!;
            return false;
        }

        AddBounded(redoStates, currentState);
        var index = undoStates.Count - 1;
        previousState = undoStates[index];
        undoStates.RemoveAt(index);
        return true;
    }

    public bool TryRedo(T currentState, out T nextState)
    {
        if (redoStates.Count == 0)
        {
            nextState = default!;
            return false;
        }

        AddBounded(undoStates, currentState);
        var index = redoStates.Count - 1;
        nextState = redoStates[index];
        redoStates.RemoveAt(index);
        return true;
    }

    public void Clear()
    {
        undoStates.Clear();
        redoStates.Clear();
    }

    private void AddBounded(List<T> states, T state)
    {
        states.Add(state);
        if (states.Count > capacity)
            states.RemoveAt(0);
    }
}
