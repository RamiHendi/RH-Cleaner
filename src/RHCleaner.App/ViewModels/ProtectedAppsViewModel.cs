using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using RHCleaner.App.Helpers;
using RHCleaner.Core.Models;
using RHCleaner.Core.Persistence;

namespace RHCleaner.App.ViewModels;

/// <summary>
/// Display entry for a user-added protected executable path.
/// </summary>
public sealed record ProtectedAppEntry(string FileName, string FullPath);

/// <summary>
/// ViewModel for the Protected Apps &amp; Games modal dialog.
/// </summary>
public sealed class ProtectedAppsViewModel : INotifyPropertyChanged
{
    public const string BuiltInInfoMessage =
        "Built-in protection is already active for 24 creative apps (Blender, Unreal, Maya, Premiere, Photoshop, DaVinci Resolve, SolidWorks, etc.) plus automatic adaptive shader protection (30–90 days) for all games.";

    private readonly SettingsStore _settingsStore;
    private readonly AppSettings _settings;
    private readonly RelayCommand _removeCommand;
    private ProtectedAppEntry? _selectedApp;
    private string _statusMessage = string.Empty;

    public ProtectedAppsViewModel(SettingsStore settingsStore, AppSettings settings)
    {
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        Apps = new ObservableCollection<ProtectedAppEntry>();
        foreach (var path in _settings.CustomProtectedApps)
        {
            if (string.IsNullOrWhiteSpace(path))
                continue;

            var trimmed = path.Trim();
            Apps.Add(CreateEntry(trimmed));
        }

        _removeCommand = new RelayCommand(RemoveSelected, () => SelectedApp is not null);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ProtectedAppEntry> Apps { get; }

    public string InfoText => BuiltInInfoMessage;

    public bool HasNoApps => Apps.Count == 0;

    public ProtectedAppEntry? SelectedApp
    {
        get => _selectedApp;
        set
        {
            if (Equals(_selectedApp, value))
                return;

            _selectedApp = value;
            OnPropertyChanged();
            _removeCommand.RaiseCanExecuteChanged();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (string.Equals(_statusMessage, value, StringComparison.Ordinal))
                return;

            _statusMessage = value;
            OnPropertyChanged();
        }
    }

    public ICommand RemoveCommand => _removeCommand;

    public bool AddApp(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            return false;

        var trimmed = exePath.Trim();
        var existing = Apps.FirstOrDefault(a =>
            string.Equals(a.FullPath, trimmed, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            SelectedApp = existing;
            StatusMessage = $"{existing.FileName} is already in your protected list.";
            return false;
        }

        var entry = CreateEntry(trimmed);
        Apps.Add(entry);
        _settings.CustomProtectedApps.Add(trimmed);
        SelectedApp = entry;
        OnPropertyChanged(nameof(HasNoApps));

        if (TrySaveSettings())
            StatusMessage = $"Added {entry.FileName}.";

        return true;
    }

    private void RemoveSelected()
    {
        var current = SelectedApp;
        if (current is null)
            return;

        Apps.Remove(current);
        _settings.CustomProtectedApps.RemoveAll(p =>
            string.Equals(p, current.FullPath, StringComparison.OrdinalIgnoreCase));

        SelectedApp = null;
        OnPropertyChanged(nameof(HasNoApps));

        if (TrySaveSettings())
            StatusMessage = $"Removed {current.FileName}.";
    }

    private bool TrySaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Could not save settings: {ex.Message}";
            return false;
        }
    }

    private static ProtectedAppEntry CreateEntry(string fullPath)
    {
        var fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = fullPath;

        return new ProtectedAppEntry(fileName, fullPath);
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
