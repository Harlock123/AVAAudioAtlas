using CommunityToolkit.Mvvm.ComponentModel;
using AudioAtlas.Core;

namespace AudioAtlas.App.ViewModels;

/// <summary>One row of the station list: the station, and whether it's a favourite or playing.</summary>
public sealed partial class StationRow(Station station) : ObservableObject
{
    public Station Station { get; } = station;
    public string Name => Station.Name;
    public string Details => Station.Details;

    [ObservableProperty]
    public partial bool IsFavorite { get; set; }

    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    public string FavoriteTip => IsFavorite ? "Remove from favourites (F)" : "Add to favourites (F)";

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteTip));
}

/// <summary>
/// One audio output to choose from; <see cref="Device"/> is null for the system's default. The remembered one is
/// listed even while it isn't connected, and can't be chosen until it is.
/// </summary>
public sealed record OutputChoice(string? Device, string Label, bool IsCurrent, bool IsConnected = true);

/// <summary>One line of the controls page: the keys or gesture, and what it does.</summary>
public sealed record HelpRow(string Keys, string Action);
