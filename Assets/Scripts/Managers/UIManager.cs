using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Canvas UI controller (uGUI + TextMeshPro): dialogue box, combat HUD and action menu, result screen,
/// location info texts, notifications and screen transitions. The map, player token and combat sprites
/// live in world space and are handled by WorldManager.
///
/// UIManager is "dumb": it never calls CombatManager/DialogueManager/WorldManager. GameManager pushes data in
/// through the public methods and listens to the events for player input and for effect timing.
/// </summary>
public class UIManager : MonoBehaviour
{
    public enum UIScreen { Map, Dialogue, Combat }

    #region Panel Helper

    /// <summary>One combatant's HUD slot. Slots are fixed: 3 party, 6 enemy (matches CombatManager).</summary>
    [Serializable]
    public class CombatantPanel
    {
        public GameObject root;
        public TMP_Text nameText;
        public TMP_Text hpText;
        public Image hpFill;            // Image Type = Filled
        public Image portrait;          // optional HUD face icon (the battle sprite itself is drawn by WorldManager)
        public Button targetButton;     // enabled only during target selection
        public GameObject highlight;    // shown only while the mouse is over this panel or over its combatant's sprite

        [NonSerialized] public CombatManager.Combatant combatant;
        [NonSerialized] public int displayedHp; // tracked separately so bars update in sync with queued messages
        [NonSerialized] public bool pointerOver;    // mouse is over this panel
        [NonSerialized] public bool spriteHovered;  // mouse is over this combatant's world sprite

        public void Bind(CombatManager.Combatant c)
        {
            combatant = c;
            displayedHp = c.currentHealth;
            if (root != null) root.SetActive(true);
            if (nameText != null) nameText.text = c.Name;
            if (portrait != null) portrait.sprite = c.data.sprite;
            pointerOver = false;
            spriteHovered = false;
            RefreshHighlight();
            if (targetButton != null) targetButton.interactable = false;
            Refresh();
        }

        public void Unbind()
        {
            combatant = null;
            pointerOver = false;   // a deactivated root never sends PointerExit
            spriteHovered = false;
            RefreshHighlight();
            if (root != null) root.SetActive(false);
        }

        public void RefreshHighlight()
        {
            if (highlight != null) highlight.SetActive(combatant != null && (pointerOver || spriteHovered));
        }

        public void ApplyDelta(int delta)
        {
            if (combatant == null) return;
            displayedHp = Mathf.Clamp(displayedHp + delta, 0, combatant.MaxHealth);
            Refresh();
        }

        public void Refresh()
        {
            if (combatant == null) return;
            int max = combatant.MaxHealth;
            if (hpText != null) hpText.text = $"{displayedHp}/{max}";
            if (hpFill != null) hpFill.fillAmount = max > 0 ? displayedHp / (float)max : 0f;
            if (portrait != null) portrait.color = displayedHp <= 0 ? new Color(0.3f, 0.3f, 0.3f, 0.6f) : Color.white;
        }
    }

    private struct QueuedEvent
    {
        public string text;      // null/empty = no log line, no delay
        public Action onShow;
    }

    #endregion

    #region Inspector

    [Header("Screens")]
    [SerializeField] private GameObject mapPanel;                // location info + hint (the map itself is world-space)
    [SerializeField] private GameObject dialoguePanel;
    [SerializeField] private GameObject combatPanel;
    [SerializeField] private CanvasGroup fadeGroup;              // full-screen black overlay for transitions
    [SerializeField] private float fadeDuration = 0.35f;

    [Header("Location Info")]
    [SerializeField] private TMP_Text locationNameText;
    [SerializeField] private TMP_Text locationDescriptionText;
    [SerializeField] private TMP_Text mapHintText;               // e.g. "Press Space / Enter to explore"

