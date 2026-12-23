using System;
using System.Threading;

namespace VroidStudioMcp;

using static VroidStudioMcp.Interop;

/// <summary>Captured engine objects, readiness and change-synchronisation signals.</summary>
public static class VroidState
{
    internal static object _cameraController;
    internal static object _cameraPosition;
    internal static object _mainViewModel;
    internal static object _editRootVm;
    internal static object _engineModel;
    private static object _mainActionHandler;
    internal static object _loadErrorDialog;
    internal static object _loadErrorProvider;
    internal static object _vrmExportVm;
    internal static object _photoBoothScreenVm;
    internal static object _hairDesignScreenVm;
    internal static object _modelUpdater;
    internal static volatile bool _canUndo;
    internal static volatile bool _canRedo;
    internal static volatile bool _historyKnown;
    // True only while open/create waits for the model: dialog capture is gated on it so unrelated
    // dialogs (tutorial, settings, ...) are never mistaken for a load error.
    internal static volatile bool _awaitingLoadError;
    // Last path the plugin wrote the model to (open / save-as). Fallback for "save in place" when
    // the engine's currentFile.path has not been refreshed (e.g. right after a plugin save-as).
    internal static string _lastSavePath;

    internal static volatile bool _modelReady;
    internal static volatile bool _modelUpdating;
    // "a model is being edited" — driven by EditRootScreen hooks (true on activate/open, false on
    // BackToModelSelect), because IsEditModelActive stays true after returning to the model select.
    internal static volatile bool _inEdit;

    [ThreadStatic] internal static int _refreshDepth;

    public static string ActiveScreen()
    {
        if (!_inEdit) return "model_select";
        if (_vrmExportVm != null) return "vrm_export";
        if (_photoBoothScreenVm != null) return "photo_booth";
        if (HairDesign.IsActive()) return "hair_design";
        return "editor";
    }

    public static object MainActionHandler()
    {
        if (_mainActionHandler == null && _editRootVm != null)
            _mainActionHandler = Get(_editRootVm, "_mainActionHandler");
        return _mainActionHandler;
    }

    public static void OnMainActionHandler(object __instance)
    {
        try { if (__instance != null) _mainActionHandler = __instance; }
        catch { }
    }

    public static void OnVrmExportActivate(object __instance)
    {
        try { if (__instance != null) _vrmExportVm = __instance; }
        catch { }
    }

    public static void OnVrmExportDeactivate(object __instance)
    {
        try { if (SameNative(_vrmExportVm, __instance) || __instance == null) _vrmExportVm = null; }
        catch { }
    }

    public static void OnPhotoBoothActivate(object __instance)
    {
        try { if (__instance != null) _photoBoothScreenVm = __instance; }
        catch { }
    }

    public static void OnPhotoBoothDeactivate(object __instance)
    {
        try { if (SameNative(_photoBoothScreenVm, __instance) || __instance == null) _photoBoothScreenVm = null; }
        catch { }
    }

    public static void OnHairDesignActivate(object __instance)
    {
        try { if (__instance != null) _hairDesignScreenVm = __instance; }
        catch { }
    }

    public static void OnHairDesignDeactivate(object __instance)
    {
        try { if (SameNative(_hairDesignScreenVm, __instance) || __instance == null) _hairDesignScreenVm = null; }
        catch { }
    }

    public static void OnLoadErrorDialog(object __instance)
    {
        try
        {
            if (__instance == null || !_awaitingLoadError) return;
            _loadErrorDialog = __instance;
        }
        catch { }
    }

    // Funnel for every dialog the engine shows (DialogProviderViewModel.Show). Skip intercepted dialogs
    // (__runOriginal == false, e.g. import dialog answered by CustomItems.OnDialogShow).
    public static void OnDialogShown(object __instance, object[] __args, bool __runOriginal)
    {
        try
        {
            if (!__runOriginal) return;
            var dialog = First(__args);
            DialogTrace.OnShow(dialog);
            if (__instance == null || !_awaitingLoadError) return;
            _loadErrorProvider = __instance;
            _loadErrorDialog = dialog;
        }
        catch { }
    }
    public static void DismissLoadErrorDialog()
    {
        if (_loadErrorDialog == null && _loadErrorProvider == null) return;
        try { if (_loadErrorDialog != null) Interop.Invoke(_loadErrorDialog, "Dismiss"); } catch { }
        // The provider owns the active dialog; dismiss through it too in case the dialog VM has no
        // Dismiss (the failed-load dialog is not necessarily an ErrorDialogViewModel).
        try { if (_loadErrorProvider != null) Interop.Invoke(_loadErrorProvider, "Dismiss"); } catch { }
        _loadErrorDialog = null;
        _loadErrorProvider = null;
    }
    public static void OnModelUpdate(object __instance)
    {
        try { _modelReady = true; }
        catch { }
    }

    // Postfix on VRoidCoreModelUpdater.set_IsUpdatingModel(bool). Harmony binds by name,
    // so the parameter must be named after the original (`value`), not `updating`.
    public static void OnIsUpdating(object __instance, bool value)
    {
        try
        {
            if (__instance != null) _modelUpdater = __instance;
            if (value) { _modelUpdating = true; _modelReady = false; }
            else if (_modelUpdating) { _modelUpdating = false; _modelReady = true; Signals.ModelRebuilt(); }
        }
        catch { }
    }

    // Session transitions live here so the readiness flags are not written from other layers.
    internal static void EnterEdit() => _inEdit = true;
    // Drop the objects that belong to the edit session: a stale edit-root VM / last save path must
    // never be reused after returning to the model select. _mainViewModel and the camera objects are
    // captured once and persist across screens (camera Start/OnEnable do not re-fire), so they stay.
    internal static void LeaveEdit()
    {
        _inEdit = false; _modelReady = false; _modelUpdating = false;
        _editRootVm = null;
        _vrmExportVm = null;
        _photoBoothScreenVm = null;
        _hairDesignScreenVm = null;
        _modelUpdater = null;
        _canUndo = false;
        _canRedo = false;
        _historyKnown = false;
        _lastSavePath = null;
        _loadErrorDialog = null;
        _loadErrorProvider = null;
        _awaitingLoadError = false;
        HairDesign.ResetSession();
        Colors.ResetSession();
        CameraApi.ResetSession();
    }
    internal static void MarkModelLoading() { _modelReady = false; _modelUpdating = false; }
}
