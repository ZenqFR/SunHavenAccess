using System.Collections.Generic;
using System.IO;
using Mirror;
using UnityEngine;
using UnityEngine.SceneManagement;
using Wish;
using SunHavenAccess.Localization;
using SunHavenAccess.Util;

namespace SunHavenAccess.Info
{
    /// <summary>
    /// Qui sont les autres joueurs, et où.
    ///
    /// La liste des participants est tenue par le jeu (`NetworkLobbyManager.GamePlayers`). C'est
    /// la seule source du NOM du personnage : l'objet `Player` ne porte que son nom technique
    /// Unity. C'est aussi la seule qui ne perde pas un partenaire quand il change de zone, et qui
    /// sache dans quelle zone il est — le jeu garde les joueurs d'autres cartes en mémoire, à des
    /// coordonnées qui ne veulent rien dire ici.
    /// </summary>
    internal static class Party
    {
        internal static bool Active =>
            GameManager.Multiplayer && Player.Instance != null && NetworkManager.singleton is NetworkLobbyManager;

        /// <summary>Tous les participants, soi compris.</summary>
        internal static IEnumerable<NetworkGamePlayer> All()
        {
            if (!Active) yield break;
            foreach (NetworkGamePlayer participant in ((NetworkLobbyManager)NetworkManager.singleton).GamePlayers.Values)
            {
                if (participant != null) yield return participant;
            }
        }

        internal static bool IsSelf(NetworkGamePlayer participant) =>
            participant.isLocalPlayer || (participant.player != null && participant.player == Player.Instance);

        /// <summary>Les autres participants.</summary>
        internal static IEnumerable<NetworkGamePlayer> Others()
        {
            foreach (NetworkGamePlayer participant in All())
            {
                if (!IsSelf(participant)) yield return participant;
            }
        }

        internal static string Name(NetworkGamePlayer participant)
        {
            string name = participant != null ? TextUtil.Clean(participant.playerName) : null;
            return string.IsNullOrWhiteSpace(name)
                ? Language.T("Un autre joueur", "Another player")
                : name;
        }

        private static NetworkGamePlayer Find(Player player)
        {
            if (player == null) return null;
            foreach (NetworkGamePlayer participant in All())
            {
                if (participant.player == player) return participant;
            }
            return null;
        }

        /// <summary>Le nom de personnage d'un joueur présent dans le monde.</summary>
        internal static string NameOf(Player player) => Name(Find(player));

        /// <summary>
        /// Ce joueur est-il dans la même zone que soi ? Vrai quand on ne peut pas le savoir, pour ne
        /// jamais cacher à tort quelqu'un qui est là.
        /// </summary>
        internal static bool SameArea(Player player)
        {
            if (player == null || player == Player.Instance) return true;
            NetworkGamePlayer participant = Find(player);
            return participant == null || SameArea(participant);
        }

        internal static bool SameArea(NetworkGamePlayer participant) =>
            participant.scene <= 0 || participant.scene == ScenePortalManager.ActiveSceneIndex;

        /// <summary>Le nom de la zone où se trouve un participant, ou null.</summary>
        internal static string AreaName(NetworkGamePlayer participant)
        {
            if (participant.scene <= 0) return null;
            try
            {
                string path = SceneUtility.GetScenePathByBuildIndex(participant.scene);
                return string.IsNullOrEmpty(path)
                    ? null
                    : SceneNames.Translate(Path.GetFileNameWithoutExtension(path));
            }
            catch { return null; }
        }
    }
}
