#if TESTHARNESS
// Banc d'essai, compilé UNIQUEMENT avec `dotnet build -p:TestHarness=true` : jamais dans la
// version distribuée. Il lit des commandes dans BepInEx/SunHavenAccess-test/cmd.txt, les joue
// dans le jeu, et consigne ce que le mod aurait dit. Aucune sauvegarde n'est écrite et rien
// n'est prononcé.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Wish;

namespace SunHavenAccess.Testing
{
    internal static class TestHarness
    {
        private static readonly string Folder = Path.Combine(BepInEx.Paths.BepInExRootPath, "SunHavenAccess-test");
        private static readonly Queue<string> _queue = new Queue<string>();
        private static float _waitUntil;

        /// <summary>Le module en cours d'exécution, pour savoir qui a parlé.</summary>
        internal static string Module;

        internal static void Log(string line)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(Path.Combine(Folder, "log.txt"),
                    $"{Time.realtimeSinceStartup,8:F1}  {line.Replace("\n", " ")}"
                    + (Module != null && Module != "TestHarness" ? $"  [{Module}]\n" : "\n"));
            }
            catch { }
        }

        internal static void Tick()
        {
            // Le jeu se met en pause quand sa fenêtre perd le premier plan.
            Application.runInBackground = true;

            string file = Path.Combine(Folder, "cmd.txt");
            if (File.Exists(file))
            {
                foreach (string line in File.ReadAllLines(file))
                    if (!string.IsNullOrWhiteSpace(line)) _queue.Enqueue(line.Trim());
                File.Delete(file);
            }

            if (_queue.Count == 0 || Time.unscaledTime < _waitUntil) return;

            string command = _queue.Dequeue();
            Log("> " + command);
            try { Run(command); }
            catch (Exception e) { Log("ERREUR " + (e is TargetInvocationException t ? t.InnerException : e)); }
        }

        private static void Run(string command)
        {
            string[] parts = command.Split(new[] { ' ' }, 2);
            string arg = parts.Length > 1 ? parts[1] : "";

            switch (parts[0])
            {
                case "wait": _waitUntil = Time.unscaledTime + float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture); break;
                case "shot": ScreenCapture.CaptureScreenshot(Path.Combine(Folder, arg + ".png")); _waitUntil = Time.unscaledTime + 1f; break;
                case "load": Load(arg, false); break;
                case "host": Load(arg, true); break;
                case "call": Call(arg); break;
                case "state": State(); break;
                case "bag": Dump(Player.Instance.Inventory); break;
                case "chests": Chests(); break;
                case "openchest": Nearest().Interact(0); break;
                case "closeui": UIHandler.Instance.CloseInventory(false); UIHandler.Instance.CloseExternalUI(); break;
                case "openbag": UIHandler.Instance.OpenInventory(); break;
                case "give": Player.Instance.Inventory.AddItem(int.Parse(arg.Split(' ')[0]), int.Parse(arg.Split(' ')[1]), sendNotification: false); break;
                case "tp": Player.Instance.transform.position = Nearest().transform.position + new Vector3(0f, -1.4f, 0f); break;
                case "select": Select(arg); break;
                case "chat": QFSW.QC.QuantumConsole.Instance.LogPlayerText(arg); break;
                case "quit": Application.Quit(); break;
                case "menu": Menu(); break;
                case "pick": Pick(int.Parse(arg)); break;
                case "place": Place(int.Parse(arg)); break;
                case "press": Press(arg == "secondary"); break;
                default: Log("commande inconnue"); break;
            }
        }

        /// <summary>Pose un décor (un coffre : 10110) une case au-dessus du joueur.</summary>
        private static void Place(int id)
        {
            Vector3 at = Player.Instance.transform.position + new Vector3(0f, 1.5f, 0f);
            var subTile = new Vector3Int(Mathf.RoundToInt(at.x * 6f), Mathf.RoundToInt(at.y / 1.4142135f * 6f), 0);
            SingletonBehaviour<GameManager>.Instance.SetDecorationSubTile(subTile, id, new byte[0],
                sendPlaceEvent: true, saveDecoration: false, animation: false,
                onDecorationPlaced: decoration =>
                {
                    if (decoration != null) decoration.OnPlaced();
                    Log(decoration != null ? "posé : " + decoration.name : "pose refusée");
                });
        }

        /// <summary>Ce que fait Entrée (ou Maj/Ctrl+Entrée) sur l'emplacement sélectionné.</summary>
        private static void Press(bool secondary)
        {
            GameObject selected = UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject;
            Log("= " + Info.ItemActions.TryActivate(selected, secondary));
        }

        private static object ListField(string name) =>
            AccessTools.Field(typeof(Menus.ListMenu), name).GetValue(null);

        private static void Menu()
        {
            if (!Menus.ListMenu.IsOpen) { Log("aucune liste"); return; }
            var entries = (List<string>)ListField("_entries");
            Log($"liste « {ListField("_title")} » ({Menus.ListMenu.Owner})");
            for (int i = 0; i < entries.Count; i++) Log($"  [{i}] {entries[i]}");
        }

        private static void Pick(int index)
        {
            AccessTools.Field(typeof(Menus.ListMenu), "_index").SetValue(null, index);
            AccessTools.Method(typeof(Menus.ListMenu), "Activate").Invoke(null, null);
        }

        private static void Load(string backup, bool host)
        {
            GameSaveData data = SaveLoadingSystem.LoadFullSaveFile("Backups/" + backup);
            if (data == null) { Log("sauvegarde introuvable"); return; }

            GameSave save = SingletonBehaviour<GameSave>.Instance;
            save.Saves.Add(data);
            int index = save.Saves.Count - 1;
            MainMenuController menu = MainMenuController.Instance;

            if (host)
            {
                menu.SetMultiplayer();
                GameManager.Host = true;
                save.LoadCharacter(index);
                menu.steamMenu.SetLobbyType("Private");
                menu.steamMenu.HostLobby();
            }
            else
            {
                menu.SetSinglePlayer();
                menu.PlayGame(index);
            }
        }

        private static void Call(string target)
        {
            string[] parts = target.Split(new[] { ' ' }, 2);
            int dot = parts[0].LastIndexOf('.');
            Type type = typeof(Plugin).Assembly.GetTypes().First(t => t.Name == parts[0].Substring(0, dot));
            MethodInfo method = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .First(m => m.Name == parts[0].Substring(dot + 1)
                            && m.GetParameters().Length == (parts.Length > 1 ? parts[1].Split(',').Length : 0));
            object[] values = parts.Length > 1
                ? parts[1].Split(',').Select((v, i) => Convert.ChangeType(v, method.GetParameters()[i].ParameterType)).ToArray()
                : null;
            object result = method.Invoke(null, values);
            if (method.ReturnType != typeof(void)) Log("= " + result);
        }

        private static void State()
        {
            Player p = Player.Instance;
            Log(p == null
                ? "au menu"
                : $"scène={ScenePortalManager.ActiveSceneName} position={p.transform.position} "
                  + $"inventaire={UIHandler.InventoryOpen} coffre={Info.ChestState.IsOpen} multi={GameManager.Multiplayer}");
        }

        private static void Dump(Inventory inventory)
        {
            for (int i = 0; i < inventory.Items.Count; i++)
            {
                var slot = inventory.Items[i];
                if (slot?.item != null && slot.item.ID() > 0 && slot.amount > 0)
                    Log($"  {i}: {Info.ItemNames.Get(slot.item.ID())} x{slot.amount} (id {slot.item.ID()})");
            }
        }

        private static Chest Nearest() => UnityEngine.Object.FindObjectsOfType<Chest>()
            .OrderBy(c => Vector3.Distance(c.transform.position, Player.Instance.transform.position))
            .First();

        private static void Chests()
        {
            foreach (Chest c in UnityEngine.Object.FindObjectsOfType<Chest>())
                Log($"  {c.GetType().Name} {c.name} à {Vector3.Distance(c.transform.position, Player.Instance.transform.position):F0}");
        }

        /// <summary>« select bag 3 » ou « select chest 0 » : donne le focus à un emplacement.</summary>
        private static void Select(string arg)
        {
            string[] parts = arg.Split(' ');
            Inventory wanted = parts[0] == "chest" ? ItemIcon.ExternalInventory : ItemIcon.PrimaryInventory;
            int number = int.Parse(parts[1]);
            ItemIcon icon = UnityEngine.Object.FindObjectsOfType<ItemIcon>()
                .FirstOrDefault(i => i.GetComponentInParent<Slot>() is Slot s && s.inventory == wanted && s.slotNumber == number);
            Slot slot = UnityEngine.Object.FindObjectsOfType<Slot>()
                .FirstOrDefault(s => s.inventory == wanted && s.slotNumber == number);
            GameObject target = icon != null ? icon.gameObject : slot != null ? slot.gameObject : null;
            if (target == null) { Log("emplacement introuvable"); return; }
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(target);
            Log("sélection " + target.name);
        }
    }

    [HarmonyPatch]
    internal static class NoSavePatch
    {
        private static IEnumerable<MethodBase> TargetMethods() => new MethodBase[]
        {
            AccessTools.Method(typeof(SaveLoadingSystem), "SaveCache"),
            AccessTools.Method(typeof(SaveLoadingSystem), "WriteCharacterToFileStandalone"),
            AccessTools.Method(typeof(SaveLoadingSystem), "WriteRollingBackupToFileStandalone"),
            AccessTools.Method(typeof(GameSave), "RenameBackupFile"),
            AccessTools.Method(typeof(GameSave), "DeleteOldBackupFile"),
            AccessTools.Method(typeof(GameSave), "DeleteCharacterInternal"),
        };

        private static bool Prefix(MethodBase __originalMethod)
        {
            TestHarness.Log("écriture bloquée : " + __originalMethod.Name);
            return false;
        }
    }
}
#endif
