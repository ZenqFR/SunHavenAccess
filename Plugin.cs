using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using SunHavenAccess.Speech;
using SunHavenAccess.Patches;
using SunHavenAccess.Config;
using SunHavenAccess.Localization;
using SunHavenAccess.Farming;
using SunHavenAccess.Info;

namespace SunHavenAccess
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.kleitz.sunhavenaccess";
        public const string PluginName = "Sun Haven Access";
        public const string PluginVersion = "0.1.0";

        internal static ManualLogSource Log;
        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;
#if TESTHARNESS
            Testing.TestHarness.StayOutOfTheWay(); // avant le premier son du jeu
#endif

            // Sun Haven détruit lui-même les objets qu'il ne reconnaît pas (confirmé
            // empiriquement), y compris l'objet hébergeant BepInEx et donc notre plugin.
            // On indique au plus tôt quel objet protéger, avant même que Harmony ne soit
            // initialisé, pour réduire au minimum la fenêtre de vulnérabilité.
            NoKillPatch.ProtectedRoot = gameObject.transform.root.gameObject;

            ModConfig.Init(Config);
            // Le bip de bord de la navigation lit son état ici plutôt que d'interroger la config
            // à chaque pression (il peut être déclenché plusieurs fois par seconde).
            Speech.UiSound.Enabled = ModConfig.EdgeSound.Value;
            Menus.TooltipReader.BriefMode = ModConfig.BriefMode.Value;
            ModConfig.BriefMode.SettingChanged += (_, _) => Menus.TooltipReader.BriefMode = ModConfig.BriefMode.Value;
            ModConfig.EdgeSound.SettingChanged += (_, _) => Speech.UiSound.Enabled = ModConfig.EdgeSound.Value;
            TolkSpeech.Init(Log);
            FarmingAnnouncer.Init();
            CombatStateAnnouncer.Init();
            QuestAnnouncer.Init();

            // Classe par classe, et non `PatchAll()` : celui-ci s'arrête au premier point
            // d'accroche introuvable, et une seule méthode renommée par une mise à jour du jeu
            // désactivait alors tous les patches suivants — la parole comprise.
            _harmony = new Harmony(PluginGuid);
            int failed = 0;
            foreach (System.Type type in AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
            {
                try { _harmony.CreateClassProcessor(type).Patch(); }
                catch (System.Exception e)
                {
                    failed++;
                    Log.LogError($"Point d'accroche {type.Name} non posé : {e}");
                }
            }

            Log.LogInfo($"{PluginName} {PluginVersion} chargé.");
            string helpKey = Strings.KeyName(ModConfig.Help.Value);
            TolkSpeech.Speak(SunHavenAccess.Localization.Language.T(
                $"Mod d'accessibilité Sun Haven chargé. Touche {helpKey} pour l'aide.",
                $"Sun Haven Access loaded. Press {helpKey} for help."), true);
            if (failed > 0)
                TolkSpeech.Speak(SunHavenAccess.Localization.Language.T(
                    "Attention : certaines annonces sont désactivées, le jeu a changé.",
                    "Warning: some announcements are disabled, the game has changed."), false);
        }

        private void OnDestroy()
        {
            // IMPORTANT : on NE dépatch PAS ici. Sun Haven détruit l'objet hébergeant le
            // plugin très tôt en conditions normales (indépendamment de notre volonté,
            // malgré NoKillPatch) ; si on désinstalle nos patches Harmony à ce moment-là,
            // plus rien ne fonctionne jamais, y compris nos points d'accroche censés faire
            // tourner le mod à chaque frame (voir TickDriverPatch). On laisse donc les
            // patches actifs pour le reste de la session — ils ne dépendent pas de la survie
            // de cet objet particulier.
        }
    }
}