    [Header("Dialogue")]
    [SerializeField] private TMP_Text speakerText;
    [SerializeField] private TMP_Text dialogueText;
    [SerializeField] private GameObject continueIndicator;
    [SerializeField] private RectTransform choiceContainer;
    [SerializeField] private Button choiceButtonPrefab;          // needs a TMP_Text child
    [SerializeField] private float typewriterCharsPerSecond = 45f; // 0 = instant

    [Header("Combat HUD")]
    [SerializeField] private CombatantPanel[] partyPanels = new CombatantPanel[CombatManager.MaxPlayers];
    [SerializeField] private CombatantPanel[] enemyPanels = new CombatantPanel[CombatManager.MaxEnemies];
    [SerializeField] private TMP_Text turnText;
    [SerializeField] private TMP_Text combatLogText;
    [SerializeField] private int maxLogLines = 5;
    [SerializeField] private float messageDelay = 0.8f;

    [Header("Combat Action Menu")]
    [SerializeField] private GameObject actionMenuRoot;
    [SerializeField] private TMP_Text actionPromptText;
    [SerializeField] private Button[] moveButtons = new Button[EntityData.MaxMoves];
    [SerializeField] private Button backButton;

    [Header("Combat Result")]
    [SerializeField] private GameObject resultPanel;
    [SerializeField] private TMP_Text resultTitleText;
    [SerializeField] private TMP_Text resultDetailText;
    [SerializeField] private Button resultContinueButton;

    [Header("Notifications")]
    [SerializeField] private TMP_Text notificationText;

    #endregion

    #region Events

    public event Action OnConfirmPressed;                         // Space/Enter: start dialogue (map) or advance (dialogue)
    public event Action<int> OnChoiceSelected;                    // index into DialogueNode.choices
    public event Action<int> OnMoveSelected;                      // index into EntityData.moves
    public event Action<CombatManager.Combatant> OnTargetSelected;
    public event Action OnBackPressed;                            // back from the move menu (e.g. previous party member)
    public event Action OnResultContinue;

    // Raised when a screen is actually applied (after the fade midpoint), so world content can switch in step.
    public event Action<UIScreen> OnScreenApplied;

    // Raised whenever the highlighted actor / valid targets change (null actor / targets = nothing highlighted).
    public event Action<CombatManager.Combatant, IReadOnlyList<CombatManager.Combatant>> OnSelectionChanged;

    // Raised at the moment the matching log line is shown, so world effects stay in sync with the text.
    public event Action<CombatManager.Combatant, MoveData> OnMoveUsedShown;
    public event Action<CombatManager.ActionResult> OnActionShown;
    public event Action<CombatManager.Combatant> OnDefeatShown;

    #endregion

    #region State

    public UIScreen CurrentScreen { get; private set; } = UIScreen.Map;
    public bool IsCombatPlaybackRunning => playbackRunning;
    public bool IsTargeting => targetingActive;

    // dialogue
    private DialogueNode typedNode;
    private Coroutine typewriterRoutine;
    private bool isTypewriting;
    private bool choicesVisible;

    // combat
    private CombatManager.Combatant menuActor;
    private bool targetingActive;
    private IReadOnlyList<CombatManager.Combatant> currentTargets;
    private CombatManager.Combatant hoveredCombatant;   // combatant whose world sprite is under the mouse
    private readonly Queue<QueuedEvent> eventQueue = new Queue<QueuedEvent>();
    private readonly List<string> logLines = new List<string>();
    private bool playbackRunning;

    // misc
    private Coroutine fadeRoutine;
    private Coroutine notificationRoutine;
    private bool transitioning;

    #endregion

    #region Unity

    private void Awake()
    {
        for (int i = 0; i < moveButtons.Length; i++)
        {
            int index = i;
            if (moveButtons[i] != null) moveButtons[i].onClick.AddListener(() => OnMoveClicked(index));
        }

        if (backButton != null) backButton.onClick.AddListener(OnBackClicked);
        if (resultContinueButton != null) resultContinueButton.onClick.AddListener(OnResultContinueClicked);

        HookTargetButtons(partyPanels);
        HookTargetButtons(enemyPanels);
        HookPanelHover(partyPanels);
        HookPanelHover(enemyPanels);

        ApplyScreen(UIScreen.Map);
        Show(resultPanel, false);
        Show(actionMenuRoot, false);
        Show(continueIndicator, false);
        if (notificationText != null) notificationText.gameObject.SetActive(false);
        if (fadeGroup != null) { fadeGroup.alpha = 0f; fadeGroup.blocksRaycasts = false; }
    }

