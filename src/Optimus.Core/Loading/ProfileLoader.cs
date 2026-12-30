using System.Text.Json;
using Optimus.Core.Domain.Profiles;
using Optimus.Core.Localization;

namespace Optimus.Core.Loading;

/// <summary>Réglages d'un utilisateur.</summary>
/// <param name="Id">Identifiant du profil.</param>
/// <param name="DisplayName">Nom affiché.</param>
/// <param name="PreferredCopilot">Copilote actif.</param>
/// <param name="Language">Langue de l'interface ET de la voix : une seule valeur pour les deux.</param>
/// <param name="VoiceInput">Mode d'écoute et réglages de capture.</param>
/// <param name="KillSwitchKey">Raccourci d'arrêt d'urgence.</param>
/// <param name="SimulationMode">Mode simulation actif au démarrage.</param>
/// <param name="RequireGameForeground">Exiger le focus du jeu avant d'envoyer une entrée.</param>
/// <param name="ConfirmDangerous">Confirmer les commandes marquées dangereuses.</param>
/// <param name="Telemetry">
/// Télémétrie officielle du jeu. Éteinte par défaut : tout fonctionne sans elle, et la phrase de
/// passe ne figure pas ici — c'est un secret, il est chiffré à part.
/// </param>
/// <param name="Shop">La boutique. Ne télécharge rien d'elle-même par défaut.</param>
public sealed record UserProfile(
    string Id,
    string DisplayName,
    string PreferredCopilot,
    VoiceInputSettings VoiceInput,
    string Language = Localization.Language.Fallback,
    string KillSwitchKey = "CTRL+ALT+PAUSE",
    bool SimulationMode = false,
    bool RequireGameForeground = true,
    bool ConfirmDangerous = true,
    Ai.AiSettings? Ai = null,
    string? ActiveBindingProfile = null,
    Api.ApiSettings? Api = null,
    Speech.WhisperSettings? Whisper = null,
    Game.TelemetrySettings? Telemetry = null,
    Shop.ShopSettings? Shop = null,
    Tablet.TabletSettings? Tablet = null)
{
    public static UserProfile Default { get; } =
        new("default", "Pilote", "optimus", VoiceInputSettings.Default);
}

/// <summary>Lecture d'un profil utilisateur.</summary>
public static class ProfileLoader
{
    public static LoadResult<UserProfile> Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        List<LoadIssue> issues = new();

        if (!File.Exists(path))
        {
            issues.Add(new LoadIssue(path, null, "Profile not found, defaults applied."));
            return new LoadResult<UserProfile>(UserProfile.Default, issues);
        }

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement root = document.RootElement;

        VoiceInputSettings voiceInput = VoiceInputSettings.Default;

        if (root.TryGetProperty("voice_input", out JsonElement voice) && voice.ValueKind == JsonValueKind.Object)
        {
            string? rawMode = GetString(voice, "mode");
            ListeningMode mode = rawMode?.ToLowerInvariant() switch
            {
                "always_on" or "alwayson" or "active" => ListeningMode.AlwaysOn,
                "push_to_talk" or "pushtotalk" or "ptt" => ListeningMode.PushToTalk,
                null => ListeningMode.AlwaysOn,
                _ => Unknown(rawMode, issues, path),
            };

            voiceInput = new VoiceInputSettings(
                mode,
                GetString(voice, "push_to_talk_key") ?? "INSERT",
                GetBool(voice, "require_wake_word_in_push_to_talk") ?? false,
                GetDouble(voice, "confidence_threshold") ?? 0.65,
                GetDouble(voice, "noise_floor") ?? 0.35,
                GetString(voice, "input_device_id"));
        }

        UserProfile profile = new(
            GetString(root, "id") ?? Path.GetFileNameWithoutExtension(path),
            GetString(root, "display_name") ?? "Pilote",
            GetString(root, "preferred_copilot") ?? "optimus",
            voiceInput,
            Localization.Language.Resolve(GetString(root, "language")),
            GetString(root, "hotkeys", "kill_switch") ?? "CTRL+ALT+PAUSE",
            GetBool(root, "safety", "simulation_mode") ?? false,
            GetBool(root, "safety", "require_game_foreground") ?? true,
            GetBool(root, "safety", "confirm_dangerous") ?? true,
            ReadAi(root),
            GetString(root, "active_binding_profile"),
            ReadApi(root),
            ReadWhisper(root),
            ReadTelemetry(root),
            new Shop.ShopSettings(GetBool(root, "shop", "daily_update") ?? false),
            ReadTablet(root));

