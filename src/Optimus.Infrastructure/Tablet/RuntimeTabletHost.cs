using System.Globalization;
using Optimus.Core.Domain.Commands;
using Optimus.Core.Execution;
using Optimus.Core.Game;
using Optimus.Core.Localization;
using Optimus.Core.Shop;
using Optimus.Core.Tablet;
using Optimus.Infrastructure.Game;
using Optimus.Infrastructure.Hosting;

namespace Optimus.Infrastructure.Tablet;

/// <summary>Le vrai Optimus, vu par la tablette.</summary>
/// <param name="translate">Les mots de l'interface, tels que le pilote les a choisis.</param>
public sealed class RuntimeTabletHost(OptimusRuntime runtime, Func<string, string> translate) : ITabletHost
{
    /// <summary>Au-delà, la liste ne tient plus sur l'écran et les prix ne baissent plus.</summary>
    private const int MostOffers = 6;

    /// <summary>Les mots fixes de la page. Chacun existe sous « Tablet.… » dans les deux langues.</summary>
    public static readonly string[] TextKeys =
    [
        "TabShip", "TabButtons", "TabShop", "Stop", "Stopped", "Simulation", "Lost", "Refused",
        "PairTitle", "PairHow", "PairCode", "PairButton", "PairWrong", "NoButton", "NoFavorite", "NotSold",
    ];

    public object Texts()
    {
        Dictionary<string, string> texts = TextKeys.ToDictionary(k => k, k => translate("Tablet." + k));
        texts["Language"] = Language.Short(runtime.User.Language);
        return texts;
    }

    public object Buttons() => new
    {
        groups = Offered()
            .GroupBy(c => c.Category)
            .Select(g => new
            {
                name = GroupName(g.Key),
                buttons = g.Select(c => new { id = c.Id, name = c.Name }).ToArray(),
            })
            .ToArray(),
    };

    public async Task<object> FavoritesAsync()
    {
        // Relit le disque si besoin ; ne telecharge jamais rien.
        await runtime.Shop.LoadCachedAsync().ConfigureAwait(false);

        return new
        {
            favorites = runtime.Shop.Favorites.In(runtime.Shop.Catalog)
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(a => new
                {
                    name = a.Name,
                    offers = a.Offers.Where(o => o.Buy is not null).Take(MostOffers).Select(Offer).ToArray(),
                })
                .ToArray(),
        };
    }

    public object State() => new
    {
        kill_switch = runtime.KillSwitch,
        simulation = runtime.SimulationMode,

        // Relu a chaque fois : la case decochee, la mesure disparait de la page dans la seconde.
        ship = ShipOf(runtime.User.Tablet, runtime.Telemetry, translate),
    };

    public async Task<object?> PressAsync(string command)
    {
        // La liste des boutons fait foi, pas ce que la page a envoye.
        if (Offered().FirstOrDefault(c => c.Id == command) is not CommandDefinition found)
        {
            return null;
        }

        ExecutionResult result = await runtime.RunCommandAsync(found).ConfigureAwait(false);

        return new
        {
            refusal = result.Succeeded ? null : translate(result.Guard?.Verdict switch
            {
                GuardVerdict.KillSwitch => "Tablet.Stopped",
                GuardVerdict.GameNotRunning => "Tablet.NoGame",
                GuardVerdict.GameNotForeground => "Tablet.GameBehind",
                GuardVerdict.CooldownActive => "Tablet.TooFast",
                _ => "Tablet.Refused",
            }),
        };
    }

    public void Stop() => runtime.SetKillSwitch(true);

    /// <summary>Le vaisseau, ou <c>null</c> si le pilote ne veut pas l'envoyer à sa tablette.</summary>
    internal static object? ShipOf(TabletSettings? settings, TelemetryLink telemetry, Func<string, string> translate)
    {
        if (settings is not { ShowShip: true } || telemetry.Phase == TelemetryPhase.Off)
        {
            return null;
        }

        ShipSnapshot ship = telemetry.Snapshot;

        return new
        {
            name = ship.InVehicle ? ship.VehicleName : null,
            note = !telemetry.IsLive ? translate("Tablet.NoShip")
                : ship.InVehicle ? null
                : translate("Tablet.OnFoot"),
            states = ship.Observations(),
            readings = ShipReadout.From(ship).Select(r => new
            {
                label = translate(r.LabelKey),
                value = r.Text(translate),
                tone = r.Tone.ToString().ToLowerInvariant(),
            }).ToArray(),
        };
    }

    private object Offer(ShopOffer offer)
    {
        int days = offer.AgeInDays(DateTimeOffset.UtcNow);

        return new
        {
            price = offer.Buy,
            place = offer.Location,
            shop = offer.Shop,
            age = days == 0
                ? translate("Shop.Today")
                : string.Format(CultureInfo.InvariantCulture, translate("Shop.DaysAgo"), days),
            old = days > ShopOffer.OldAfterDays,
        };
    }

    private IReadOnlyList<CommandDefinition> Offered() => TabletButtons.From(runtime.Catalog, runtime.Bindings);

    /// <summary>Une catégorie que le pilote a inventée garde le nom qu'il lui a donné.</summary>
    private string GroupName(string category) =>
        GroupKeys.Contains(category) ? translate("Tablet.Group." + category) : category;

    /// <summary>Les catégories du catalogue livré qui ont des boutons.</summary>
    public static readonly HashSet<string> GroupKeys = new(StringComparer.Ordinal)
    {
        "power", "shields", "weapons", "ship", "landing", "flight", "navigation", "quantum", "combat",
        "targeting", "scanning", "mining", "salvage", "camera", "communication", "immersion", "macro",
    };
}
