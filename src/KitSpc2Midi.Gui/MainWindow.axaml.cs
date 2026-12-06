using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

// The 11.x drag-and-drop API still works; DataTransfer replaces it in Avalonia 12.
#pragma warning disable CS0618

namespace KitSpc2Midi.Gui;

public partial class MainWindow : Window
{
    public MainViewModel ViewModel { get; } = new();
    private readonly LayoutSettings _layout = LayoutSettings.Load();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = ViewModel;
        Roll.ColorOf = ViewModel.ColorOf;
        ViewModel.Voices.CollectionChanged += (_, e) =>
        {
            foreach (VoiceRow row in e.NewItems ?? Array.Empty<VoiceRow>())
                row.PropertyChanged += VoiceVisibilityChanged;
            UpdateHidden();
        };
        // The step box's arrows: 0.5, 0.01 with Ctrl, 0.001 with Shift.
        StepBox.AddHandler(PointerPressedEvent, (_, e) => SetStepIncrement(e.KeyModifiers), RoutingStrategies.Tunnel, true);
        StepBox.AddHandler(PointerWheelChangedEvent, (_, e) => SetStepIncrement(e.KeyModifiers), RoutingStrategies.Tunnel, true);
        StepBox.AddHandler(KeyDownEvent, (_, e) => SetStepIncrement(e.KeyModifiers), RoutingStrategies.Tunnel, true);
        // The splitter between the lists and the preview remembers where it was left.
        CenterGrid.RowDefinitions[0].Height = new GridLength(_layout.ListsHeight);
        // A smaller window never squeezes the preview below its minimum: the lists give way.
        CenterGrid.SizeChanged += (_, _) =>
        {
            var lists = CenterGrid.RowDefinitions[0];
            double room = CenterGrid.Bounds.Height - CenterGrid.RowDefinitions[2].MinHeight - 12;
            if (room >= lists.MinHeight && lists.ActualHeight > room) lists.Height = new GridLength(room);
        };
        Closing += (_, _) =>
        {
            _layout.ListsHeight = CenterGrid.RowDefinitions[0].ActualHeight;
            _layout.Save();
        };
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None);
    }

    private void SetStepIncrement(KeyModifiers mods) =>
        StepBox.Increment = mods.HasFlag(KeyModifiers.Shift) ? 0.001m : mods.HasFlag(KeyModifiers.Control) ? 0.01m : 0.5m;

    // Voices left out of both outputs are hidden from the preview.
    private void VoiceVisibilityChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VoiceRow.InMidi) or nameof(VoiceRow.InSheet)) UpdateHidden();
    }

    private void UpdateHidden() =>
        Roll.Hidden = ViewModel.Voices.Where(c => !c.InSheet && !c.InMidi).Select(c => c.Name).ToHashSet();

    private async void OnOpen(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open SPC",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("SNES music (SPC, RSN)") { Patterns = new[] { "*.spc", "*.rsn", "*.rar", "*.zip", "*.7z" } }, FilePickerFileTypes.All },
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is string path) ViewModel.Open(path);
    }

    private async void OnOpenFolder(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Open a folder of SPC or RSN files", AllowMultiple = false });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is string path) ViewModel.Open(path);
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var item = e.Data.GetFiles()?.FirstOrDefault();
        if (item?.TryGetLocalPath() is string path) ViewModel.Open(path);
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Save to", AllowMultiple = false });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is string path) ViewModel.OutputFolder = path;
    }

    private void OnAutoGrid(object? sender, RoutedEventArgs e) => ViewModel.ResetGrid();
    private void OnAll(object? sender, RoutedEventArgs e) => ViewModel.SelectAll(true);
    private void OnNone(object? sender, RoutedEventArgs e) => ViewModel.SelectAll(false);

    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.Exporting) ViewModel.CancelExport();
        else await ViewModel.ExportAsync();
    }

    private void OnOpenScore(object? sender, RoutedEventArgs e) => Launch(ViewModel.WriteTempScore());
    private async void OnListen(object? sender, RoutedEventArgs e) => await ViewModel.ListenAsync();

    private void Launch(string? path)
    {
        if (path == null) return;
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { ViewModel.Status = $"Couldn't open {Path.GetFileName(path)}: {ex.Message}"; }
    }
}
