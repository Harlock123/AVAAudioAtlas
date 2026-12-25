using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AudioAtlas.App.Controls;
using AudioAtlas.App.Services;
using AudioAtlas.App.ViewModels;
using AudioAtlas.Core;

namespace AudioAtlas.App.Views;

public sealed partial class MainWindow : Window
{
    private ThemeService? _theme;
    private MainViewModel? _vm;

    public MainWindow()
    {
        InitializeComponent();
        Globe.StationActivated += s => _vm?.StationActivated(s);
        Globe.CountryActivated += (code, name) => _vm?.CountryActivated(code, name);
        Globe.ViewChanged += UpdateZoomButtons;
        List.AddHandler(TappedEvent, OnListTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        List.AddHandler(KeyDownEvent, OnListKey, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnWindowKey, RoutingStrategies.Tunnel);
        UpdateZoomButtons();
        SizeChanged += (_, e) => Fit(e.NewSize);
    }

    /// <summary>The layout a window size calls for: side by side, or stacked; and the header's title shown or not.</summary>
    public enum Arrangement { SideBySide, Stacked }

    public Arrangement CurrentArrangement { get; private set; } = Arrangement.SideBySide;

    /// <summary>
    /// Fits the layout to the window (a tiled Hyprland window can be any shape). Wide: the list beside
    /// the globe, 390 wide, narrowing to 300 as the window does. Narrow (under 700) or tall and thin:
    /// the list and player under the globe. The title gives way to the search box under 520.
    /// </summary>
    public void Fit(Size size)
    {
        Heading.IsVisible = size.Width >= 520;
        ThemeName.IsVisible = size.Width >= 860; // the button keeps its icon when there's no room for the name
        var stacked = size.Width < 700 || size.Height > size.Width * 1.25;
        CurrentArrangement = stacked ? Arrangement.Stacked : Arrangement.SideBySide;
        if (stacked)
        {
            Body.ColumnDefinitions = new ColumnDefinitions("*");
            Body.RowDefinitions = new RowDefinitions("5*,1,6*");
            Grid.SetColumn(GlobePane, 0); Grid.SetRow(GlobePane, 0);
            Grid.SetColumn(Divider, 0); Grid.SetRow(Divider, 1);
            Grid.SetColumn(Side, 0); Grid.SetRow(Side, 2);
        }
        else
        {
            var list = Math.Clamp(size.Width * 0.36, 300, 390);
            Body.RowDefinitions = new RowDefinitions("*");
            Body.ColumnDefinitions = new ColumnDefinitions($"*,1,{list:0}");
            Grid.SetRow(GlobePane, 0); Grid.SetColumn(GlobePane, 0);
            Grid.SetRow(Divider, 0); Grid.SetColumn(Divider, 1);
            Grid.SetRow(Side, 0); Grid.SetColumn(Side, 2);
        }
    }


    /// <summary>The theme service: the globe takes its colours from it, and the theme menu lists its choices.</summary>
    public ThemeService? ThemeSource
    {
        get => _theme;
        set
        {
            if (_theme is not null) _theme.Changed -= OnTheme;
            _theme = value;
            if (_theme is null) return;
            _theme.Changed += OnTheme;
            OnTheme(_theme.Palette);
        }
    }

    private void OnTheme(ThemePalette palette)
    {
        App.ApplyAtlasColors(palette);
        Globe.Colors = GlobeColors.For(palette);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.FocusRequested -= OnFocusRequested;
            _vm.PropertyChanged -= OnViewModelChanged;
        }
        _vm = DataContext as MainViewModel;
        if (_vm is not null)
        {
            _vm.FocusRequested += OnFocusRequested;
            _vm.PropertyChanged += OnViewModelChanged;
        }
    }

    private void OnFocusRequested(double latitude, double longitude) => Globe.Focus(latitude, longitude);

    private void UpdateZoomButtons()
    {
        ZoomIn.IsEnabled = Globe.CanZoomIn;
        ZoomOut.IsEnabled = Globe.CanZoomOut;
    }

    private void OnZoomIn(object? sender, RoutedEventArgs e) => Globe.ZoomIn();
    private void OnZoomOut(object? sender, RoutedEventArgs e) => Globe.ZoomOut();

    // ---- The list ----------------------------------------------------------------------------