    /// <summary>
    /// Space/Enter. First press during typing finishes the line; otherwise raises OnConfirmPressed.
    /// Ignored while choices are showing, a fade is running, or in combat.
    /// GameManager calls this when InputManager.Ok fires (and skips it while the world token is moving);
    /// UIManager does no input polling itself.
    /// </summary>
    public void HandleConfirm()
    {
        if (transitioning || CurrentScreen == UIScreen.Combat) return;

        if (isTypewriting) { FinishTypewriter(); return; }
        if (choicesVisible) return;

        OnConfirmPressed?.Invoke();
    }

    #endregion

    #region Screens

    public void ShowScreen(UIScreen screen, bool withFade = false)
    {
        if (fadeRoutine != null)
        {
            StopCoroutine(fadeRoutine);
            fadeRoutine = null;
            transitioning = false;
            // An interrupted fade must not leave the screen dimmed or blocking clicks.
            if (fadeGroup != null && !withFade) { fadeGroup.alpha = 0f; fadeGroup.blocksRaycasts = false; }
        }

        if (withFade && fadeGroup != null) fadeRoutine = StartCoroutine(FadeSwitch(screen));
        else ApplyScreen(screen);
    }

    private void ApplyScreen(UIScreen screen)
    {
        CurrentScreen = screen;
        Show(mapPanel, screen == UIScreen.Map || screen == UIScreen.Dialogue);
        Show(dialoguePanel, screen == UIScreen.Dialogue);
        Show(combatPanel, screen == UIScreen.Combat);
        if (screen != UIScreen.Combat) Show(resultPanel, false);

        Show(mapHintText != null ? mapHintText.gameObject : null, screen == UIScreen.Map);

        OnScreenApplied?.Invoke(screen);
    }

    private IEnumerator FadeSwitch(UIScreen screen)
    {
        transitioning = true;
        fadeGroup.blocksRaycasts = true;

        yield return FadeTo(1f);
        ApplyScreen(screen);
        yield return FadeTo(0f);

        fadeGroup.blocksRaycasts = false;
        transitioning = false;
        fadeRoutine = null;
    }

    private IEnumerator FadeTo(float target)
    {
        float start = fadeGroup.alpha;
        float t = 0f;
        while (t < fadeDuration)
        {
            t += Time.unscaledDeltaTime;
            fadeGroup.alpha = Mathf.Lerp(start, target, fadeDuration > 0f ? t / fadeDuration : 1f);
            yield return null;
        }
        fadeGroup.alpha = target;
    }

    #endregion

    #region Location Info

    /// <summary>Updates the location name / description texts. The map itself is drawn by WorldManager.</summary>
    public void SetLocationInfo(LocationData location)
    {
        if (locationNameText != null) locationNameText.text = location != null ? location.locationName : "";
        if (locationDescriptionText != null) locationDescriptionText.text = location != null ? location.description : "";
    }

    #endregion

    #region Dialogue

    public void ShowDialogueNode(DialogueNode node)
    {
        if (node == null) return;

        StopTypewriter();
        ClearChoices();
        Show(continueIndicator, false);

        if (speakerText != null)
        {
            bool hasSpeaker = !string.IsNullOrEmpty(node.speaker);
            speakerText.gameObject.SetActive(hasSpeaker);
            speakerText.text = node.speaker ?? "";
        }

        typedNode = node;

        if (dialogueText == null) { FinishLine(); return; }

        dialogueText.text = node.text ?? "";
        if (typewriterCharsPerSecond <= 0f)
        {
            dialogueText.maxVisibleCharacters = int.MaxValue;
            FinishLine();
        }
        else
        {
            typewriterRoutine = StartCoroutine(TypewriterRoutine());
        }
    }

