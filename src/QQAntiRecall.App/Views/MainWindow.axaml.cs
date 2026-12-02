using System;
using Avalonia;
using Avalonia.Controls;
using QQAntiRecall.App.ViewModels;

namespace QQAntiRecall.App.Views;

public partial class MainWindow : Window
{
    private const double CompactBreakpoint = 850;

    /// <summary>
    /// Initializes the window and keeps its responsive class synchronized with the client width.
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
        SizeChanged += OnSizeChanged;
        Activated += OnActivated;
        UpdateResponsiveClass(Width);
    }

    /// <summary>
    /// Refreshes externally changed QQ process state whenever the window regains focus.
    /// </summary>
    /// <param name="sender">Window that raised the activation event.</param>
    /// <param name="e">Activation event data.</param>
    private async void OnActivated(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            await viewModel.RefreshFromHostAsync();
        }
    }

    /// <summary>
    /// Applies responsive styling after the window client area changes size.
    /// </summary>
    /// <param name="sender">Window that raised the size-change event.</param>
    /// <param name="e">Event data containing the new client size.</param>
    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveClass(e.NewSize.Width);
    }

    /// <summary>
    /// Marks widths below the compact breakpoint for tighter page spacing.
    /// </summary>
    /// <param name="width">The current client width in device-independent pixels.</param>
    private void UpdateResponsiveClass(double width)
    {
        bool compact = width < CompactBreakpoint;
        Classes.Set("compact", compact);
        WorkspaceGrid.Margin = compact
            ? new Thickness(20, 22, 20, 30)
            : new Thickness(32, 26, 32, 36);
    }
}
