using System;
using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Localization;
using PhSpectre.Services;

namespace PhSpectre.Avalonia.ViewModels;

public sealed class SnapshotItem(EditSnapshot snapshot, Action<EditSnapshot> apply, Action<EditSnapshot> delete)
{
    public string Name => snapshot.Name;
    public string Time => snapshot.CreatedUtc.ToLocalTime().ToString("g");
    public IRelayCommand ApplyCommand { get; } = new RelayCommand(() => apply(snapshot));
    public IRelayCommand DeleteCommand { get; } = new RelayCommand(() => delete(snapshot));
}

public partial class ProcessViewModel
{
    private SnapshotStore? _snapshotStore;
    private SnapshotStore Snapshots => _snapshotStore ??= new SnapshotStore(Path.Combine(LibraryRoot, "snapshots.json"));

    public ObservableCollection<SnapshotItem> SnapshotItems { get; } = [];
    [ObservableProperty] private string _snapshotName = "";
    public bool HasSnapshots => SnapshotItems.Count > 0;
    public bool CanSaveSnapshot => HasPhoto && _photoKey != null;

    private void RefreshSnapshots()
    {
        SnapshotItems.Clear();
        if (_photoKey != null)
            foreach (var s in Snapshots.Get(_photoKey)) SnapshotItems.Add(new SnapshotItem(s, ApplySnapshot, DeleteSnapshot));
        OnPropertyChanged(nameof(HasSnapshots)); OnPropertyChanged(nameof(CanSaveSnapshot));
    }

    [RelayCommand]
    private void SaveSnapshot()
    {
        if (_photoKey == null || !HasPhoto) return;
        CommitNow();
        var name = SnapshotName.Trim();
        if (name.Length == 0) name = Loc.F("Snapshot {0}", SnapshotItems.Count + 1);
        Snapshots.Add(_photoKey, name, _committed);
        SnapshotName = "";
        RefreshSnapshots();
    }

    private void ApplySnapshot(EditSnapshot snapshot)
    {
        if (!HasPhoto) return;
        CommitNow();
        if (snapshot.Edit == _committed) return;
        _undo.Add(_committed);
        _redo.Clear();
        Restore(snapshot.Edit);
    }

    private void DeleteSnapshot(EditSnapshot snapshot)
    {
        if (_photoKey == null) return;
        Snapshots.Remove(_photoKey, snapshot);
        RefreshSnapshots();
    }
}