    private IEnumerator TypewriterRoutine()
    {
        isTypewriting = true;
        dialogueText.maxVisibleCharacters = 0;

        // The dialogue panel may still be hidden (e.g. mid-fade when resuming after combat);
        // TMP can't measure text on an inactive object, so wait for it.
        while (!dialogueText.gameObject.activeInHierarchy) yield return null;
        dialogueText.ForceMeshUpdate();

        int total = dialogueText.textInfo.characterCount;
        float shown = 0f;
        while (shown < total)
        {
            shown += typewriterCharsPerSecond * Time.unscaledDeltaTime;
            dialogueText.maxVisibleCharacters = Mathf.Min(total, Mathf.FloorToInt(shown));
            yield return null;
        }

        typewriterRoutine = null;
        FinishLine();
    }

    private void FinishTypewriter()
    {
        StopTypewriter();
        FinishLine();
    }

    private void StopTypewriter()
    {
        if (typewriterRoutine != null) { StopCoroutine(typewriterRoutine); typewriterRoutine = null; }
        isTypewriting = false;
    }

    private void FinishLine()
    {
        isTypewriting = false;
        if (dialogueText != null) dialogueText.maxVisibleCharacters = int.MaxValue;

        if (typedNode != null && typedNode.HasChoices) BuildChoices(typedNode);
        else Show(continueIndicator, true);
    }

    private void BuildChoices(DialogueNode node)
    {
        if (choiceContainer == null || choiceButtonPrefab == null) return;

        for (int i = 0; i < node.choices.Length; i++)
        {
            var choice = node.choices[i];
            if (choice == null) continue;

            var button = Instantiate(choiceButtonPrefab, choiceContainer);
            var label = button.GetComponentInChildren<TMP_Text>();
            if (label != null) label.text = choice.text;

            int index = i;
            button.onClick.AddListener(() =>
            {
                ClearChoices();
                OnChoiceSelected?.Invoke(index);
            });
        }
        choicesVisible = true;
    }

    private void ClearChoices()
    {
        choicesVisible = false;
        if (choiceContainer == null) return;
        for (int i = choiceContainer.childCount - 1; i >= 0; i--)
            Destroy(choiceContainer.GetChild(i).gameObject);
    }

    public void HideDialogue()
    {
        StopTypewriter();
        ClearChoices();
        typedNode = null;
        Show(continueIndicator, false);
        if (dialogueText != null) dialogueText.text = "";
        if (speakerText != null) speakerText.text = "";
    }

    #endregion

    #region Combat

    /// <summary>Binds the HUD to the combatants, clears the log, and switches to the combat screen.</summary>
    public void BeginCombatUI(IReadOnlyList<CombatManager.Combatant> players, IReadOnlyList<CombatManager.Combatant> enemies, bool withFade = true)
    {
        eventQueue.Clear();
        logLines.Clear();
        if (combatLogText != null) combatLogText.text = "";

        HideMoveMenu();
        Show(resultPanel, false);
        hoveredCombatant = null;
        BindPanels(partyPanels, players);
        BindPanels(enemyPanels, enemies);

        ShowScreen(UIScreen.Combat, withFade);
    }

    private static void BindPanels(CombatantPanel[] panels, IReadOnlyList<CombatManager.Combatant> list)
    {
        for (int i = 0; i < panels.Length; i++)
        {
            if (panels[i] == null) continue;
            if (list != null && i < list.Count) panels[i].Bind(list[i]);
            else panels[i].Unbind();
        }
    }

    public void SetTurnNumber(int turn)
    {
        if (turnText != null) turnText.text = $"Turn {turn}";
    }

    #region Action Menu (move -> target)

