using UnityEngine;
using UnityEngine.EventSystems;
using SunHavenAccess.Speech;
using SunHavenAccess.Cursor;
using SunHavenAccess.Navigation;
using SunHavenAccess.Menus;
using SunHavenAccess.Localization;
using SunHavenAccess.Config;
using SunHavenAccess.Info;

namespace SunHavenAccess.Input
{
    /// <summary>
    /// Touches d'accessibilité. Chaque action utilise la touche définie dans le fichier de
    /// config du mod (voir Config/ModConfig.cs, modifiable dans
    /// BepInEx/config/com.kleitz.sunhavenaccess.cfg ou en jeu via le menu des raccourcis),
    /// vérifiée à la fois via UnityEngine.Input et via Rewired (le système d'input du jeu a sa
    /// propre lecture du clavier, séparée de celle d'Unity). Deux combinaisons Ctrl+touche
    /// (clic droit monde, action secondaire de menu) sont gérées ici directement, en dehors du
    /// système de config à touche unique.
    /// </summary>
    public static class HotkeyManager
    {
        public static void Tick()
        {
            // UN SEUL menu vocal à la fois. Ouvrir l'aide ou les raccourcis par-dessus une liste
            // en laissait deux « ouverts » : en refermant celui du dessus on retombait dans l'autre
            // sans l'avoir demandé, et chacun se croyait maître des flèches. On ferme donc la liste
            // avant d'ouvrir autre chose.
            if (Pressed(ModConfig.ShortcutsMenuToggle.Value) || Pressed(ModConfig.Help.Value))
            {
                ListMenu.Close();
            }

            // Le menu des raccourcis a la main exclusive tant qu'il est ouvert, pour que les
            // touches de navigation/validation ne déclenchent pas aussi les actions normales.
            if (Pressed(ModConfig.ShortcutsMenuToggle.Value))
            {
                ShortcutsMenu.Toggle();
                return;
            }
            if (ShortcutsMenu.IsOpen)
            {
                SuppressNativeNavigation(true); // les flèches ne doivent pas aussi bouger le jeu dessous
                ShortcutsMenu.Tick();
                return;
            }

            // Même règle pour l'aide : tant qu'elle est ouverte, elle capte seule le clavier.
            // Sans ça, parcourir les rubriques aux flèches piloterait aussi le curseur libre, et
            // Origine ou Fin déclencheraient le scanner par-dessus.
            if (Pressed(ModConfig.Help.Value))
            {
                HelpMenu.Toggle();
                return;
            }
            if (HelpMenu.IsOpen)
            {
                // La navigation native est neutralisée pendant la consultation : si l'aide est
                // ouverte par-dessus un menu du jeu, les flèches ne doivent pas déplacer aussi la
                // sélection dessous — on reviendrait à l'aide fermée sur un autre élément que
                // celui qu'on avait laissé.
                SuppressNativeNavigation(true);
                HelpMenu.Tick();
                return;
            }

            // Une liste vocale ouverte (quêtes, relations, compétences) capte seule le clavier,
            // pour la même raison que l'aide : sans ça, la parcourir aux flèches piloterait aussi
            // le curseur libre, et Origine ou Fin déclencheraient le scanner par-dessus.
            if (ListMenu.IsOpen)
            {
                SuppressNativeNavigation(true);
                ListMenu.Tick();
                return;
            }

            // Une saisie de texte du mod tient le clavier à elle seule, et pour la même raison que
            // le champ de saisie du jeu juste en dessous : taper « p » dans un nom de point favori
            // annoncerait la position, « o » l'horloge, « c » ouvrirait le tchat. On sort AVANT
            // toute lecture de touche — c'est TextPrompt lui-même qui lit les caractères.
            if (TextPrompt.IsOpen)
            {
                SuppressNativeNavigation(false);
                return;
            }

            // Pendant la frappe dans un champ de saisie, TOUTES les touches du mod sont
            // suspendues : sinon taper « p » dans le nom de son personnage annoncerait la
            // position, « o » l'horloge, « c » ouvrirait le tchat... Voir Menus/TextInputReader.cs.
            // On rétablit d'abord la navigation native, sinon elle resterait neutralisée pour
            // toute la durée de la saisie (et au-delà, puisqu'on sort avant d'y toucher).
            if (TextInputReader.IsTyping())
            {
                SuppressNativeNavigation(false);
                return;
            }

            // Répéter, ou TOUT revoir. Des appuis rapprochés remontent le fil d'un cran à chaque
            // fois ; Contrôle ouvre l'historique en liste, pour retrouver directement une
            // notification ou un message passé plutôt que de reculer vingt fois.
            if (Pressed(ModConfig.Repeat.Value))
            {
                if (CtrlHeld()) HistoryMenu.Open();
                else TolkSpeech.Repeat();
            }
            if (Pressed(ModConfig.DescribeFront.Value)) TileCursor.AnnounceFront();
            if (Pressed(ModConfig.Position.Value)) TileCursor.AnnouncePosition();
            // Personnage proche, ou — avec Ctrl — où sont les autres joueurs.
            if (Pressed(ModConfig.NextNpc.Value))
            {
                if (CtrlHeld()) CoopMenu.OpenStatus(); else NPCFinder.AnnounceNext();
            }
            if (Pressed(ModConfig.ToggleVerbosity.Value)) TileCursor.ToggleVerbosity();
            if (Pressed(ModConfig.TurnLeft.Value)) TileCursor.Turn(-1);
            if (Pressed(ModConfig.TurnRight.Value)) TileCursor.Turn(1);
            if (Pressed(ModConfig.TestTone.Value)) TestTone.Play(Plugin.Log);
            if (Pressed(ModConfig.MouseFollowToggle.Value)) MouseCursor.Toggle();
            if (Pressed(ModConfig.Clock.Value)) ClockAnnouncer.Announce();
            if (Pressed(ModConfig.Status.Value)) StatusAnnouncer.Announce();
            if (Pressed(ModConfig.FishingToneToggle.Value)) FishingToneCue.ToggleEnabled();
            if (Pressed(ModConfig.AnnounceQuests.Value)) QuestMenu.Open();
            if (Pressed(ModConfig.AnnounceRelationships.Value)) RelationshipAnnouncer.AnnounceAll();
            if (Pressed(ModConfig.AnnounceProfessions.Value)) ProfessionAnnouncer.AnnounceAll();
            if (Pressed(ModConfig.MapPreviousLocation.Value)) MapNavigator.OpenList();
            if (Pressed(ModConfig.MapNextLocation.Value)) MapNavigator.AnnounceNext();

            // Navigation de menu : flèches directionnelles (Haut/Gauche = précédent,
            // Bas/Droite = suivant, quelle que soit la touche exacte choisie en config, pour
            // que les deux paires fonctionnent par défaut). Ctrl+Entrée = clic droit,
            // vérifié EN PREMIER pour ne pas aussi déclencher le simple clic gauche.
            bool ctrl = CtrlHeld();

            // Apparence en création de personnage : même convention que le scanner (touche
            // seule = option, Ctrl+touche = catégorie).
            if (Pressed(ModConfig.AppearancePrevious.Value))
            {
                if (ctrl) CharacterAppearanceNavigator.PreviousCategory(); else CharacterAppearanceNavigator.PreviousOption();
            }
            if (Pressed(ModConfig.AppearanceNext.Value))
            {
                if (ctrl) CharacterAppearanceNavigator.NextCategory(); else CharacterAppearanceNavigator.NextOption();
            }
            if (Pressed(ModConfig.AnnounceSkillPoints.Value)) SkillTreeMenu.Open();
            if (Pressed(ModConfig.AnnounceFestivals.Value)) FestivalAnnouncer.AnnounceThisSeason();
            if (Pressed(ModConfig.SortBackpack.Value)) InventoryActions.SortBackpack();
            if (Pressed(ModConfig.AnnounceContents.Value)) InventoryActions.AnnounceContents();
            if (Pressed(ModConfig.StoreInChests.Value)) InventoryActions.StoreInNearbyChests();
            if (Pressed(ModConfig.ReadFullDescription.Value)) AnnounceFullDescription();
            if (Pressed(ModConfig.FreeCursorToggle.Value)) FreeTileCursor.Toggle();
            if (Pressed(ModConfig.FreeCursorRecenter.Value)) FreeTileCursor.Recenter();
            if (Pressed(ModConfig.StepMovement.Value)) StepMovement.Toggle();
            // Les favoris, ou — avec Ctrl — le geste du soir : aller au lit. Terminer sa journée
            // est l'action la plus répétée du jeu et l'une des plus pénibles à atteindre.
            if (Pressed(ModConfig.Interactions.Value)) InteractionsMenu.Open();
            if (Pressed(ModConfig.Favorites.Value))
            {
                if (ctrl) SleepAction.GoToBed(); else FavoritesMenu.Open();
            }
            if (Pressed(ModConfig.PlacementStatus.Value)) PlacementAssistant.AnnounceStatus();
            if (Pressed(ModConfig.HerdStatus.Value)) AnimalAnnouncer.AnnounceHerdStatus();
            if (Pressed(ModConfig.BundleStatus.Value)) BundleReader.AnnounceStatus();
            if (Pressed(ModConfig.BulletinBoardTasks.Value)) BulletinBoardReader.AnnounceNearest();
            if (Pressed(ModConfig.AnnounceSpells.Value)) SpellAnnouncer.AnnounceEquipped();
            if (Pressed(ModConfig.EquipSpell.Value)) SpellEquipMenu.Advance();
            if (Pressed(ModConfig.SettingsList.Value)) SettingsMenu.Open();
            if (Pressed(ModConfig.SaveList.Value)) SaveMenu.Open();

            // Ctrl+Tab / Ctrl+Maj+Tab : bascule directement d'onglet dans le menu principal
            // (Sac à dos, Arbre de compétences, Relations, Quêtes, Carte, Statistiques,
            // Paramètres) sans avoir à naviguer aux flèches toute la liste d'éléments pour
            // retrouver les boutons d'onglet, souvent tout en haut de l'écran.
            if (ctrl && UnityEngine.Input.GetKeyDown(KeyCode.Tab))
            {
                bool shift = UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift);
                // wrap:true — Ctrl+Tab est un geste de CYCLE (comme dans un navigateur), il fait
                // donc le tour ; les flèches gauche/droite dans la zone Onglets butent, elles,
                // sur un bip de bord comme partout ailleurs.
                ZoneNavigator.SwitchTab(shift ? -1 : 1, wrap: true);
            }

