using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using SeekAndDecode.App.ViewModels;

namespace SeekAndDecode.App.Views;

public partial class GuidePageView : UserControl
{
    private GuidePageViewModel? _page;

    public GuidePageView() => InitializeComponent();

    /// <summary>A new page of the guide starts at its top.</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_page is not null)
        {
            _page.PropertyChanged -= OnPagePropertyChanged;
        }

        _page = DataContext as GuidePageViewModel;
        if (_page is not null)
        {
            _page.PropertyChanged += OnPagePropertyChanged;
        }
    }

    private void OnPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GuidePageViewModel.Topics))
        {
            GuideScroller.Offset = new Vector(0, 0);
        }
    }
}
