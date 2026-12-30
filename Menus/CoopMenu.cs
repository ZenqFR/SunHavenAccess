using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mirror;
using Steamworks;
using UnityEngine;
using Wish;
using SunHavenAccess.Info;
using SunHavenAccess.Localization;
using SunHavenAccess.Patches;
using SunHavenAccess.Speech;

namespace SunHavenAccess.Menus
{
    /// <summary>
    /// La coopération au clavier et à la voix : rejoindre un ami, l'inviter, savoir où il est.
    ///
    /// Le jeu délègue tout à la fenêtre d'amis Steam, dessinée par-dessus le jeu : aucun lecteur
    /// d'écran ne la voit. « Rejoindre » était donc une impasse complète. On interroge Steam
    /// directement et l'on présente les amis en liste vocale ; la suite (choix du personnage,
    /// connexion) reprend le chemin normal du jeu, celui d'une invitation acceptée.
    /// </summary>
    internal static class CoopMenu
    {
        private const string Owner = "Coop";

        private static Callback<LobbyInvite_t> _inviteReceived;

        /// <summary>Invitations reçues pendant cette session : ami → partie.</summary>
        private static readonly Dictionary<CSteamID, CSteamID> _invites = new Dictionary<CSteamID, CSteamID>();

        private static bool _wasHosting;
        private static float _nextCheck;