            // Certains écrans (arbre de compétences, choix de dialogue...) utilisent, EUX,
            // vraiment la sélection native d'Unity (contrairement au menu principal, piloté
            // uniquement à la souris) — trouvé en décompilant Wish.SkillNode : elle implémente
            // ISelectHandler/ISubmitHandler et déclenche elle-même l'infobulle native au
            // survol/sélection (déjà lue par TooltipReader). Si un objet est RÉELLEMENT
            // sélectionné là, Rewired pilote déjà les flèches/Entrée nativement pour cet
            // écran : faire AUSSI avancer notre propre liste MenuNavigator par-dessus créerait
            // deux systèmes de navigation concurrents désynchronisés (le joueur entendrait
            // l'annonce d'un élément différent de celui réellement sélectionné, ou une
            // validation déclenchée deux fois). On laisse donc le jeu gérer nativement dans ce
            // cas — FocusReader + TooltipReader s'occupent déjà d'annoncer les changements.
            bool nativeSelectionActive = EventSystem.current != null
                && EventSystem.current.currentSelectedGameObject != null
                && EventSystem.current.currentSelectedGameObject.activeInHierarchy;

            // Navigation directionnelle du mod (Menus/ZoneNavigator.cs) : flèches selon la
            // disposition visuelle réelle, avec des zones aux frontières nettes.
            bool directionalNav = ModConfig.TakeOverMenuArrows.Value && ZoneNavigator.IsActive();
            SuppressNativeNavigation(directionalNav);