        return new LoadResult<UserProfile>(profile, issues);
    }

    /// <summary>
    /// Un mode inconnu ne bloque pas le démarrage : on retombe sur l'écoute permanente, qui est
    /// le défaut, et l'anomalie remonte dans le rapport de chargement.
    /// </summary>
    private static ListeningMode Unknown(string? raw, List<LoadIssue> issues, string path)
    {
        issues.Add(new LoadIssue(path, "voice_input.mode", $"Unknown mode “{raw}”, always-on listening applied."));
        return ListeningMode.AlwaysOn;
    }

    /// <summary>
    /// Réglages de l'étage conversationnel.
    ///
    /// Absent du fichier vaut désactivé : c'est l'exigence §84, et le comportement par défaut
    /// doit être celui qui ne dépend de rien.
    /// </summary>
    /// <summary>
    /// Lit la section « whisper ». Absente, l'étage de parole libre reste éteint.
    /// </summary>
    private static Speech.WhisperSettings ReadWhisper(JsonElement root)
    {
        if (!root.TryGetProperty("whisper", out JsonElement whisper)
            || whisper.ValueKind != JsonValueKind.Object)
        {
            return Speech.WhisperSettings.Disabled;
        }

        Speech.WhisperMode mode = GetString(whisper, "mode")?.ToLowerInvariant() switch
        {
            "rejected" or "rejets" => Speech.WhisperMode.Rejected,
            "always" or "tout" => Speech.WhisperMode.Always,
            _ => Speech.WhisperMode.Off,
        };

        return new Speech.WhisperSettings(
            mode,
            GetString(whisper, "model") ?? "base",
            GetInt(whisper, "threads") ?? 0,
            GetBool(whisper, "trim_context") ?? false);
    }

    /// <summary>
    /// Lit la section « api ». Absente, l'API reste éteinte — c'est le défaut voulu.
    /// </summary>
    private static Game.TelemetrySettings ReadTelemetry(JsonElement root)
    {
        if (!root.TryGetProperty("telemetry", out JsonElement telemetry)
            || telemetry.ValueKind != JsonValueKind.Object)
        {
            return Game.TelemetrySettings.Disabled;
        }

        return new Game.TelemetrySettings(
            GetBool(telemetry, "enabled") ?? false,
            GetInt(telemetry, "port") ?? Game.TelemetrySettings.Disabled.Port,
            ReadAlarms(telemetry));
    }

    /// <summary>Les alertes coupées, par leur nom. Un nom inconnu est ignoré.</summary>
    private static Game.ShipAlarm ReadAlarms(JsonElement telemetry)
    {
        Game.ShipAlarm muted = Game.ShipAlarm.None;

        if (telemetry.TryGetProperty("muted_alerts", out JsonElement names) && names.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement name in names.EnumerateArray())
            {
                if (name.ValueKind == JsonValueKind.String
                    && Enum.TryParse(name.GetString(), ignoreCase: true, out Game.ShipAlarm alarm))
                {
                    muted |= alarm;
                }
            }
        }

        return muted;
    }

    private static Tablet.TabletSettings ReadTablet(JsonElement root) =>
        !root.TryGetProperty("tablet", out JsonElement tablet) || tablet.ValueKind != JsonValueKind.Object
            ? Tablet.TabletSettings.Disabled
            : new Tablet.TabletSettings(
                GetBool(tablet, "enabled") ?? false,
                GetInt(tablet, "port") is int port and >= 1024 and <= 65535
                    ? port
                    : Tablet.TabletSettings.Disabled.Port,
                GetBool(tablet, "show_ship") ?? false);

    private static Api.ApiSettings ReadApi(JsonElement root)
    {
        if (!root.TryGetProperty("api", out JsonElement api) || api.ValueKind != JsonValueKind.Object)
        {
            return Api.ApiSettings.Disabled;
        }

        return new Api.ApiSettings(
            GetBool(api, "enabled") ?? false,
            GetInt(api, "port") ?? 8731,
            GetInt(api, "executions_per_minute") ?? 30);
    }

    private static Ai.AiSettings ReadAi(JsonElement root)
    {
        if (!root.TryGetProperty("ai", out JsonElement ai) || ai.ValueKind != JsonValueKind.Object)
        {
            return Ai.AiSettings.Disabled;
        }

        int budget = ai.TryGetProperty("call_budget", out JsonElement value)
                     && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : 200;

        return new Ai.AiSettings(
            GetBool(ai, "enabled") ?? false,
            GetString(ai, "provider") ?? "ollama",
            GetString(ai, "endpoint") ?? "http://localhost:11434",
            GetString(ai, "model") ?? "llama3.1",
            budget);
    }

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? GetString(JsonElement element, string parent, string property) =>
        element.TryGetProperty(parent, out JsonElement container) ? GetString(container, property) : null;

    private static int? GetInt(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int number)
            ? number
            : null;

    private static double? GetDouble(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetDouble(out double number)
            ? number
            : null;

    private static bool? GetBool(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(property, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    private static bool? GetBool(JsonElement element, string parent, string property) =>
        element.TryGetProperty(parent, out JsonElement container) ? GetBool(container, property) : null;
}