        internal static void Tick()
        {
            if (Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + 1f;

            if (!SteamReady) return;
            _inviteReceived ??= Callback<LobbyInvite_t>.Create(OnInvite);

            bool hosting = Hosting && Player.Instance != null;
            if (hosting && !_wasHosting)
            {
                TolkSpeech.Speak(Language.T(
                    $"Partie coopérative ouverte. {StatusKey} pour inviter un ami.",
                    $"Co-op game open. {StatusKey} to invite a friend."), false);
            }
            _wasHosting = hosting;
        }

        private static readonly FieldInfo SteamInstance = AccessTools.Field(typeof(SteamManager), "s_instance");

        /// <summary>
        /// Steam est-il prêt ? `SteamManager.Initialized` ne se contente pas de répondre : sans
        /// gestionnaire, il en CRÉE un et l'accroche à « SharedManager ». Appelé dès les premières
        /// images, il initialisait Steam à la place du jeu puis plantait, l'accroche n'existant pas
        /// encore. On ne le consulte donc que lorsqu'il ne peut plus rien casser.
        /// </summary>
        internal static bool SteamReady
        {
            get
            {
                bool exists = SteamInstance?.GetValue(null) is SteamManager manager && manager != null;
                return (exists || GameObject.Find("SharedManager") != null) && SteamManager.Initialized;
            }
        }

        private static string StatusKey =>
            "Ctrl+" + Strings.KeyName(Config.ModConfig.NextNpc.Value);

        private static bool Hosting =>
            GameManager.Multiplayer && NetworkServer.active && SteamLobby.selectedLobby != CSteamID.Nil;

        private static void OnInvite(LobbyInvite_t invite) => PatchGuard.Run("CoopInvite", () =>
        {
            if (invite.m_ulGameID != SteamUtils.GetAppID().m_AppId) return;
            var friend = new CSteamID(invite.m_ulSteamIDUser);
            _invites[friend] = new CSteamID(invite.m_ulSteamIDLobby);
            string name = SteamFriends.GetFriendPersonaName(friend);
            TolkSpeech.Speak(Language.T(
                $"{name} vous invite à jouer. Au menu principal, choisissez Multijoueur puis Rejoindre.",
                $"{name} invites you to play. From the main menu, choose Multiplayer then Join."), false);
        });

        // ---------- Combats à plusieurs ----------

        private static PartyUI _party;
        private static string _partyMessage;

        /// <summary>
        /// « Untel a lancé un combat, voulez-vous le rejoindre ? » : une fenêtre à deux boutons,
        /// muette et hors d'atteinte du clavier, qui laissait le partenaire seul face au boss.
        /// </summary>
        [HarmonyPatch(typeof(PartyUI), nameof(PartyUI.RequestToStartPartyEvent))]
        internal static class PartyRequestPatch
        {
            private static void Postfix(PartyUI __instance, string message) =>
                PatchGuard.Run("PartyEvent", () =>
                {
                    _party = __instance;
                    _partyMessage = message.Contains("Slime Boss")
                        ? Language.T("Un joueur a commencé le combat contre le Roi des gelées.", "A player has begun the Slime Boss.")
                        : message.Contains("Arena")
                            ? Language.T("Un joueur a commencé l'arène.", "A player has begun the Arena.")
                            : Util.TextUtil.Clean(message);
                    OpenPartyRequest();
                });
        }

        [HarmonyPatch(typeof(PartyUI), nameof(PartyUI.AcceptPartyEvent))]
        internal static class PartyAcceptPatch
        {
            private static void Postfix() => _party = null;
        }

        [HarmonyPatch(typeof(PartyUI), nameof(PartyUI.DeclinePartyEvent))]
        internal static class PartyDeclinePatch
        {
            private static void Postfix() => _party = null;
        }

        [HarmonyPatch(typeof(PartyUI), "OnWaitingForOtherPlayersStart")]
        internal static class WaitingPatch
        {
            private static void Postfix() => PatchGuard.Run("PartyWaiting", () =>
                TolkSpeech.Speak(Language.T("En attente des autres joueurs.", "Waiting for the other players."), false));
        }

        private static void OpenPartyRequest()
        {
            PartyUI party = _party;
            if (party == null) return;

            ListMenu.Open(_partyMessage, new List<string>
                {
                    Language.T("Rejoindre le combat", "Join the fight"),
                    Language.T("Refuser", "Decline")
                },
                index =>
                {
                    if (party == null) return;
                    if (index == 0) party.AcceptPartyEvent();
                    else
                    {
                        party.DeclinePartyEvent();
                        TolkSpeech.Speak(Language.T("Refusé.", "Declined."), true);
                    }
                },
                owner: Owner);
        }

        // ---------- En partie ----------

        /// <summary>Où sont les autres, et — pour l'hôte — inviter des amis.</summary>
        internal static void OpenStatus()
        {
            if (!Party.Active || !SteamReady)
            {
                PartyAnnouncer.AnnounceStatus();
                return;
            }

            var entries = new List<string>();
            var actions = new List<Action>();

            foreach (NetworkGamePlayer other in Party.Others())
            {
                entries.Add(PartyAnnouncer.Describe(other));
                actions.Add(null);
            }
            if (entries.Count == 0)
            {
                entries.Add(Language.T("Vous êtes seul dans la partie.", "You are alone in the game."));
                actions.Add(null);
            }
            if (_party != null)
            {
                entries.Add(Language.T("Répondre à l'appel au combat", "Answer the call to fight"));
                actions.Add(OpenPartyRequest);
            }
            if (Hosting)
            {
                entries.Add(Language.T("Inviter un ami Steam", "Invite a Steam friend"));
                actions.Add(OpenInvite);
            }

            ListMenu.Open(Language.T("Coopération", "Co-op"), entries,
                index => actions[index]?.Invoke(),
                owner: Owner,
                keepOpen: index => actions[index] == null);
        }

        private static void OpenInvite()
        {
            var entries = new List<string>();
            var friends = new List<CSteamID>();

            foreach (CSteamID friend in Friends())
            {
                if (SteamFriends.GetFriendPersonaState(friend) == EPersonaState.k_EPersonaStateOffline) continue;
                string name = SteamFriends.GetFriendPersonaName(friend);
                bool playing = Playing(friend, out _);
                entries.Add(playing ? Language.T($"{name}, sur Sun Haven", $"{name}, playing Sun Haven") : name);
                // Ceux qui sont déjà sur le jeu en tête : ce sont eux qu'on cherche.
                if (playing)
                {
                    friends.Insert(0, friend);
                    entries.Insert(0, entries[entries.Count - 1]);
                    entries.RemoveAt(entries.Count - 1);
                }
                else friends.Add(friend);
            }

            if (entries.Count == 0)
            {
                TolkSpeech.Speak(Language.T("Aucun ami Steam en ligne.", "No Steam friend online."), true);
                return;
            }

            ListMenu.Open(Language.T("Inviter", "Invite"), entries,
                index =>
                {
                    bool sent = SteamMatchmaking.InviteUserToLobby(SteamLobby.selectedLobby, friends[index]);
                    string name = SteamFriends.GetFriendPersonaName(friends[index]);
                    TolkSpeech.Speak(sent
                        ? Language.T($"Invitation envoyée à {name}.", $"Invitation sent to {name}.")
                        : Language.T($"L'invitation à {name} n'est pas partie.", $"The invitation to {name} failed."), true);
                },
                owner: Owner,
                keepOpen: index => true);
        }

        // ---------- Menu principal ----------

        /// <summary>La liste des parties à rejoindre, à la place de la fenêtre Steam.</summary>
        internal static void OpenJoin()
        {
            var entries = new List<string>();
            var actions = new List<Action>();
            var others = new List<string>();

            foreach (CSteamID friend in Friends())
            {
                string name = SteamFriends.GetFriendPersonaName(friend);
                bool playing = Playing(friend, out CSteamID lobby);
                if (_invites.TryGetValue(friend, out CSteamID invited)) lobby = invited;

                if (lobby.IsValid() && lobby.IsLobby())
                {
                    entries.Add(_invites.ContainsKey(friend)
                        ? Language.T($"Rejoindre {name}, qui vous invite", $"Join {name}, who invited you")
                        : Language.T($"Rejoindre {name}", $"Join {name}"));
                    CSteamID target = lobby;
                    actions.Add(() => Join(target, name));
                }
                else if (playing)
                {
                    others.Add(Language.T($"{name} joue à Sun Haven, sans partie à rejoindre",
                                          $"{name} is playing Sun Haven, with no game to join"));
                }
            }

            int joinable = entries.Count;
            foreach (string line in others)
            {
                entries.Add(line);
                actions.Add(null);
            }

            entries.Add(Language.T("Actualiser la liste", "Refresh the list"));
            actions.Add(OpenJoin);
            entries.Add(Language.T("Ouvrir la fenêtre d'amis Steam", "Open the Steam friends window"));
            actions.Add(() => SteamFriends.ActivateGameOverlay("friends"));

            string title = joinable == 0
                ? Language.T("Rejoindre : aucune partie d'ami trouvée", "Join: no friend's game found")
                : Language.T("Rejoindre une partie", "Join a game");

            ListMenu.Open(title, entries,
                index => actions[index]?.Invoke(),
                owner: Owner,
                keepOpen: index => actions[index] == null || actions[index] == (Action)OpenJoin);
        }

        private static void Join(CSteamID lobby, string name)
        {
            MainMenuController menu = MainMenuController.Instance;
            if (menu == null || menu.steamMenu == null) return;

            TolkSpeech.Speak(Language.T(
                $"Partie de {name}. Choisissez votre personnage.",
                $"{name}'s game. Choose your character."), true);
            menu.SetMultiplayer();
            menu.steamMenu.SetSelectedLobby(lobby);
            menu.LoadSinglePlayerMenu();
        }

        private static IEnumerable<CSteamID> Friends()
        {
            int count = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
            for (int i = 0; i < count; i++)
                yield return SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
        }

        private static bool Playing(CSteamID friend, out CSteamID lobby)
        {
            lobby = CSteamID.Nil;
            if (!SteamFriends.GetFriendGamePlayed(friend, out FriendGameInfo_t game)) return false;
            if (game.m_gameID.AppID() != SteamUtils.GetAppID()) return false;
            lobby = game.m_steamIDLobby;
            return true;
        }
    }

    /// <summary>« Rejoindre » ouvre notre liste au lieu de la fenêtre Steam.</summary>
    [HarmonyPatch(typeof(MainMenuController), nameof(MainMenuController.Connect))]
    internal static class JoinButtonPatch
    {
        private static bool Prefix()
        {
            if (!CoopMenu.SteamReady) return true;
            GameManager.Host = false;
            PatchGuard.Run("CoopJoin", CoopMenu.OpenJoin);
            return false;
        }
    }

    /// <summary>Même chose quand le choix du personnage mène à la connexion sans partie désignée.</summary>
    [HarmonyPatch(typeof(MainMenuController), nameof(MainMenuController.LoadConnectMenu))]
    internal static class ConnectMenuPatch
    {
        private static bool Prefix()
        {
            if (!CoopMenu.SteamReady || SteamLobby.selectedLobby != CSteamID.Nil) return true;
            PatchGuard.Run("CoopJoin", CoopMenu.OpenJoin);
            return false;
        }
    }
}