            if (directionalNav)
            {
                // Un menu est ouvert : il a la PRIORITÉ ABSOLUE sur les flèches. Le curseur libre
                // ne doit jamais les lui voler — c'est exactement ce qui a cassé la navigation
                // deux fois par le passé.
                HandleDirectionalNavigation(ctrl);
            }
            else if (FreeTileCursor.Active)
            {
                // Hors menu, curseur libre actif : les flèches le déplacent case par case.
                if (UnityEngine.Input.GetKeyDown(KeyCode.UpArrow)) FreeTileCursor.Move(0, 1);
                else if (UnityEngine.Input.GetKeyDown(KeyCode.DownArrow)) FreeTileCursor.Move(0, -1);
                else if (UnityEngine.Input.GetKeyDown(KeyCode.LeftArrow)) FreeTileCursor.Move(-1, 0);
                else if (UnityEngine.Input.GetKeyDown(KeyCode.RightArrow)) FreeTileCursor.Move(1, 0);
                else if (Pressed(ModConfig.MenuActivate.Value)) FreeTileCursor.AnnounceCurrent();
            }
            else if (!nativeSelectionActive)
            {
                // Ctrl+Gauche/Droite ajuste un curseur (Slider) sélectionné (ex. couleurs en
                // création de personnage) — vérifié EN PREMIER pour que Ctrl+flèche n'avance/
                // recule pas AUSSI dans la liste des éléments du menu.
                if (ctrl && UnityEngine.Input.GetKeyDown(KeyCode.LeftArrow)) MenuNavigator.AdjustSlider(-1);
                else if (ctrl && UnityEngine.Input.GetKeyDown(KeyCode.RightArrow)) MenuNavigator.AdjustSlider(1);
                else if (Pressed(ModConfig.MenuPrevious.Value) || UnityEngine.Input.GetKeyDown(KeyCode.LeftArrow)) MenuNavigator.Previous();
                else if (Pressed(ModConfig.MenuNext.Value) || UnityEngine.Input.GetKeyDown(KeyCode.RightArrow)) MenuNavigator.Next();
                // EN PARTIE ET HORS MENU, ENTRÉE AGIT SUR LE MONDE.
                //
                // On arrive ici quand aucun menu n'a la main. Entrée y appelait pourtant
                // « valider l'élément de menu », qui n'avait rien à valider et répondait
                // « sélectionnez d'abord un élément avec les flèches » — une réponse absurde à
                // quelqu'un qui est simplement debout dans son champ. Le geste utile, à cet
                // instant, c'est de frapper la case devant soi.
                //
                // Le garde-fou est `Player.Instance` : hors partie (menu principal, choix et
                // création de personnage) il n'y a pas de joueur, et Entrée doit continuer à
                // valider les boutons — c'est ainsi qu'on charge un personnage. Les deux cas ne se
                // croisent jamais.
                bool inWorld = Wish.Player.Instance != null;

                if (ctrl && UnityEngine.Input.GetKeyDown(ModConfig.MenuActivate.Value))
                {
                    if (inWorld) MouseCursor.SimulateRightClick();
                    else MenuNavigator.SecondaryActivate();
                }
                else if (Pressed(ModConfig.MenuActivate.Value))
                {
                    if (inWorld)
                    {
                        // Même chemin que le clic gauche du pavé numérique : si le curseur libre
                        // est actif, on pointe d'abord la case visée, pour agir à distance.
                        FreeTileCursor.PointMouseAtCursor();
                        MouseCursor.SimulateLeftClick();
                    }
                    else MenuNavigator.Activate();
                }
            }

