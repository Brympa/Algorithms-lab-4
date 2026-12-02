using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;

namespace AlgorithmsLab.Desktop;

public partial class MainWindow : Window
{
    private const double CompactBreakpoint = 1020;

    private bool closing;
    private bool readyToClose;
    private bool syncingNav;
    private bool? isCompact;

    public MainWindow()
    {
        InitializeComponent();
        SelectTab(0);
        UpdateThemeLabel();
        ApplyResponsiveLayout(Width < CompactBreakpoint);
    }

    private void WindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ActualWidth > 0)
            ApplyResponsiveLayout(ActualWidth < CompactBreakpoint);
    }

    private void ApplyResponsiveLayout(bool compact)
    {
        if (isCompact == compact)
            return;

        isCompact = compact;
        TopBar.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        SidebarPanel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        SidebarColumn.Width = compact ? new GridLength(0) : new GridLength(222);
        WorkspaceContent.Margin = compact ? new Thickness(14, 12, 14, 16) : new Thickness(30, 25, 30, 30);

        Arrays.SetCompact(compact);
        Tables.SetCompact(compact);
        Words.SetCompact(compact);
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        if (syncingNav)
            return;

        var index = sender == ArraysNav || sender == TopArraysNav ? 0
            : sender == TablesNav || sender == TopTablesNav ? 1
            : 2;
        SelectTab(index);
    }

    private void SelectTab(int index)
    {
        syncingNav = true;
        try
        {
            ArraysNav.IsChecked = TopArraysNav.IsChecked = index == 0;
            TablesNav.IsChecked = TopTablesNav.IsChecked = index == 1;
            WordsNav.IsChecked = TopWordsNav.IsChecked = index == 2;
        }
        finally
        {
            syncingNav = false;
        }

        Arrays.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        Tables.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        Words.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceScroll.ScrollToTop();
    }

    private void ToggleTheme(object sender, RoutedEventArgs e)
    {
        Theme.Apply(!Theme.IsDark);
        Arrays.RefreshTheme();
        Words.RefreshTheme();
        UpdateThemeLabel();
    }

    private void UpdateThemeLabel()
    {
        var label = Theme.IsDark ? "Светлая тема" : "Тёмная тема";
        var icon = Theme.IsDark ? "\uE706" : "\uE708";
        ThemeLabel.Text = label;
        ThemeIcon.Text = icon;
        TopThemeIcon.Text = icon;
        TopThemeButton.ToolTip = label;
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (readyToClose)
            return;

        e.Cancel = true;
        if (closing)
            return;

        closing = true;
        IsEnabled = false;
        await Dispatcher.Yield();
        await Task.WhenAll(Arrays.CloseAsync(), Tables.CloseAsync(), Words.CloseAsync());
        readyToClose = true;
        Close();
    }
}
