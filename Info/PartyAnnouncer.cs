using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Wish;
using SunHavenAccess.Cursor;
using SunHavenAccess.Localization;
using SunHavenAccess.Speech;

namespace SunHavenAccess.Info
{
    /// <summary>
    /// La coopération : qui arrive, qui part, qui veut dormir, et où est chacun.
    ///
    /// Un joueur voyant sait d'un coup d'œil s'il est seul, où est son partenaire, et lit le
    /// compteur « 1/2 » quand l'autre s'est couché. Sans ces annonces, on attendait indéfiniment
    /// que la journée se termine sans savoir qu'il manquait quelqu'un.
    ///
    /// La détection compare les participants d'un instant à l'autre, sans s'accrocher à un
    /// événement réseau : ce que contient la liste du jeu fait foi, quel que soit le chemin qui
    /// l'y a mis.
    /// </summary>
    public static class PartyAnnouncer
    {
        private const float Interval = 1f;

        /// <summary>
        /// Participants connus, par leur numéro réseau, avec leur nom — qu'il faut retenir pour
        /// pouvoir nommer celui qui vient de partir.
        /// </summary>
        private static readonly Dictionary<uint, string> _known = new Dictionary<uint, string>();

        private static readonly HashSet<uint> _sleeping = new HashSet<uint>();

        /// <summary>
        /// Vrai une fois le premier relevé fait. À l'arrivée dans une partie déjà peuplée, les
        /// joueurs présents ne « rejoignent » pas : ils sont là.
        /// </summary>
        private static bool _seeded;

        /// <summary>
        /// Les participants n'apparaissent pas tous au même instant à la connexion : on attend un
        /// peu avant de considérer qu'un nouveau venu est une arrivée.
        /// </summary>
        private static float _seedUntil;

        private static float _nextCheck;

        public static void Tick()
        {
            if (Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + Interval;

            // Hors partie coopérative, il n'y a personne à suivre, et le prochain retour doit
            // repartir d'une page blanche.
            if (!Party.Active)
            {
                _seeded = false;
                _seedUntil = 0f;
                _known.Clear();
                _sleeping.Clear();
                return;
            }

            if (_seedUntil == 0f) _seedUntil = Time.unscaledTime + 5f;

            var present = new Dictionary<uint, NetworkGamePlayer>();
            foreach (NetworkGamePlayer other in Party.Others())
            {
                // Le nom arrive par le réseau un instant après le joueur lui-même.
                if (!string.IsNullOrWhiteSpace(other.playerName)) present[other.netId] = other;
            }

            foreach (var pair in present)
            {
                if (_known.ContainsKey(pair.Key)) continue;
                _known[pair.Key] = Party.Name(pair.Value);
                if (_seeded)
                    TolkSpeech.Speak(Language.T($"{_known[pair.Key]} a rejoint la partie.",
                                                $"{_known[pair.Key]} joined the game."), false);
            }

            foreach (uint id in _known.Keys.Where(k => !present.ContainsKey(k)).ToList())
            {
                TolkSpeech.Speak(Language.T($"{_known[id]} a quitté la partie.",
                                            $"{_known[id]} left the game."), false);
                _known.Remove(id);
                _sleeping.Remove(id);
            }

            CheckSleep(present);
            if (Time.unscaledTime >= _seedUntil) _seeded = true;
        }

        /// <summary>« Untel s'est couché, 1 sur 2. » — ce que le jeu n'affiche qu'en chiffres.</summary>
        private static void CheckSleep(Dictionary<uint, NetworkGamePlayer> others)
        {
            int total = 0, asleep = 0;
            foreach (NetworkGamePlayer participant in Party.All())
            {
                total++;
                if (participant.sleeping) asleep++;
            }

            foreach (var pair in others)
            {
                bool sleeping = pair.Value.sleeping;
                if (sleeping == _sleeping.Contains(pair.Key)) continue;

                if (sleeping) _sleeping.Add(pair.Key);
                else _sleeping.Remove(pair.Key);

                // Au matin tout le monde se lève d'un coup : la fin de journée le dit déjà.
                if (!sleeping && asleep == 0) continue;

                string name = Party.Name(pair.Value);
                TolkSpeech.Speak(sleeping
                    ? Language.T($"{name} veut dormir. {asleep} sur {total} au lit.",
                                 $"{name} wants to sleep. {asleep} of {total} in bed.")
                    : Language.T($"{name} s'est relevé. {asleep} sur {total} au lit.",
                                 $"{name} got up. {asleep} of {total} in bed."), false);
            }
        }

        /// <summary>
        /// Où sont les autres : distance et direction dans la même zone, nom de la zone sinon.
        /// </summary>
        public static void AnnounceStatus()
        {
            if (!Party.Active)
            {
                TolkSpeech.Speak(Language.T("Vous ne jouez pas en coopération.",
                                            "You are not playing co-op."), true);
                return;
            }

            var lines = new List<string>();
            foreach (NetworkGamePlayer other in Party.Others())
                lines.Add(Describe(other));

            TolkSpeech.Speak(lines.Count == 0
                ? Language.T("Vous êtes seul dans la partie.", "You are alone in the game.")
                : string.Join(" ", lines), true);
        }

        internal static string Describe(NetworkGamePlayer other)
        {
            string name = Party.Name(other);
            string where;

            if (Party.SameArea(other) && other.player != null && Player.Instance != null)
            {
                Vector3 delta = other.player.transform.position - Player.Instance.transform.position;
                int distance = Mathf.RoundToInt(new Vector2(delta.x, delta.y / 1.4142135f).magnitude);
                string bearing = Strings.BearingName(delta);
                where = distance <= 1
                    ? Language.T("juste à côté", "right next to you")
                    : Language.T($"à {distance} cases, {bearing}", $"{distance} tiles away, {bearing}");
            }
            else
            {
                string area = Party.AreaName(other);
                where = area != null
                    ? Language.T($"dans une autre zone : {area}", $"in another area: {area}")
                    : Language.T("dans une autre zone", "in another area");
            }

            string bed = other.sleeping ? Language.T(", au lit", ", in bed") : string.Empty;
            return $"{name}, {where}{bed}.";
        }
    }
}
