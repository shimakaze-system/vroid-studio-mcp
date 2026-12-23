using System;
using System.Collections;
using System.Collections.Generic;

namespace VroidStudioMcp;

/// <summary>Drives a managed iterator (with nested iterators) one step per frame.</summary>
public sealed class CoroutineDriver
{
    private readonly List<IEnumerator> _stack = new();

    public bool Running => _stack.Count > 0;
    public Exception LastError { get; private set; }
    public static Action<string> ErrorLogger { get; set; }

    public void Start(IEnumerator routine)
    {
        DisposeStack();
        LastError = null;
        if (routine != null) _stack.Add(routine);
    }

    public void Tick()
    {
        if (_stack.Count == 0) return;
        var top = _stack[^1];
        bool moved;
        try { moved = top.MoveNext(); }
        catch (Exception e)
        {
            LastError = e;
            ErrorLogger?.Invoke($"coroutine error: {e.Message}");
            DisposeStack();
            return;
        }

        if (moved)
        {
            if (top.Current is IEnumerator nested) _stack.Add(nested);
        }
        else
        {
            _stack.RemoveAt(_stack.Count - 1);
            SafeDispose(top);
        }
    }

    private void DisposeStack()
    {
        for (int i = _stack.Count - 1; i >= 0; i--)
            SafeDispose(_stack[i]);
        _stack.Clear();
    }

    private static void SafeDispose(IEnumerator enumerator)
    {
        if (enumerator is IDisposable d)
        {
            try { d.Dispose(); } catch { }
        }
    }
}
