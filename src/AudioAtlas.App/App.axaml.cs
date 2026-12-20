using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using AudioAtlas.App.Services;
using AudioAtlas.App.ViewModels;
using AudioAtlas.App.Views;
using AudioAtlas.Audio;
using AudioAtlas.Core;

namespace AudioAtlas.App;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = AtlasSettings.Load();
            var theme = new ThemeService(this);
            theme.Changed += ApplyAtlasColors;
            theme.Start(settings.Theme);
            var player = OpenAlPlayer.CreateOrSilent(settings.OutputDevice);
            var vm = new MainViewModel(player, settings, createPlayer: OpenAlPlayer.CreateOrSilent, listOutputs: OpenAlPlayer.OutputDevices);
            vm.ThemeChosen += theme.Use;
            desktop.MainWindow = new MainWindow { DataContext = vm, ThemeSource = theme };
            _ = vm.LoadWorldAsync();
            desktop.Exit += (_, _) => { theme.Dispose(); vm.Dispose(); };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// The colours Radio Atlas adds to the theme's: dimmed and faint text (56% and 12% of it), the
    /// warning red, the favourite star's gold, the map's own background, and the backdrop behind a card.
    /// </summary>
    public static void ApplyAtlasColors(ThemePalette p)
    {
        if (Current is not { } app) return;
        var text = Color.Parse(p.Foreground);
        var r = app.Resources;
        r["AtlasDim"] = new SolidColorBrush(text, 0.62);
        r["AtlasFaint"] = new SolidColorBrush(text, 0.12);
        r["AtlasHover"] = new SolidColorBrush(text, 0.05);
        r["AtlasUrgent"] = new SolidColorBrush(Color.Parse(p.BarHigh));
        r["AtlasFavorite"] = new SolidColorBrush(Color.Parse(p.Dark ? "#f2c94c" : "#8a6100"));
        r["AtlasMap"] = new SolidColorBrush(Color.Parse(p.Dark ? "#090a0c" : "#e7e6e1"));
        r["AtlasScrim"] = new SolidColorBrush(Color.Parse(p.Background), 0.78);
    }
}
