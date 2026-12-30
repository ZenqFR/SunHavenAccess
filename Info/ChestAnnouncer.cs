using System.Reflection;
using UnityEngine;
using Wish;
using SunHavenAccess.Config;
using SunHavenAccess.Localization;
using SunHavenAccess.Speech;
using SunHavenAccess.Util;

namespace SunHavenAccess.Info
{
    /// <summary>
    /// Dit qu'un coffre s'ouvre, ce qu'il contient, et qu'il se referme.
    ///
    /// Sans cela, l'ouverture était muette : rien ne distinguait un coffre vide d'un coffre plein,
    /// ni même d'une touche restée sans effet.
    ///
    /// Sondage plutôt que patch : les paquets (`HungryMonster`) redéfinissent `Interact` et
    /// n'ouvrent leur écran qu'après un dialogue, et un autre joueur peut refermer le coffre par
    /// le réseau. Lire les deux champs du jeu couvre tous ces chemins, pour un coût nul.
    /// </summary>
    internal static class ChestAnnouncer
    {
        private static bool _wasOpen;
        private static float _announceAt;
        private static int _hintsGiven;
        private static FieldInfo _handlerField;

        /// <summary>Nombre d'ouvertures où les touches sont rappelées, avant de se taire.</summary>
        private const int HintCount = 3;

        internal static void Tick()
        {
            bool open = ChestState.IsOpen;

            if (open != _wasOpen)
            {
                _wasOpen = open;
                if (open)
                {
                    // Laisser le jeu remplir les emplacements et poser sa propre sélection.
                    _announceAt = Time.unscaledTime + 0.3f;
                }
                else
                {
                    _announceAt = 0f;
                    if (Player.Instance != null)
                        TolkSpeech.Speak(Language.T("Coffre fermé.", "Chest closed."), true);
                }
            }

            if (_announceAt == 0f || Time.unscaledTime < _announceAt) return;
            _announceAt = 0f;
            Announce();
        }

        private static void Announce()
        {
            Inventory contents = ChestState.Contents;
            if (contents == null) return;

            var totals = ChestState.Totals(contents, 0, contents.Items.Count - 1, out _);
            int free = ChestState.FreeSlots(contents);
            Chest chest = OpenChest();

            string title = Title(chest);
            string body;

            if (chest is HungryMonster && BundleReader.IsOpen())
            {
                string key = Strings.KeyName(ModConfig.BundleStatus.Value);
                body = Language.T($"{key} dit ce qu'il manque.", $"{key} tells what is missing.");
                TolkSpeech.Speak(Language.T($"Paquet ouvert. {body}", $"Bundle open. {body}"), true);
                return;
            }

            body = totals.Count == 0
                ? Language.T($"Vide, {free} emplacements.", $"Empty, {free} slots.")
                : Language.T(
                    $"{ChestState.Describe(totals, 8)}. {free} emplacements libres.",
                    $"{ChestState.Describe(totals, 8)}. {free} free slots.");

            string hints = string.Empty;
            if (_hintsGiven < HintCount)
            {
                _hintsGiven++;
                string store = Strings.KeyName(ModConfig.StoreInChests.Value);
                string summary = Strings.KeyName(ModConfig.AnnounceContents.Value);
                hints = Language.T(
                    $" Flèches pour parcourir, Contrôle flèche gauche ou droite pour passer au sac. " +
                    $"Entrée prend ou pose, Maj Entrée transfère la pile, Contrôle Entrée prend un seul. " +
                    $"{store} range le sac ici, {summary} redit le contenu, Échap ferme.",
                    $" Arrows to browse, Control left or right arrow to switch to the backpack. " +
                    $"Enter picks up or puts down, Shift Enter transfers the stack, Control Enter takes one. " +
                    $"{store} stores your backpack here, {summary} repeats the contents, Escape closes.");
            }

            TolkSpeech.Speak(Language.T($"{title} ouvert. {body}{hints}", $"{title} open. {body}{hints}"), true);
        }

        /// <summary>« Coffre », complété du nom que le joueur lui a donné.</summary>
        private static string Title(Chest chest)
        {
            string kind = chest switch
            {
                BankChest => Language.T("Coffre de banque", "Bank chest"),
                Hopper => Language.T("Trémie", "Hopper"),
                AnimalFeeder => Language.T("Mangeoire", "Feeder"),
                AutoCollector => Language.T("Collecteur", "Collector"),
                _ => Language.T("Coffre", "Chest"),
            };

            string name = TextUtil.Clean(ChestState.Name(chest));
            bool named = !string.IsNullOrWhiteSpace(name) && name != "Chest";
            return named ? $"{kind} {name}" : kind;
        }

        /// <summary>Le coffre dont l'écran est affiché, d'après `UIHandler`.</summary>
        private static Chest OpenChest()
        {
            try
            {
                _handlerField ??= typeof(UIHandler).GetField("externalUIHandler",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                return _handlerField?.GetValue(UIHandler.Instance) as Chest;
            }
            catch { return null; }
        }
    }
}
