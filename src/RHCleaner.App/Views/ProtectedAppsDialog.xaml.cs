using System.Windows;
using Microsoft.Win32;
using RHCleaner.App.Helpers;
using RHCleaner.App.ViewModels;

namespace RHCleaner.App.Views;

/// <summary>
/// Modal dialog for managing user-specified protected game and creative application executables.
/// </summary>
public partial class ProtectedAppsDialog : Window
{
    private readonly ProtectedAppsViewModel _viewModel;

    public ProtectedAppsDialog(ProtectedAppsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;
        DwmTitleBar.ApplyDarkTitleBar(this);
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Game or App Executable",
            Filter = "Executable Files (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FileName))
        {
            _viewModel.AddApp(dialog.FileName);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
