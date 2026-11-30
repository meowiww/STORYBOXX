using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using StoryBox.ViewModels.Pages;

namespace StoryBox.Views.Pages;

public partial class ReaderPage : UserControl
{
    private ReaderPageViewModel? _viewModel;
    private TopLevel? _topLevel;

    public ReaderPage()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null) _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = DataContext as ReaderPageViewModel;
        if (_viewModel is not null) _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReaderPageViewModel.CurrentPageNumber))
            Dispatcher.UIThread.Post(() => ReaderScroll.Offset = new Vector(0, 0));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is not null) _topLevel.KeyDown += OnTopLevelKeyDown;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel is not null) _topLevel.KeyDown -= OnTopLevelKeyDown;
        _topLevel = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnTopLevelKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is null) return;
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;

        switch (e.Key)
        {
            case Key.Left or Key.PageUp:
                _viewModel.PreviousPageCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Right or Key.PageDown:
            case Key.Space:
                _viewModel.NextPageCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                _viewModel.ClosePanelsCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }
}