    /// <summary>Shows the actor's moves. allowBack = true shows a Back button (OnBackPressed).</summary>
    public void ShowMoveMenu(CombatManager.Combatant actor, bool allowBack)
    {
        menuActor = actor;
        targetingActive = false;
        currentTargets = null;

        Show(actionMenuRoot, true);
        if (actionPromptText != null) actionPromptText.text = $"What will {actor.Name} do?";

        for (int i = 0; i < moveButtons.Length; i++)
        {
            if (moveButtons[i] == null) continue;
            var move = i < EntityData.MaxMoves ? actor.data.GetMove(i) : null;
            moveButtons[i].gameObject.SetActive(move != null);
            moveButtons[i].interactable = true;
            if (move == null) continue;

            var label = moveButtons[i].GetComponentInChildren<TMP_Text>();
            if (label != null) label.text = move.moveName;
        }

        if (backButton != null) backButton.gameObject.SetActive(allowBack);

        RaiseSelectionChanged();
    }

    public void HideMoveMenu()
    {
        menuActor = null;
        targetingActive = false;
        currentTargets = null;
        Show(actionMenuRoot, false);
        ForEachPanel(p => { if (p.targetButton != null) p.targetButton.interactable = false; });
        RaiseSelectionChanged();
    }

    /// <summary>Lets the player click one of the given combatants (use CombatManager.GetValidTargets).</summary>
    public void ShowTargetSelection(IReadOnlyList<CombatManager.Combatant> validTargets)
    {
        targetingActive = true;
        currentTargets = validTargets;
        if (actionPromptText != null) actionPromptText.text = "Choose a target.";
        SetMoveButtonsInteractable(false);

        ForEachPanel(p =>
        {
            bool ok = p.combatant != null && ContainsCombatant(validTargets, p.combatant);
            if (p.targetButton != null) p.targetButton.interactable = ok;
        });
        RaiseSelectionChanged();
    }

    private void EndTargetSelection()
    {
        targetingActive = false;
        currentTargets = null;
        ForEachPanel(p => { if (p.targetButton != null) p.targetButton.interactable = false; });
        RaiseSelectionChanged();
    }

    private void OnMoveClicked(int index)
    {
        if (targetingActive || menuActor == null) return;
        ClearSelection();
        OnMoveSelected?.Invoke(index);
    }

    private void OnBackClicked()
    {
        ClearSelection();
        if (targetingActive)
        {
            // Back out of target selection to the same character's move list.
            EndTargetSelection();
            if (menuActor != null && actionPromptText != null) actionPromptText.text = $"What will {menuActor.Name} do?";
            SetMoveButtonsInteractable(true);
            return;
        }
        OnBackPressed?.Invoke();
    }

    private void OnPanelClicked(CombatantPanel panel)
    {
        if (!targetingActive || panel.combatant == null || panel.targetButton == null || !panel.targetButton.interactable) return;
        ConfirmTarget(panel.combatant);
    }

    /// <summary>Click-to-target for world sprites. Returns true if the combatant was a valid target.</summary>
    public bool TrySelectTarget(CombatManager.Combatant target)
    {
        if (!targetingActive || target == null || !ContainsCombatant(currentTargets, target)) return false;
        ConfirmTarget(target);
        return true;
    }

    private void ConfirmTarget(CombatManager.Combatant target)
    {
        ClearSelection();
        EndTargetSelection();
        OnTargetSelected?.Invoke(target);
    }

    /// <summary>Keyboard shortcut (1-4) for a move button. No-op unless the move menu is showing that move.</summary>
    public void TrySelectMove(int index)
    {
        if (menuActor == null || targetingActive) return;
        if (index < 0 || index >= moveButtons.Length) return;

        var b = moveButtons[index];
        if (b == null || !b.gameObject.activeSelf || !b.interactable) return;
        OnMoveClicked(index);
    }

    /// <summary>Keyboard shortcut for the Back button. No-op unless Back is available.</summary>
    public void TryBack()
    {
        if (menuActor == null) return;
        if (!targetingActive && (backButton == null || !backButton.gameObject.activeSelf)) return;
        OnBackClicked();
    }

