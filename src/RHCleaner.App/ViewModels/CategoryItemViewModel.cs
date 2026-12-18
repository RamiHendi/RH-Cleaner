using System.ComponentModel;
using System.Runtime.CompilerServices;
using RHCleaner.Core.Models;

namespace RHCleaner.App.ViewModels;

/// <summary>
/// Represents a single cleaning category checkbox row and its inline preview metric.
/// </summary>
public sealed class CategoryItemViewModel : INotifyPropertyChanged
{
    private readonly Action<CategoryItemViewModel>? _onToggled;
    private bool _isChecked;
    private string _previewText;
    private bool _isHighlightPreview;

    public CategoryItemViewModel(
        CleanCategoryId id,
        string label,
        bool isOneShot,
        bool initialChecked,
        string defaultPreviewText,
        bool showDividerBelow = false,
        Action<CategoryItemViewModel>? onToggled = null)
    {
        Id = id;
        Label = label;
        IsOneShot = isOneShot;
        DefaultPreviewText = defaultPreviewText;
        ShowDividerBelow = showDividerBelow;
        _isChecked = initialChecked;
        _previewText = defaultPreviewText;
        _onToggled = onToggled;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CleanCategoryId Id { get; }

    public string Label { get; }

    public bool IsOneShot { get; }

    public string DefaultPreviewText { get; }

    public bool ShowDividerBelow { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value)
                return;

            _isChecked = value;
            OnPropertyChanged();
            _onToggled?.Invoke(this);
        }
    }

    public string PreviewText
    {
        get => _previewText;
        set
        {
            if (string.Equals(_previewText, value, StringComparison.Ordinal))
                return;

            _previewText = value;
            OnPropertyChanged();
        }
    }

    public bool IsHighlightPreview
    {
        get => _isHighlightPreview;
        set
        {
            if (_isHighlightPreview == value)
                return;

            _isHighlightPreview = value;
            OnPropertyChanged();
        }
    }

    public void ResetPreview()
    {
        PreviewText = DefaultPreviewText;
        IsHighlightPreview = false;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
