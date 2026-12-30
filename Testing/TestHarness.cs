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
using System.Runtime.InteropServices;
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

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
        private const int Minimize = 6;

        /// <summary>
        /// L'essai ne doit pas gêner qui utilise l'ordinateur : ni son, ni fenêtre au premier plan.
        /// </summary>
        internal static void StayOutOfTheWay()
        {
            AudioListener.volume = 0f;
            // Le jeu se met en pause quand sa fenêtre perd le premier plan.
            Application.runInBackground = true;

            IntPtr window = GetForegroundWindow();
            GetWindowThreadProcessId(window, out uint owner);
            if (owner == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) ShowWindow(window, Minimize);
        }

        internal static void Tick()
        {
            StayOutOfTheWay();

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
                case "place": Place(arg.Split(' ')); break;
                case "press": Press(arg == "secondary"); break;
                case "key": Key(arg); break;
                case "goto": GoTo(arg.Split(' ')); break;
                case "find": Find(arg); break;
                case "interact": Interact(arg); break;
                case "focus": Focus(); break;
                case "dump": Dump(); break;
                default: Log("commande inconnue"); break;
            }
        }

        private static float Number(string text) =>
            float.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        private static readonly HashSet<KeyCode> _down = new HashSet<KeyCode>();
        private static int _keyFrame = -1;

        internal static bool Simulated(KeyCode key) => Time.frameCount == _keyFrame && _down.Contains(key);

        /// <summary>« key F1 », « key Ctrl+N » : appuie pour le mod à l'image suivante.</summary>
        private static void Key(string arg)
        {
            _down.Clear();
            foreach (string part in arg.Split('+'))
            {
                _down.Add(part == "Ctrl" ? KeyCode.LeftControl
                    : part == "Shift" ? KeyCode.LeftShift
                    : (KeyCode)Enum.Parse(typeof(KeyCode), part));
            }
            _keyFrame = Time.frameCount + 1;

            // HotkeyManager ne regarde les touches que si « une touche quelconque » est enfoncée.
            AccessTools.Field(typeof(Input.HotkeyManager), "_anyKeyAtAll").SetValue(null, true);
            AccessTools.Field(typeof(Input.HotkeyManager), "_anyKeyAtAllFrame").SetValue(null, _keyFrame);
            _waitUntil = Time.unscaledTime + 0.6f;
        }

        private static void GoTo(string[] parts) =>
            SingletonBehaviour<ScenePortalManager>.Instance.ChangeScene(
                new Vector2(Number(parts[1]), Number(parts[2])), parts[0]);

        private static MonoBehaviour[] OfType(string type) =>
            UnityEngine.Object.FindObjectsOfType<MonoBehaviour>()
                .Where(m => m.GetType().Name == type)
                .OrderBy(m => Vector3.Distance(m.transform.position, Player.Instance.transform.position))
                .ToArray();

        private static void Find(string type)
        {
            foreach (MonoBehaviour m in OfType(type).Take(15))
                Log($"  {m.name} en {m.transform.position}");
        }

        /// <summary>Se place sous l'objet le plus proche de ce type et l'utilise.</summary>
        private static void Interact(string type)
        {
            MonoBehaviour target = OfType(type).FirstOrDefault();
            if (target == null) { Log("introuvable"); return; }
            Player.Instance.transform.position = target.transform.position + new Vector3(0f, -1.4f, 0f);
            AccessTools.Method(target.GetType(), "Interact").Invoke(target, new object[] { 0 });
        }

        /// <summary>Textes et contrôles du panneau d'inventaire affiché, avec leur chemin.</summary>
        private static void Dump()
        {
            var panels = (List<Transform>)AccessTools.Field(typeof(PlayerInventory), "_panels")
                .GetValue(Player.Instance.PlayerInventory);
            for (int i = 0; i < panels.Count; i++)
            {
                if (!panels[i].gameObject.activeInHierarchy) continue;
                Log($"panneau {i} : {panels[i].name}");
                foreach (Transform node in panels[i].GetComponentsInChildren<Transform>(false))
                {
                    var text = node.GetComponent<TMPro.TextMeshProUGUI>();
                    var control = node.GetComponent<UnityEngine.UI.Selectable>();
                    bool value = control is UnityEngine.UI.Toggle || control is UnityEngine.UI.Slider
                                 || control is TMPro.TMP_Dropdown || control is UnityEngine.UI.Dropdown;
                    if (text == null && !value) continue;

                    string path = node.name;
                    for (Transform up = node.parent; up != null && up != panels[i]; up = up.parent)
                        path = up.name + "/" + path;
                    Log($"  {(value ? control.GetType().Name : "texte")} {path}"
                        + $" ({node.position.x:F0},{node.position.y:F0}) {text?.text}");
                }
            }
        }

        private static void Focus()
        {
            var system = UnityEngine.EventSystems.EventSystem.current;
            GameObject selected = system != null ? system.currentSelectedGameObject : null;
            Log("sélection : " + (selected != null ? selected.name : "aucune"));
        }

        /// <summary>Pose un décor (un coffre : 10110) à côté du joueur, décalage en unités monde.</summary>
        private static void Place(string[] parts)
        {
            int id = int.Parse(parts[0]);
            float dx = parts.Length > 2 ? Number(parts[1]) : 0f;
            float dy = parts.Length > 2 ? Number(parts[2]) : 1.5f;
            Vector3 at = Player.Instance.transform.position + new Vector3(dx, dy, 0f);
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

    /// <summary>Fait croire au mod qu'une touche vient d'être enfoncée, le temps d'une image.</summary>
    /// <summary>
    /// Le jeu se remet en pause après chaque chargement quand l'option « arrière-plan » est
    /// décochée : fenêtre réduite, l'essai s'arrêtait là.
    /// </summary>
    [HarmonyPatch(typeof(Wish.Settings), nameof(Wish.Settings.RunInBackground), MethodType.Getter)]
    internal static class KeepRunningPatch
    {
        private static void Postfix(ref bool __result) => __result = true;
    }

    [HarmonyPatch]
    internal static class SimulatedKeyPatch
    {
        private static IEnumerable<MethodBase> TargetMethods() => new MethodBase[]
        {
            AccessTools.Method(typeof(UnityEngine.Input), "GetKeyDown", new[] { typeof(KeyCode) }),
            AccessTools.Method(typeof(UnityEngine.Input), "GetKey", new[] { typeof(KeyCode) }),
        };

        private static void Postfix(KeyCode key, ref bool __result)
        {
            if (TestHarness.Simulated(key)) __result = true;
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