            // Clic droit dans le monde (souris directionnelle) : Ctrl + la touche configurée
            // (":" par défaut sur AZERTY) ou Ctrl+Slash ("/", même touche physique sur QWERTY).
            if (ctrl && (UnityEngine.Input.GetKeyDown(ModConfig.SimulateRightClick.Value) || UnityEngine.Input.GetKeyDown(KeyCode.Slash)))
            {
                MouseCursor.SimulateRightClick();
            }
            if (Pressed(ModConfig.SimulateLeftClick.Value))
            {
                // Curseur libre actif : on pointe d'abord la souris sur la case visée, pour agir
                // À DISTANCE plutôt que sur la case devant le personnage.
                FreeTileCursor.PointMouseAtCursor();
                MouseCursor.SimulateLeftClick();
            }

            // Scanner par catégories (PNJ, plantations, ressources, bâtiments...), même
            // convention que stardew-access : Page seule = élément, Ctrl+Page = catégorie,
            // Origine seule = info sur l'élément sélectionné, Ctrl+Origine = s'y rendre à pied
            // automatiquement, Fin = nombre trouvé.
            // Pas dans un menu : Origine et Fin y déclenchaient le scanner du monde, et Ctrl+Origine
            // lançait la marche automatique inventaire ouvert.
            if (!directionalNav) HandleScanner(ctrl);

