using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Threading;
using SeekAndDecode.App.ViewModels;

namespace SeekAndDecode.App.Views;

/// <summary>
/// File > Export / Import settings dialog (spec/10). All behaviour is in <see cref="SettingsTransferViewModel"/>; the view only moves the focus
/// to the main button of each step, so Enter and Esc act on the dialog and never on the page under it.
/// </summary>
public partial class SettingsTransferView : UserControl
{
    private SettingsTransferViewModel? _viewModel;

    public SettingsTransferView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_viewModel is not null)
            {
                _viewModel.PropertyChanged -= OnViewModelChanged;
            }

            _viewModel = DataContext as SettingsTransferViewModel;
            if (_viewModel is not null)
            {
                _viewModel.PropertyChanged += OnViewModelChanged;
            }
        };
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SettingsTransferViewModel.Step) || _viewModel is not { } vm)
        {
            return;
        }

        Control? target = vm.Step switch
        {
            SettingsTransferStep.Choose => ApplyImportButton,
            SettingsTransferStep.Confirm => ConfirmImportButton,
            SettingsTransferStep.Summary => SummaryCloseButton,
            SettingsTransferStep.Message => TransferMessageClose,
            SettingsTransferStep.Busy => TransferBusy,
            _ => null,
        };
        if (target is not null)
        {
            // After the layout pass that makes the step visible
            Dispatcher.UIThread.Post(() => target.Focus(), DispatcherPriority.Loaded);
        }
    }
}

/// <summary>Text colour of a message: the error colour for a problem, the normal text colour otherwise.</summary>
public static class BoolBrushes
{
    public static readonly IValueConverter ErrorOrText = new FuncValueConverter<bool, IBrush?>(isError =>
        Avalonia.Application.Current?.TryGetResource(isError ? "SadErrorBrush" : "SadTextBrush", null, out var brush) == true ? brush as IBrush : null);
}