    private void HookTargetButtons(CombatantPanel[] panels)
    {
        foreach (var panel in panels)
        {
            if (panel == null || panel.targetButton == null) continue;
            var captured = panel;
            panel.targetButton.onClick.AddListener(() => OnPanelClicked(captured));
        }
    }

    private void SetMoveButtonsInteractable(bool value)
    {
        foreach (var b in moveButtons) if (b != null) b.interactable = value;
    }

    // Panels only highlight on hover. Mouse over the panel itself is wired up by HookPanelHover (EventTrigger on the panel root);
    // mouse over the combatant's world sprite comes in from GameManager via SetHoveredCombatant.
    private void HookPanelHover(CombatantPanel[] panels)
    {
        foreach (var panel in panels)
        {
            if (panel == null || panel.root == null) continue;
            var captured = panel;

            var trigger = panel.root.GetComponent<EventTrigger>();
            if (trigger == null) trigger = panel.root.AddComponent<EventTrigger>();

            AddTrigger(trigger, EventTriggerType.PointerEnter, () => { captured.pointerOver = true; captured.RefreshHighlight(); });
            AddTrigger(trigger, EventTriggerType.PointerExit, () => { captured.pointerOver = false; captured.RefreshHighlight(); });
        }
    }

    private static void AddTrigger(EventTrigger trigger, EventTriggerType type, Action action)
    {
        var entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener(_ => action());
        trigger.triggers.Add(entry);
    }

    /// <summary>
    /// Call every frame with the combatant whose world sprite is under the mouse (null for none).
    /// Highlights that combatant's HUD panel, whether or not target selection is active.
    /// </summary>
    public void SetHoveredCombatant(CombatManager.Combatant c)
    {
        if (c == hoveredCombatant) return;
        SetSpriteHover(hoveredCombatant, false);
        hoveredCombatant = c;
        SetSpriteHover(c, true);
    }

    private void SetSpriteHover(CombatManager.Combatant c, bool value)
    {
        var panel = GetPanel(c);
        if (panel == null || panel.combatant != c) return;   // panel may have been rebound to someone else
        panel.spriteHovered = value;
        panel.RefreshHighlight();
    }

    private void RaiseSelectionChanged()
    {
        OnSelectionChanged?.Invoke(menuActor, targetingActive ? currentTargets : null);
    }

    #endregion

    #region Paced Combat Messages

    /// <summary>"X used Y!" — call from CombatManager.OnMoveUsed.</summary>
    public void ShowMoveUsed(CombatManager.Combatant actor, MoveData move)
    {
        QueueCombatMessage($"{actor.Name} used {move.moveName}!", () => OnMoveUsedShown?.Invoke(actor, move));
    }

    /// <summary>Queues the result text; the HP bar and world effects change when the message is shown. Call from OnActionExecuted.</summary>
    public void ShowActionResult(CombatManager.ActionResult r)
    {
        var panel = GetPanel(r.target);

        if (r.missed)
        {
            QueueCombatMessage($"{r.actor.Name}'s {r.move.moveName} missed {r.target.Name}!", () => OnActionShown?.Invoke(r));
        }
        else if (r.wasHeal)
        {
            QueueCombatMessage($"{r.target.Name} recovered {r.amount} HP.", () =>
            {
                panel?.ApplyDelta(r.amount);
                OnActionShown?.Invoke(r);
            });
        }
        else
        {
            string prefix = r.crit ? "A critical hit! " : "";
            QueueCombatMessage($"{prefix}{r.target.Name} took {r.amount} damage.", () =>
            {
                panel?.ApplyDelta(-r.amount);
                OnActionShown?.Invoke(r);
            });
        }

        if (r.targetDefeated)
            QueueCombatMessage($"{r.target.Name} was defeated!", () => OnDefeatShown?.Invoke(r.target));
    }