    /// <summary>A click on a station plays it (but a click on its star only stars it).</summary>
    private void OnListTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual v && v.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (e.Source is Visual item && item.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is StationRow row)
            _vm?.PlayRowCommand.Execute(row);
    }

    private void OnListKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm?.SelectedRow is { } row)
        {
            _vm.PlayRowCommand.Execute(row);
            e.Handled = true;
        }
    }

    // ---- Keys --------------------------------------------------------------------------------

    private void OnWindowKey(object? sender, KeyEventArgs e)
    {
        if (_vm is not { } vm) return;
        var typing = e.Source is TextBox;
        if (e.Key == Key.Escape)
        {
            if (vm.HelpVisible) vm.HelpVisible = false;
            else if (vm.OutageVisible) vm.DismissOutageCommand.Execute(null);
            else if (vm.Query.Length > 0 || vm.ActiveCountry is not null) vm.ClearFilters();
            else if (typing) List.Focus();
            e.Handled = true;
            return;
        }
        if (typing)
        {
            // Up and Down move through the results while typing; Enter plays the chosen one.
            if (e.Key is Key.Down or Key.Up) { vm.MoveSelection(e.Key == Key.Down ? 1 : -1); ScrollToSelection(); e.Handled = true; }
            else if (e.Key == Key.Enter)
            {
                if (vm.SelectedRow is null) vm.MoveSelection(1);
                vm.PlayRowCommand.Execute(vm.SelectedRow);
                e.Handled = true;
            }
            return;
        }
        if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;
        var handled = true;
        switch (e.Key)
        {
            case Key.Oem2 when e.KeyModifiers == KeyModifiers.Shift: // ?
                vm.HelpVisible = !vm.HelpVisible;
                break;
            case Key.Oem2 or Key.Divide:
                Search.Focus();
                Search.SelectAll();
                break;
            case Key.Space when e.Source is not Button: // a focused button keeps Space (Tab, then Space)
                vm.TogglePlayCommand.Execute(null);
                break;
            case Key.Down or Key.Up when e.Source is not ListBox and not ListBoxItem:
                vm.MoveSelection(e.Key == Key.Down ? 1 : -1);
                ScrollToSelection();
                break;
            case Key.Enter when e.Source is GlobeControl or Window:
                vm.PlayRowCommand.Execute(vm.SelectedRow);
                break;
            case Key.R:
                vm.RandomCommand.Execute(null);
                break;
            case Key.F:
                vm.ToggleFavoriteCommand.Execute(null);
                break;
            case Key.M:
                vm.ToggleMuteCommand.Execute(null);
                break;
            case Key.T:
                NextTheme();
                break;
            case Key.OemPlus or Key.Add:
                vm.VolumeUpCommand.Execute(null);
                break;
            case Key.OemMinus or Key.Subtract:
                vm.VolumeDownCommand.Execute(null);
                break;
            default:
                handled = false;
                break;
        }
        // "?" arrives as Shift+/ on most layouts, but some send it as its own symbol.
        if (!handled && e.KeySymbol == "?") { vm.HelpVisible = !vm.HelpVisible; handled = true; }
        else if (!handled && e.KeySymbol == "/") { Search.Focus(); handled = true; }
        e.Handled = handled;
    }

    private void ScrollToSelection()
    {
        if (_vm?.SelectedRow is { } row) List.ScrollIntoView(row);
    }

    // ---- Menus and the rest ------------------------------------------------------------------

    private void OnHelpClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not null) _vm.HelpVisible = !_vm.HelpVisible;
    }

    private void OnHelpPressed(object? sender, PointerPressedEventArgs e) => e.Handled = true;

    /// <summary>The "out to lunch" card takes the keyboard when it comes up: Enter tries again, Escape closes it.</summary>
    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.OutageVisible) && _vm is { OutageVisible: true })
            Avalonia.Threading.Dispatcher.UIThread.Post(() => OutageRetry.Focus());
    }

    /// <summary>A click beside the card closes it, as Escape does.</summary>
    private void OnOutageBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        _vm?.DismissOutageCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>The theme button: AVAOmarchyAMP's picker, every theme as a card in its own colours, tried on live.</summary>
    private async void OnThemeClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not { } vm || _theme is not { } theme) return;
        var chosen = await new ThemeDialog(theme, vm.Theme).ShowDialog<string?>(this);
        if (chosen is not null) vm.Theme = chosen;
    }

    private void NextTheme()
    {
        if (_vm is not { } vm) return;
        var choices = BuiltInThemes.Choices.ToList();
        vm.Theme = choices[(choices.IndexOf(vm.Theme) + 1) % choices.Count];
    }

    private void OnOutputClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not { } vm || sender is not Control button) return;
        var menu = new MenuFlyout { Placement = PlacementMode.TopEdgeAlignedRight };
        menu.Items.Add(new MenuItem { Header = "AUDIO OUTPUT", IsEnabled = false });
        var outputs = vm.Outputs();
        foreach (var output in outputs)
        {
            var item = new MenuItem { Header = output.Label, IsEnabled = output.IsConnected, Icon = output.IsCurrent ? new TextBlock { Text = "✓" } : null };
            item.Click += (_, _) => vm.ChooseOutput(output.Device);
            menu.Items.Add(item);
        }
        if (outputs.Count == 1) menu.Items.Add(new MenuItem { Header = "No other outputs found", IsEnabled = false });
        menu.ShowAt(button);
    }

    private async void OnTrackPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm is not { TrackLine.Length: > 0 } vm || Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(vm.TrackLine);
        if (sender is Control c) ToolTip.SetTip(c, "Copied");
    }
}
