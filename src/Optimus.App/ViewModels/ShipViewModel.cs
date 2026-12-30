using System.Collections.ObjectModel;
using System.Globalization;
using Optimus.App.Mvvm;
using Optimus.Core.Game;
using Optimus.Infrastructure.Game;

namespace Optimus.App.ViewModels;

/// <summary>Une case du panneau « Vaisseau », prête à afficher.</summary>
public sealed record ShipIndicator(string Label, string Value, ReadoutTone Tone);

/// <summary>
/// Le vaisseau tel que le jeu le rapporte, dans le poste de pilotage.
///
/// <b>Invisible tant que la télémétrie est éteinte.</b> Elle est facultative : qui ne s'en sert pas
/// doit retrouver exactement l'écran d'avant, pas un panneau vide qui lui reproche un réglage.
/// </summary>
public sealed class ShipViewModel(TelemetryLink link) : ObservableObject
{
    private IReadOnlyList<ShipReadout> _shown = [];
    private string? _language;

    public ObservableCollection<ShipIndicator> Indicators { get; } = new();

    public bool IsVisible => link.Phase != TelemetryPhase.Off;

    /// <summary>Ce que dessine la silhouette ; <c>null</c> à pied, où il n'y a rien à dessiner.</summary>
    public ShipSnapshot? Figure { get; private set; }

    /// <summary>
    /// Relit le vaisseau. À appeler sur le fil de l'interface.
    ///
    /// Ne refait les cases que si l'une d'elles a changé : le lien prévient jusqu'à quatre fois
    /// par seconde, et reconstruire la liste pour rien la ferait clignoter.
    /// </summary>
    public void Refresh()
    {
        Raise(nameof(IsVisible));

        ShipSnapshot ship = link.Snapshot;

        if ((ship.InVehicle ? ship : null) != Figure)
        {
            Figure = ship.InVehicle ? ship : null;
            Raise(nameof(Figure));
        }

        IReadOnlyList<ShipReadout> fresh = ShipReadout.From(ship);
        string language = Localization.Localizer.Current;

        if (language == _language && fresh.SequenceEqual(_shown))
        {
            return;
        }

        _shown = fresh;
        _language = language;

        Indicators.Clear();

        foreach (ShipReadout readout in fresh)
        {
            Indicators.Add(new ShipIndicator(
                Localization.Localizer.T(readout.LabelKey),
                readout.ValueKey is string key
                    ? Localization.Localizer.T(key)
                    : string.Create(CultureInfo.InvariantCulture, $"{readout.Percent} %"),
                readout.Tone));
        }
    }
}
