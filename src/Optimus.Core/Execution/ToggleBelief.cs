using Optimus.Core.Domain.Commands;

namespace Optimus.Core.Execution;

/// <summary>
/// Ce qu'Optimus <b>croit</b> savoir de l'état des bascules.
///
/// Sans cette mémoire, « éteins les lumières » n'est qu'un synonyme d'« allume les lumières » :
/// la touche est la même, elle inverse, et demander l'extinction alors que tout est déjà éteint
/// rallume. Avec elle, Optimus s'abstient et le dit.
///
/// Le mot <i>croit</i> est à prendre au pied de la lettre <b>tant que le jeu ne parle pas</b>.
/// C'était la décision D32 : rien ne remontait du jeu, et cette mémoire n'enregistrait que les
/// commutations qu'Optimus avait lui-même provoquées. Que le pilote touche la même fonction au
/// clavier, et elle devenait fausse sans que rien ne le signale.
///
/// D'où la porte de sortie, qui reste le point important : <b>redemander la même chose passe
/// outre</b>. Un pilote à qui l'on répond « c'est déjà éteint » alors que ça ne l'est pas répète
/// son ordre, et il est alors exécuté. Une croyance erronée coûte donc un aller-retour, jamais
/// un blocage — c'est ce qui rend le pari acceptable.
///
/// <b>Depuis la télémétrie officielle, le pari devient facultatif.</b> <see cref="Observer"/>
/// branche une source de vérité — le jeu lui-même — consultée <i>avant</i> la mémoire. Mais elle
/// reste nulle par défaut, et tout ce qui précède continue alors de s'appliquer mot pour mot : un
/// pilote qui n'active pas la télémétrie obtient exactement le copilote d'avant, pas une version
/// amoindrie de celui d'après. C'est la raison d'être de cette indirection plutôt que d'un champ
/// rempli à la construction.
///
/// La mémoire ne retient que les commandes sans action dirigée liée : lorsque
/// <c>v_lights_off</c> a une touche, la renvoyer est sans danger et il n'y a rien à supposer. Une
/// mesure du jeu, elle, vaut pour les deux.
/// </summary>
public sealed class ToggleBelief
{
    private readonly Dictionary<string, bool> _believed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _refusedOnce = new(StringComparer.Ordinal);

    /// <summary>
    /// Source de vérité, quand il y en a une.
    ///
    /// Rend l'état réel d'une bascule, ou <c>null</c> pour « le jeu n'en dit rien » — ce qui
    /// couvre aussi bien la commande hors table que le vaisseau dépourvu de l'organe. Nulle tant
    /// que le pilote n'a pas activé la télémétrie, et remise à nul dès qu'elle décroche : une
    /// source muette doit redevenir une absence de source, jamais un flot de <c>null</c> qui
    /// écraserait la mémoire.
    ///
    /// Déléguée plutôt que stockée parce que l'état change vingt fois par seconde et que recopier
    /// à ce rythme un dictionnaire que personne ne lit serait du travail perdu.
    /// </summary>
    public Func<string, bool?>? Observer { get; set; }

    /// <summary>
    /// Ce qu'Optimus tient pour vrai : l'observation si le jeu la fournit, la mémoire sinon,
    /// <c>null</c> si ni l'un ni l'autre.
    ///
    /// L'ordre compte. Le jeu passe devant parce qu'une mesure vaut mieux qu'un souvenir : si le
    /// pilote a éteint ses feux au clavier, la mémoire dit encore « allumés » et seule
    /// l'observation peut la contredire.
    /// </summary>
    public bool? Believed(string commandId)
    {
        if (Observer?.Invoke(commandId) is bool observed)
        {
            return observed;
        }

        return _believed.TryGetValue(commandId, out bool value) ? value : null;
    }

    /// <summary>Vrai lorsqu'une source de vérité est branchée et répond pour cette commande.</summary>
    public bool IsObserved(string commandId) => Observer?.Invoke(commandId) is not null;

    /// <summary>
    /// Vrai si la demande n'a visiblement rien à changer. Le second appel identique retourne
    /// faux : le pilote insiste, c'est qu'on se trompait.
    ///
    /// <b>La porte de sortie survit à la télémétrie, et c'est volontaire.</b> On pourrait croire
    /// qu'un état mesuré autorise à tenir bon : si le jeu dit « allumés », refuser « éteins » une
    /// seconde fois serait juste, et obéir rallumerait ce que le pilote veut éteindre. Mais CIG
    /// annonce une API sans compatibilité ascendante : le jour où un champ est renommé, la table
    /// de correspondance se trompe en silence, et un refus inflexible enfermerait le pilote hors
    /// de sa propre commande sans recours. Une répétition de trop est un désagrément ; une
    /// commande devenue inatteignable est une panne. On garde le désagrément.
    /// </summary>
    public bool IsRedundant(string commandId, CommandPolarity polarity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandId);

        if (polarity == CommandPolarity.Neutral)
        {
            return false;
        }

        string key = Key(commandId, polarity);

        if (_refusedOnce.Contains(key))
        {
            _refusedOnce.Remove(key);
            return false;
        }

        bool wanted = polarity == CommandPolarity.On;

        if (Believed(commandId) != wanted)
        {
            return false;
        }

        _refusedOnce.Add(key);
        return true;
    }

    /// <summary>Enregistre une commutation effectivement envoyée au jeu.</summary>
    public void RecordApplied(string commandId, CommandPolarity polarity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandId);

        _refusedOnce.Remove(Key(commandId, CommandPolarity.On));
        _refusedOnce.Remove(Key(commandId, CommandPolarity.Off));

        if (polarity != CommandPolarity.Neutral)
        {
            _believed[commandId] = polarity == CommandPolarity.On;
            return;
        }

        // Une bascule sans sens annonce : on inverse ce que l'on croyait, et si l'on ne croyait
        // rien on continue de ne rien croire plutot que de deviner.
        if (_believed.TryGetValue(commandId, out bool current))
        {
            _believed[commandId] = !current;
        }
    }

    /// <summary>
    /// Oublie tout. À appeler quand le jeu redémarre : le vaisseau est reparti d'un état neuf,
    /// et une croyance héritée de la session précédente serait fausse plus souvent que juste.
    /// </summary>
    public void Forget()
    {
        _believed.Clear();
        _refusedOnce.Clear();
    }

    private static string Key(string commandId, CommandPolarity polarity) => $"{commandId}:{polarity}";
}