    /// <summary>Queue a log line (with delay). onShow runs when the line appears.</summary>
    public void QueueCombatMessage(string text, Action onShow = null)
    {
        eventQueue.Enqueue(new QueuedEvent { text = text, onShow = onShow });
        StartPlaybackIfNeeded();
    }

    /// <summary>Runs the action once every queued message has played. Use before prompting for input.</summary>
    public void RunWhenCombatIdle(Action action)
    {
        eventQueue.Enqueue(new QueuedEvent { text = null, onShow = action });
        StartPlaybackIfNeeded();
    }

    private void StartPlaybackIfNeeded()
    {
        if (!playbackRunning) StartCoroutine(PlaybackRoutine());
    }

    private IEnumerator PlaybackRoutine()
    {
        playbackRunning = true;
        while (eventQueue.Count > 0)
        {
            var e = eventQueue.Dequeue();
            e.onShow?.Invoke();

            if (!string.IsNullOrEmpty(e.text))
            {
                AppendLog(e.text);
                yield return new WaitForSecondsRealtime(messageDelay);
            }
        }
        playbackRunning = false;
    }

    private void AppendLog(string line)
    {
        logLines.Add(line);
        while (logLines.Count > maxLogLines) logLines.RemoveAt(0);
        if (combatLogText != null) combatLogText.text = string.Join("\n", logLines);
    }

    #endregion

    #region Result Screen

    /// <summary>Shows Victory/Defeat once queued messages finish. Continue raises OnResultContinue.</summary>
    public void ShowCombatResult(CombatManager.CombatState state, int xp = 0, int gold = 0)
    {
        RunWhenCombatIdle(() =>
        {
            HideMoveMenu();
            bool victory = state == CombatManager.CombatState.Victory;
            if (resultTitleText != null) resultTitleText.text = victory ? "Victory!" : "Defeat...";
            if (resultDetailText != null)
                resultDetailText.text = victory ? $"Gained {xp} XP and {gold} gold." : "Your party was defeated.";
            Show(resultPanel, true);
        });
    }

    private void OnResultContinueClicked()
    {
        ClearSelection();
        Show(resultPanel, false);
        OnResultContinue?.Invoke();
    }

    #endregion // Result Screen

    #endregion // Combat

    #region Misc

    /// <summary>Short toast, e.g. "You can't travel there."</summary>
    public void ShowNotification(string message, float seconds = 2f)
    {
        if (notificationText == null) return;
        if (notificationRoutine != null) StopCoroutine(notificationRoutine);
        notificationRoutine = StartCoroutine(NotificationRoutine(message, seconds));
    }

    private IEnumerator NotificationRoutine(string message, float seconds)
    {
        notificationText.text = message;
        notificationText.gameObject.SetActive(true);
        yield return new WaitForSecondsRealtime(seconds);
        notificationText.gameObject.SetActive(false);
        notificationRoutine = null;
    }

    #endregion

    #region Helpers

    private CombatantPanel GetPanel(CombatManager.Combatant c)
    {
        if (c == null) return null;
        var panels = c.side == CombatManager.Side.Player ? partyPanels : enemyPanels;
        return c.slot >= 0 && c.slot < panels.Length ? panels[c.slot] : null;
    }

    private void ForEachPanel(Action<CombatantPanel> action)
    {
        foreach (var p in partyPanels) if (p != null) action(p);
        foreach (var p in enemyPanels) if (p != null) action(p);
    }

    private static bool ContainsCombatant(IReadOnlyList<CombatManager.Combatant> list, CombatManager.Combatant c)
    {
        if (list == null) return false;
        for (int i = 0; i < list.Count; i++) if (list[i] == c) return true;
        return false;
    }

    /// <summary>
    /// uGUI keeps the last clicked button selected, so Enter/Space would "click" it again.
    /// Clear the selection after every button press so confirm only reaches GameManager.
    /// </summary>
    private static void ClearSelection()
    {
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    private static void Show(GameObject go, bool value)
    {
        if (go != null) go.SetActive(value);
    }

    #endregion
}