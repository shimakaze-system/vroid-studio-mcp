using static VroidStudioMcp.Interop;
using static VroidStudioMcp.VroidState;

namespace VroidStudioMcp;

/// <summary>Undo/redo wrapper around EditRootScreen.ViewModel history methods.</summary>
public static class History
{
    public static bool CanUndo()
    {
        if (!_inEdit || _editRootVm == null) return false;
        if (TryInvoke(_editRootVm, "GetCanUndo", out var res, out _) && res is bool b)
        {
            _canUndo = b;
            _historyKnown = true;
            return b;
        }
        return _canUndo;
    }

    public static bool CanRedo()
    {
        if (!_inEdit || _editRootVm == null) return false;
        if (TryInvoke(_editRootVm, "GetCanRedo", out var res, out _) && res is bool b)
        {
            _canRedo = b;
            _historyKnown = true;
            return b;
        }
        return _canRedo;
    }

    public static bool UndoOnce(out string error)
    {
        error = null;
        if (_editRootVm == null) { error = "edit root not captured"; return false; }
        if (!TryInvoke(_editRootVm, "Undo", out _, out error)) return false;
        return true;
    }

    public static bool RedoOnce(out string error)
    {
        error = null;
        if (_editRootVm == null) { error = "edit root not captured"; return false; }
        if (!TryInvoke(_editRootVm, "Redo", out _, out error)) return false;
        return true;
    }
}