            // Échap annule un cheminement automatique en cours, où qu'on soit (ne fait rien si
            // aucun cheminement n'est en cours, donc n'interfère pas avec les autres usages
            // d'Échap ailleurs dans le jeu).
            // Un trajet multi-zones s'annule EN ENTIER, pas étape par étape. Annuler le seul
            // cheminement en cours n'aurait rien réglé : le trajet aurait constaté l'arrêt et
            // relancé la marche vers la même porte, donnant l'impression d'un Échap ignoré.
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape) && (PathingController.IsPathing || Journey.InProgress))
            {
                bool wasTravelling = Journey.InProgress;
                Journey.Stop();
                PathingController.Cancel();

                if (wasTravelling && !PathingController.IsPathing)
                {
                    TolkSpeech.Speak(Language.T("Trajet annulé.", "Journey cancelled."), true);
                }
            }
        }

        private static void HandleScanner(bool ctrl)
        {
            if (Pressed(ModConfig.ScannerPageUp.Value))
            {
                if (ctrl) Scanner.PreviousCategory(); else Scanner.PreviousItem();
            }
            if (Pressed(ModConfig.ScannerPageDown.Value))
            {
                if (ctrl) Scanner.NextCategory(); else Scanner.NextItem();
            }
            // Origine / Ctrl+Origine : quand le curseur libre est actif, ces touches visent LA
            // CASE DU CURSEUR plutôt que la cible du scanner. Pas de nouvelle touche à retenir :
            // c'est le même geste (« décris » / « vas-y »), appliqué à ce qu'on vise réellement.
            if (Pressed(ModConfig.ScannerNearest.Value))
            {
                if (FreeTileCursor.Active)
                {
                    if (ctrl) FreeTileCursor.TravelToCursor(); else FreeTileCursor.AnnounceCurrent();
                }
                else if (ctrl) Scanner.TravelToCurrent();
                else Scanner.AnnounceInfo();
            }
            // Fin seule : la case de l'élément suivi. Ctrl+Fin : bascule entre tri par distance
            // et tri par nom — même convention que partout, la touche seule agit, Ctrl règle.
            if (Pressed(ModConfig.ScannerCount.Value))
            {
                if (ctrl) Scanner.ToggleSort(); else Scanner.AnnounceCount();
            }
        }

        /// <summary>
        /// Flèches en mode navigation directionnelle. Ctrl+flèche = saut vers la zone voisine,
        /// flèche seule = déplacement dans la zone courante (bip de bord si on bute).
        /// Entrée/Ctrl+Entrée sont gérés ici aussi : la validation NATIVE d'Unity est neutralisée
        /// pendant ce mode (voir SuppressNativeNavigation), c'est donc au mod de l'émettre.
        /// </summary>
        private static void HandleDirectionalNavigation(bool ctrl)
        {
            // Ctrl+gauche/droite sur un curseur (Slider) = ajuster sa valeur, PAS changer de
            // zone : c'est le seul cas où Ctrl+flèche ne veut pas dire "saut de zone", vérifié
            // en premier pour cette raison.
            bool onSlider = MenuNavigator.SelectedIsSlider();

            if (UnityEngine.Input.GetKeyDown(KeyCode.LeftArrow))
            {
                if (ctrl && onSlider) MenuNavigator.AdjustSelectedSlider(-1);
                else ZoneNavigator.Move(-1, 0, ctrl);
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.RightArrow))
            {
                if (ctrl && onSlider) MenuNavigator.AdjustSelectedSlider(1);
                else ZoneNavigator.Move(1, 0, ctrl);
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.UpArrow))
            {
                ZoneNavigator.Move(0, 1, ctrl);
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.DownArrow))
            {
                ZoneNavigator.Move(0, -1, ctrl);
            }

            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;

            // Pressed() plutôt que Input.GetKeyDown seul : le jeu lit le clavier via Rewired, qui
            // peut être le seul des deux à voir la touche (même convention que partout ailleurs).
            if (Pressed(ModConfig.MenuActivate.Value))
            {
                if (selected == null) TolkSpeech.Speak("Aucun élément sélectionné.", true);
                // Objets et emplacements d'abord : Entrée prend ou pose, Maj+Entrée transfère la
                // pile (le jeu lit lui-même la touche Maj), Ctrl+Entrée fait le clic droit.
                else if (ItemActions.TryActivate(selected, secondary: ctrl)) { }
                else if (ctrl) MenuNavigator.SecondaryActivateObject(selected);
                // Sur la barre d'onglets, valider OUVRE LA LISTE de l'onglet.
                //
                // Elle s'ouvrait auparavant d'elle-même au simple passage sur l'onglet, et
                // captait aussitôt les flèches : arriver sur l'arbre de compétences empêchait
                // d'atteindre Relations ou les suivants — signalé en jeu. Parcourir n'est pas
                // choisir. On passe donc devant les onglets librement, et l'on entre dans celui
                // qu'on veut.
                else if (ZoneNavigator.ClassifyZone(selected) == ZoneNavigator.Zone.Tabs
                         && TabListDriver.OpenForCurrentTab()) { }
                else MenuNavigator.ActivateObject(selected);
            }

            if (ctrl) return;

            // Rangée de chiffres (mêmes touches physiques en AZERTY qu'en QWERTY pour ces
            // KeyCode) : envoie/récupère l'objet de l'emplacement sélectionné vers/depuis le
            // slot de barre d'action correspondant.
            for (int i = 0; i < DigitKeys.Length; i++)
            {
                if (UnityEngine.Input.GetKeyDown(DigitKeys[i]))
                {
                    ZoneNavigator.QuickAssign(i);
                    break;
                }
            }
        }

        private static readonly KeyCode[] DigitKeys =
        {
            KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4, KeyCode.Alpha5,
            KeyCode.Alpha6, KeyCode.Alpha7, KeyCode.Alpha8, KeyCode.Alpha9, KeyCode.Alpha0,
        };

        /// <summary>
        /// Neutralise la navigation clavier NATIVE d'Unity tant que le mod pilote les flèches.
        /// Indispensable : la boucle du mod tourne en Postfix sur `EventSystem.Update`, donc
        /// APRÈS le traitement d'input du jeu — sans ça, une seule pression sur une flèche
        /// déplacerait le curseur deux fois (une par le jeu, une par le mod).
        /// Conséquence assumée : la VALIDATION native (Entrée) est neutralisée elle aussi, le mod
        /// l'émet donc lui-même (voir HandleDirectionalNavigation). La fermeture des menus
        /// (Échap) n'est pas concernée : le jeu la lit directement via Rewired dans son propre
        /// Update, pas via les évènements de l'EventSystem.
        /// </summary>
        private static void SuppressNativeNavigation(bool suppress)
        {
            EventSystem es = EventSystem.current;
            if (es == null) return;

            // ON LIT L'ÉTAT RÉEL, ON NE LE MÉMORISE PAS.
            //
            // Un drapeau statique retenait « c'est déjà neutralisé », et ce drapeau survivait au
            // changement de zone alors que l'EventSystem, lui, était remplacé. Le nouveau arrivait
            // avec la navigation native RÉACTIVÉE, le mod se croyait à jour et n'y touchait plus :
            // chaque flèche déplaçait alors la sélection deux fois, une par le jeu et une par le
            // mod. Un défaut qui n'apparaît qu'après un changement de zone — donc jamais pendant
            // un essai rapide, toujours au bout de dix minutes de jeu.
            //
            // Comparer à la valeur réelle coûte une lecture de champ et ne peut pas se désynchroniser.
            bool desired = !suppress;
            if (es.sendNavigationEvents != desired) es.sendNavigationEvents = desired;
        }


        /// <summary>
        /// Relit la description complète du dernier objet annoncé. Indispensable avec le mode
        /// bref (qui n'annonce que quantité + nom en parcourant), et pratique même sans lui pour
        /// réécouter sans avoir à repasser sur la case. Utilise le texte MÉMORISÉ, donc marche
        /// aussi une fois l'infobulle refermée.
        /// </summary>
        private static void AnnounceFullDescription()
        {
            string text = TooltipReader.LastFullText;
            TolkSpeech.Speak(
                string.IsNullOrWhiteSpace(text) ? "Aucune description disponible." : text,
                true);
        }
        private static bool CtrlHeld() =>
            UnityEngine.Input.GetKey(KeyCode.LeftControl) || UnityEngine.Input.GetKey(KeyCode.RightControl);

        /// <summary>
        /// « Une touche a-t-elle été enfoncée cette image ? », demandé une fois et non quarante-huit.
        ///
        /// Le mod surveille quarante-huit touches, et interrogeait Unity sur chacune à chaque
        /// image — quarante-huit appels natifs, alors que la réponse est non pour la quasi-totalité
        /// des images d'une partie. `anyKeyDown` répond pour toutes d'un coup, et l'équivalence est
        /// exacte : elle est vraie dès qu'une touche quelconque l'est, donc elle ne peut pas
        /// masquer une touche que l'on guettait.
        ///
        /// Rewired n'offre pas d'équivalent, et son propre test reste une lecture de tableau : on
        /// le laisse tel quel plutôt que de supposer que les deux systèmes voient toujours la même
        /// chose. C'est précisément parce qu'ils ne la voient pas toujours que le mod consulte les
        /// deux.
        /// </summary>
        private static int _anyKeyFrame = -1;
        private static bool _anyKeyDown;

        private static bool AnyUnityKeyDown()
        {
            if (_anyKeyFrame == Time.frameCount) return _anyKeyDown;
            _anyKeyFrame = Time.frameCount;
            _anyKeyDown = UnityEngine.Input.anyKeyDown;
            return _anyKeyDown;
        }

        /// <summary>
        /// Une touche a-t-elle été enfoncée cette image, DES DEUX CÔTÉS ?
        ///
        /// Le mod surveille quarante-huit touches et interrogeait les deux systèmes d'entrée sur
        /// chacune, à chaque image — alors que la réponse est non pour la quasi-totalité des images
        /// d'une partie. Unity répond pour toutes d'un coup avec `anyKeyDown` ; Rewired le fait
        /// aussi, avec `GetAnyButtonDown` sur le clavier, qu'il a simplement fallu chercher sur la
        /// classe de base plutôt que sur `Keyboard`.
        ///
        /// L'équivalence est exacte : ces deux réponses sont vraies dès qu'une touche quelconque
        /// l'est, donc elles ne peuvent pas masquer une touche que l'on guettait. Le chronomètre
        /// donnait presque une milliseconde par image pour ce seul module ; il ne reste plus qu'une
        /// question par image quand rien n'est pressé, c'est-à-dire presque toujours.
        /// </summary>
        private static int _anyKeyAtAllFrame = -1;
        private static bool _anyKeyAtAll;

        private static bool AnyKeyDownAtAll()
        {
            // Réponse retenue POUR L'IMAGE. `GetAnyButtonDown` parcourt tout le clavier de
            // Rewired : la poser quarante-huit fois par image aurait coûté plus cher que les
            // quarante-huit questions qu'elle remplace. Une question, une fois, par image.
            if (_anyKeyAtAllFrame == Time.frameCount) return _anyKeyAtAll;
            _anyKeyAtAllFrame = Time.frameCount;

            if (AnyUnityKeyDown())
            {
                _anyKeyAtAll = true;
                return true;
            }

            try
            {
                Rewired.Keyboard kb = Keyboard();
                _anyKeyAtAll = kb != null && kb.GetAnyButtonDown();
            }
            catch { _anyKeyAtAll = false; }

            return _anyKeyAtAll;
        }

        private static bool Pressed(KeyCode key)
        {
            if (key == KeyCode.None) return false;
            if (!AnyKeyDownAtAll()) return false;
            return UnityEngine.Input.GetKeyDown(key) || RewiredKeyDown(key);
        }

        /// <summary>
        /// Sun Haven utilise Rewired pour tout son input clavier/manette, qui a sa PROPRE
        /// lecture du clavier, séparée de celle d'UnityEngine.Input. Si Rewired a la main
        /// exclusive dessus, Input.GetKeyDown peut ne jamais rien voir passer alors même que
        /// le jeu répond normalement aux touches. On interroge donc aussi directement le
        /// clavier de Rewired, en repli.
        /// </summary>
        /// <summary>
        /// Le clavier Rewired, retrouvé une fois par image et non quarante-huit.
        ///
        /// `GetKeyDown` lui-même est une lecture de tableau, donc gratuite. Ce qui coûtait, c'est
        /// tout ce qu'il fallait traverser pour y arriver : `ReInput.isReady`, puis
        /// `ReInput.controllers.Keyboard`, refaits pour CHACUNE des quarante-huit touches
        /// surveillées, à chaque image. Deux millisecondes par image d'après le chronomètre — pour
        /// redemander quarante-huit fois de suite le même objet.
        /// </summary>
        private static int _keyboardFrame = -1;
        private static Rewired.Keyboard _keyboard;

        private static Rewired.Keyboard Keyboard()
        {
            if (_keyboardFrame == Time.frameCount) return _keyboard;
            _keyboardFrame = Time.frameCount;

            try
            {
                _keyboard = Rewired.ReInput.isReady ? Rewired.ReInput.controllers.Keyboard : null;
            }
            catch
            {
                _keyboard = null;
            }

            return _keyboard;
        }

        private static bool RewiredKeyDown(KeyCode key)
        {
            try
            {
                Rewired.Keyboard kb = Keyboard();
                return kb != null && kb.GetKeyDown(key);
            }
            catch
            {
                return false;
            }
        }
    }
}
