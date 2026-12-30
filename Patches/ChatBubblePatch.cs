using HarmonyLib;
using QFSW.QC;
using UnityEngine;
using Wish;
using SunHavenAccess.Localization;
using SunHavenAccess.Speech;
using SunHavenAccess.Util;

namespace SunHavenAccess.Patches
{
    /// <summary>
    /// Les bulles de discussion au-dessus des personnages : les répliques de PNJ en passant.
    ///
    /// Le texte seul ne suffit pas : à l'écran, la bulle est ancrée au-dessus de celui qui parle,
    /// et c'est cette position qui dit qui s'exprime. `SetupNotification` reçoit justement le
    /// transform de l'émetteur en premier paramètre ; on s'en sert pour le nommer.
    ///
    /// Les bulles des JOUEURS sont ignorées ici : elles ne portent que des messages de tchat, que
    /// <see cref="ChatLogPatch"/> lit déjà avec le nom. Les lire aux deux endroits faisait entendre
    /// chaque message deux fois.
    /// </summary>
    [HarmonyPatch(typeof(ChatBubble), "SetupNotification")]
    public static class ChatBubblePatch
    {
        private static void Postfix(Transform parent, string text) =>
            PatchGuard.Run("ChatBubble", () => Announce(parent, text));

        private static void Announce(Transform parent, string text)
        {
            if (parent != null && parent.GetComponentInParent<Player>() != null) return;

            string clean = TextUtil.Clean(text);
            if (string.IsNullOrWhiteSpace(clean)) return;

            string speaker = SpeakerName(parent);
            TolkSpeech.Speak(
                string.IsNullOrWhiteSpace(speaker) ? clean : Language.Pair(speaker, clean),
                interrupt: false);
        }

        /// <summary>
        /// Qui parle, d'après l'objet auquel la bulle est accrochée — en remontant la hiérarchie,
        /// la bulle étant souvent rattachée à un point d'ancrage enfant du personnage.
        ///
        /// Renvoie null si rien de reconnaissable ne s'y trouve : la réplique est alors lue sans
        /// nom, ce qui reste préférable à un nom inventé.
        /// </summary>
        private static string SpeakerName(Transform parent)
        {
            if (parent == null) return null;

            try
            {
                NPCAI npc = parent.GetComponentInParent<NPCAI>();
                if (npc != null)
                {
                    string npcName = TextUtil.Clean(npc.LocalizedActualNPCName);
                    if (!string.IsNullOrWhiteSpace(npcName)) return npcName;
                }
            }
            catch { }

            return null;
        }
    }

    /// <summary>
    /// Le journal de tchat : tout ce qui s'y inscrit passe par `QuantumConsole.LogPlayerText`,
    /// messages des autres joueurs comme avis de connexion. Un seul patch couvre les trois chemins
    /// du jeu, au lieu d'un seul d'entre eux.
    /// </summary>
    [HarmonyPatch(typeof(QuantumConsole), "LogPlayerText")]
    public static class ChatLogPatch
    {
        private static void Postfix(object[] __args) =>
            PatchGuard.Run("ChatLog", () => Announce(__args != null && __args.Length > 0 ? __args[0] as string : null));

        private static void Announce(string line)
        {
            string clean = TextUtil.Clean(line);
            if (string.IsNullOrWhiteSpace(clean)) return;

            // L'avis « untel Connected! » envoyé à la connexion double l'annonce d'arrivée.
            if (clean.EndsWith("ed!") && clean.Contains(I2.Loc.ScriptLocalization.Connect)) return;

            string spoken = clean;
            int colon = clean.IndexOf(':');
            if (colon > 0 && colon < 30)
            {
                string name = clean.Substring(0, colon).Trim();
                string message = clean.Substring(colon + 1).Trim();
                if (message.Length == 0) return;

                spoken = name == GameSave.CurrentCharacter?.characterName
                    ? Language.T($"Envoyé : {message}", $"Sent: {message}")
                    : Language.T($"{name} écrit : {message}", $"{name} writes: {message}");
            }

            // Sans interruption : un message qui arrive pendant qu'on écoute autre chose ne doit
            // pas couper la parole, contrairement à une alerte de combat.
            TolkSpeech.Speak(spoken, interrupt: false);
        }
    }
}
