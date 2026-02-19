using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using System.ComponentModel;
using UABEANext4.Interfaces;

namespace VRChatWorldUtilsPlugin.ViewModels.Dialogs;

public partial class UdonSerializedAssetEditorDialogViewModel : ObservableObject, IDialogAware<byte[]?>
{
    [ObservableProperty]
    private ObservableCollection<OdinNodeFlatEntry> _entries;

    [ObservableProperty]
    private string _summary;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    private readonly List<OdinNodeFlatEntry> _allEntries;
    private readonly byte[] _originalBytes;

    public string Title => UdonSerializedAssetEditor.StaticName;
    public int Width => 920;
    public int Height => 620;
    public bool IsModal => false;

    public event Action<byte[]?>? RequestClose;

    internal UdonSerializedAssetEditorDialogViewModel(string assetName, byte[] originalBytes, IReadOnlyList<OdinNodeFlatEntry> entries)
    {
        _originalBytes = originalBytes;
        _allEntries = [.. entries];
        Entries = [];
        Summary = $"Asset: {assetName}";
        foreach (var entry in _allEntries)
        {
            entry.PropertyChanged += Entry_PropertyChanged;
        }

        RebuildVisibleEntries();
        UpdateDirtyStatusMessage();
    }

    public void BtnSave_Click()
    {
        try
        {
            var (patchedBytes, modifiedCount) = OdinBinaryInspector.ApplyEditsToBytes(_originalBytes, _allEntries);
            StatusMessage = $"Ready to write back. Modified {modifiedCount} value(s).";
            RequestClose?.Invoke(patchedBytes);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Save failed: {ex.Message}";
        }
    }

    public void BtnClose_Click()
    {
        RequestClose?.Invoke(null);
    }

    private void Entry_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OdinNodeFlatEntry.Value))
        {
            UpdateDirtyStatusMessage();
            return;
        }

        if (e.PropertyName == nameof(OdinNodeFlatEntry.IsExpanded))
        {
            RebuildVisibleEntries();
        }
    }

    private void UpdateDirtyStatusMessage()
    {
        int modifiedCount = 0;

        foreach (var entry in _allEntries)
        {
            if (!entry.IsEditable)
                continue;

            if (!string.Equals(entry.Value, entry.OriginalValue, StringComparison.Ordinal))
                modifiedCount++;
        }

        StatusMessage = modifiedCount == 0
            ? $"No pending changes."
            : $"Pending changes: {modifiedCount} row(s).";
    }

    private void RebuildVisibleEntries()
    {
        Entries.Clear();
        foreach (var entry in _allEntries)
        {
            if (IsVisible(entry))
            {
                Entries.Add(entry);
            }
        }
    }

    private bool IsVisible(OdinNodeFlatEntry entry)
    {
        int parentIndex = entry.ParentIndex;
        while (parentIndex >= 0)
        {
            var parent = _allEntries[parentIndex];
            if (!parent.IsExpanded)
            {
                return false;
            }

            parentIndex = parent.ParentIndex;
        }

        return true;
    }
}
