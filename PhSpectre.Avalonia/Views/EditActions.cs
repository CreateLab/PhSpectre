using PhSpectre.Localization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using global::Avalonia.Controls;
using global::Avalonia.Platform.Storage;
using PhSpectre.Avalonia.Services;
using PhSpectre.Avalonia.ViewModels;

namespace PhSpectre.Avalonia.Views;

public static class EditActions
{
    public static async Task ImportAsync(TopLevel? top, ProcessViewModel vm)
    {
        if (top == null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("Import LUTs and presets"),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(Loc.T("LUTs, presets, archives")) { Patterns = ["*.cube", "*.xmp", "*.phlook", "*.zip"] }]
        });
        if (files.Count == 0) return;
        var temporary = Path.Combine(Path.GetTempPath(), "phspectre-import", Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new List<string>();
            foreach (var file in files)
            {
                if (file.TryGetLocalPath() is { } local) { paths.Add(local); continue; }
                Directory.CreateDirectory(temporary);
                var copy = PhSpectre.Services.SafeFiles.Unused(temporary, Path.GetFileName(file.Name));
                await using (var from = await file.OpenReadAsync())
                await using (var to = File.Create(copy))
                    await CopyLimitedAsync(from, to, PhSpectre.ColorGrading.GradeLibrary.MaxFileBytes + 1);
                paths.Add(copy);
            }
            vm.Import(paths);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            vm.ImportStatus = Loc.F("Couldn't read the file: {0}", e.Message);
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    private static async Task CopyLimitedAsync(Stream from, Stream to, long limit)
    {
        var buffer = new byte[81920];
        long copied = 0;
        int n;
        while (copied < limit && (n = await from.ReadAsync(buffer)) > 0)
        {
            await to.WriteAsync(buffer.AsMemory(0, n));
            copied += n;
        }
    }

    public static async Task SaveLookAsync(TopLevel? top, ProcessViewModel vm, GradeItemViewModel item)
    {
        if (top == null || vm.LookFile(item) is not { } data) return;
        var name = string.Join("_", item.Name.Split(Path.GetInvalidFileNameChars()));
        var target = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.T("Save to file…"),
            SuggestedFileName = name + PhSpectre.ColorGrading.SavedLook.Extension,
            FileTypeChoices = [new FilePickerFileType("PhSpectre look") { Patterns = ["*.phlook"] }]
        });
        if (target == null) return;
        try
        {
            await using var stream = await target.OpenWriteAsync();
            await stream.WriteAsync(data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            vm.ImportStatus = Loc.F("Couldn't save: {0}", e.Message);
        }
    }

    public static async Task ExportAllAsync(TopLevel? top, ProcessViewModel vm)
    {
        if (top == null || !vm.CanExportAll) return;
        if (vm.Settings.FrameIsCardType)
        {
            if (vm.Settings.CardSaveAllCommand?.CanExecute(null) == true) vm.Settings.CardSaveAllCommand.Execute(null);
            return;
        }
        if (FileDialogService.GallerySaver is { } gallery)
        {
            await vm.ExportAllAsync("", gallery);
            return;
        }
        var folder = await FileDialogService.PickExportFolderAsync(top, vm.DefaultExportDir);
        if (folder != null) await vm.ExportAllAsync(folder);
    }

    public static async Task ExportAsync(TopLevel? top, ProcessViewModel vm)
    {
        if (top == null || !vm.CanExport) return;
        if (vm.Settings.FrameIsCardType)
        {
            if (vm.Settings.CardSaveCommand?.CanExecute(null) == true) vm.Settings.CardSaveCommand.Execute(null);
            return;
        }
        if (FileDialogService.GallerySaver is { } gallery)
        {
            await vm.ExportAsync(Path.Combine(Path.GetTempPath(), vm.SuggestedExportName), gallery);
            return;
        }
        var path = await FileDialogService.SavePngAsync(top, vm.SuggestedExportName, vm.DefaultExportDir);
        if (path == null) return;
        await vm.ExportAsync(path);
        if (vm.Settings.ShowInFolderAfterSave && File.Exists(path)) MainWindowViewModel.RevealInFolder(path);
    }
}
