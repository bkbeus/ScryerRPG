using UnityEngine;

/// <summary>
/// Orchestrates the loop: map travel -> dialogue -> combat -> back to dialogue/map.
/// Owns no gameplay rules itself; it wires InputManager (im), UIManager (ui), WorldManager (wm),
/// DialogueManager (dm) and CombatManager (cm) together and keeps the high-level state.
/// </summary>
public class GameManager : MonoBehaviour
{
    public enum GameState { Init, Map, Dialogue, Combat }

    #region Variables
    [Header("Managers")]
    [SerializeField] private InputManager im;
    [SerializeField] private DialogueManager dm;
    [SerializeField] private UIManager ui;
    [SerializeField] private WorldManager wm;
    [SerializeField] private CombatManager cm;

    [Header("Data")]
    [SerializeField] private EntityData[] party;          // 1-3 player characters

    public GameState State { get; private set; } = GameState.Init;
    public int Xp { get; private set; }
    public int Gold { get; private set; }

    // combat input flow
    private int promptSlot;
    private int pendingMoveIndex = -1;
    private bool lastCombatVictory;
    #endregion

    #region StateManagement
    public void InitState()
    {
        State = GameState.Init;
    }

    public void MapState()
    {
        State = GameState.Map;
        ui.ShowScreen(UIManager.UIScreen.Map, ui.CurrentScreen == UIManager.UIScreen.Combat);
    }

    public void DialogueState(bool fade = false)
    {
        State = GameState.Dialogue;
        ui.ShowScreen(UIManager.UIScreen.Dialogue, fade);
    }

    public void CombatState()
    {
        State = GameState.Combat;
        // The combat screen itself is shown by ui.BeginCombatUI (see HandleCombatStarted).
    }
    #endregion

    #region Setup
    private void Awake()
    {
        if (im == null || dm == null || ui == null || wm == null || cm == null)
            Debug.LogError("GameManager: assign InputManager, DialogueManager, UIManager, WorldManager and CombatManager in the inspector.", this);
    }

    private void OnEnable()
    {
        if (dm == null || ui == null || wm == null || cm == null) return;

        // UI input
        ui.OnConfirmPressed += HandleConfirm;
        ui.OnChoiceSelected += HandleChoiceSelected;
        ui.OnMoveSelected += HandleMoveSelected;
        ui.OnTargetSelected += HandleTargetSelected;
        ui.OnBackPressed += HandleBackPressed;
        ui.OnResultContinue += HandleResultContinue;

        // UI -> world (kept in step with screen switches and the paced combat log)
        ui.OnScreenApplied += HandleScreenApplied;
        ui.OnSelectionChanged += wm.SetHighlights;
        ui.OnMoveUsedShown += wm.PlayMoveUsed;
        ui.OnActionShown += wm.PlayActionResult;
        ui.OnDefeatShown += wm.PlayDefeat;

        // Dialogue -> UI / combat
        dm.OnDialogueStarted += HandleDialogueStarted;
        dm.OnNodeShown += ui.ShowDialogueNode;
        dm.OnCombatRequested += HandleCombatRequested;
        dm.OnDialogueEnded += HandleDialogueEnded;

        // Combat -> UI
        cm.OnCombatStarted += HandleCombatStarted;
        cm.OnTurnStarted += HandleTurnStarted;
        cm.OnMoveUsed += ui.ShowMoveUsed;
        cm.OnActionExecuted += ui.ShowActionResult;
        cm.OnCombatEnded += HandleCombatEnded;
    }

    private void OnDisable()
    {
        if (dm == null || ui == null || wm == null || cm == null) return;

        ui.OnConfirmPressed -= HandleConfirm;
        ui.OnChoiceSelected -= HandleChoiceSelected;
        ui.OnMoveSelected -= HandleMoveSelected;
        ui.OnTargetSelected -= HandleTargetSelected;
        ui.OnBackPressed -= HandleBackPressed;
        ui.OnResultContinue -= HandleResultContinue;

        ui.OnScreenApplied -= HandleScreenApplied;
        ui.OnSelectionChanged -= wm.SetHighlights;
        ui.OnMoveUsedShown -= wm.PlayMoveUsed;
        ui.OnActionShown -= wm.PlayActionResult;
        ui.OnDefeatShown -= wm.PlayDefeat;

        dm.OnDialogueStarted -= HandleDialogueStarted;
        dm.OnNodeShown -= ui.ShowDialogueNode;
        dm.OnCombatRequested -= HandleCombatRequested;
        dm.OnDialogueEnded -= HandleDialogueEnded;

        cm.OnCombatStarted -= HandleCombatStarted;
        cm.OnTurnStarted -= HandleTurnStarted;
        cm.OnMoveUsed -= ui.ShowMoveUsed;
        cm.OnActionExecuted -= ui.ShowActionResult;
        cm.OnCombatEnded -= HandleCombatEnded;
    }

    private void Start()
    {
        if (party == null || party.Length == 0 || party.Length > CombatManager.MaxPlayers)
            Debug.LogError($"GameManager: party needs 1-{CombatManager.MaxPlayers} EntityData entries.", this);

        // WorldManager sets up the map and start location itself (Awake); we just pass the result on.
        var start = wm.CurrentLocation;
        if (start == null)
        {
            Debug.LogError("GameManager: WorldManager has no current location (assign its startLocation).", this);
            return;
        }

        dm.SetLocationData(start);
        ui.SetLocationInfo(start);
        MapState();
    }
    #endregion

    #region Updates
    private void Update()
    {
        if (im == null || ui == null || wm == null) return;

        // Space/Enter is forwarded to the UI, which decides whether it counts
        // (finishing a typewriter line, ignoring it during choices/fades/combat).
        // The token is world-space now, so the "still travelling" check lives here.
        if (im.Ok && !wm.IsMoving) ui.HandleConfirm();

        if (im.MouseLeft)
        {
            HandleWorldClick();   
        } 

        if (State == GameState.Combat) CombatUpdate();
    }

    private void CombatUpdate()
    {
        var hoveredObject = im.HoveredObject;

        // Hovering any combatant's sprite highlights its HUD panel (targeting or not).
        ui.SetHoveredCombatant(hoveredObject != null && wm.TryGetCombatant(hoveredObject, out var hoveredCombatant) ? hoveredCombatant : null);

        // While picking a target, the sprite's own highlight also changes color if the hovered one is a valid target.
        wm.SetHoveredTarget(ui.IsTargeting ? hoveredObject : null);

        if (im.One) ui.TrySelectMove(0);
        if (im.Two) ui.TrySelectMove(1);
        if (im.Three) ui.TrySelectMove(2);
        if (im.Four) ui.TrySelectMove(3);
        if (im.Back) ui.TryBack();
    }

    // InputManager already ignores the world while the pointer is over UI, so HoveredObject is only set for real world clicks.
    private void HandleWorldClick()
    {
        var hit = im.HoveredObject;
        if (hit == null) return;

        switch (State)
        {
            case GameState.Map:
                if (wm.TryGetLocation(hit, out var location)) HandleLocationClicked(location);
                break;

            case GameState.Combat:
                if (ui.IsTargeting && wm.TryGetCombatant(hit, out var combatant)) ui.TrySelectTarget(combatant);
                break;
        }
    }

    // Keeps the world in step with the UI: the switch happens at the fade midpoint, not before it.
    private void HandleScreenApplied(UIManager.UIScreen screen)
    {
        bool combat = screen == UIManager.UIScreen.Combat;
        wm.SetView(combat ? WorldManager.WorldView.Combat : WorldManager.WorldView.Map);
        if (!combat) wm.ClearCombat();
    }
    #endregion

    #region Map + Dialogue handlers
    private void HandleLocationClicked(LocationData location)
    {
        if (State != GameState.Map) return;

        var result = wm.TryTravelTo(location, arrived =>
        {
            dm.SetLocationData(arrived);
            ui.SetLocationInfo(arrived);
        });

        if (result == WorldManager.TravelResult.NotConnected)
            ui.ShowNotification("You can't travel there.");
    }

    // Raised by UIManager when Space/Enter should do something (not mid-typing, choices, fade or combat).
    private void HandleConfirm()
    {
        switch (State)
        {
            case GameState.Map:
                if (wm.CurrentLocation != null && !dm.StartDialogue())
                    ui.ShowNotification("There's nothing to do here.");
                break;

            case GameState.Dialogue:
                dm.Advance();
                break;
        }
    }

    private void HandleDialogueStarted(LocationData location)
    {
        DialogueState();
    }

    private void HandleChoiceSelected(int index)
    {
        dm.SelectChoice(index);
    }

    private void HandleDialogueEnded(DialogueManager.DialogueEndReason reason)
    {
        ui.HideDialogue();
        if (reason == DialogueManager.DialogueEndReason.Defeated)
            ui.ShowNotification("Your party was defeated, and retreats.");
        MapState();
    }
    #endregion

    #region Combat handlers
    private void HandleCombatRequested(EntityData[] enemies)
    {
        CombatState();
        if (!cm.StartCombat(party, enemies))
        {
            Debug.LogError("GameManager: combat could not start (check party/enemy EntityData and moves).", this);
            dm.CancelDialogue(); // -> HandleDialogueEnded -> back to the map
        }
    }

    // Fires inside cm.StartCombat after combatants exist but before the first turn begins.
    private void HandleCombatStarted()
    {
        // Sprites first so the stage is populated by the time the fade reaches combat.
        wm.BindCombat(cm.Players, cm.Enemies);
        ui.BeginCombatUI(cm.Players, cm.Enemies);
    }

    private void HandleTurnStarted(int turn)
    {
        ui.SetTurnNumber(turn);
        // Wait for any queued result messages from the previous turn to finish playing.
        ui.RunWhenCombatIdle(BeginInputPhase);
    }

    private void BeginInputPhase()
    {
        if (cm.State != CombatManager.CombatState.AwaitingPlayerInput) return;

        int first = NextLivingSlot(0);
        if (first >= 0) PromptCharacter(first);
    }

    private void PromptCharacter(int slot)
    {
        promptSlot = slot;
        pendingMoveIndex = -1;
        ui.ShowMoveMenu(cm.Players[slot], PreviousLivingSlot(slot - 1) >= 0);
    }

    private void HandleMoveSelected(int moveIndex)
    {
        if (State != GameState.Combat || cm.State != CombatManager.CombatState.AwaitingPlayerInput) return;

        var move = cm.Players[promptSlot].data.GetMove(moveIndex);
        if (move == null) return;

        pendingMoveIndex = moveIndex;

        if (move.target == MoveTarget.SingleEnemy || move.target == MoveTarget.SingleAlly)
            ui.ShowTargetSelection(cm.GetValidTargets(promptSlot, moveIndex));
        else
            SubmitAndAdvance(-1); // Self / AllEnemies need no target
    }

    private void HandleTargetSelected(CombatManager.Combatant target)
    {
        if (State != GameState.Combat || pendingMoveIndex < 0) return;
        SubmitAndAdvance(target.slot);
    }

    private void SubmitAndAdvance(int targetSlot)
    {
        if (!cm.SubmitPlayerAction(promptSlot, pendingMoveIndex, targetSlot))
        {
            ui.ShowNotification("That action isn't valid.");
            PromptCharacter(promptSlot);
            return;
        }

        int next = NextLivingSlot(promptSlot + 1);
        if (next >= 0)
        {
            PromptCharacter(next);
            return;
        }

        // Everyone has chosen. Resolve; results arrive via events and play back through the UI queue.
        ui.HideMoveMenu();
        if (cm.AllPlayerActionsSubmitted()) cm.ExecuteTurn();
    }

    private void HandleBackPressed()
    {
        int prev = PreviousLivingSlot(promptSlot - 1);
        if (prev < 0) return;

        cm.CancelPlayerAction(prev);
        PromptCharacter(prev);
    }

    private void HandleCombatEnded(CombatManager.CombatState result)
    {
        lastCombatVictory = result == CombatManager.CombatState.Victory;

        var rewards = cm.GetVictoryRewards();
        if (lastCombatVictory)
        {
            Xp += rewards.xp;
            Gold += rewards.gold;
        }

        // Shown after the final queued messages finish playing.
        ui.ShowCombatResult(result, rewards.xp, rewards.gold);
    }

    private void HandleResultContinue()
    {
        // If the combat node has a victoryNodeID, return to the dialogue screen to play the aftermath.
        // Otherwise ResumeAfterCombat ends the dialogue and HandleDialogueEnded returns to the map.
        // The combat sprites are cleared by HandleScreenApplied once the fade reaches the next screen.
        bool aftermath = lastCombatVictory
                         && dm.CurrentNode != null
                         && !string.IsNullOrEmpty(dm.CurrentNode.victoryNodeID);

        cm.ClearCombat();
        if (aftermath) DialogueState(fade: true);
        dm.ResumeAfterCombat(lastCombatVictory);
    }

    private int NextLivingSlot(int from)
    {
        for (int i = Mathf.Max(0, from); i < cm.Players.Count; i++)
            if (cm.Players[i].IsAlive) return i;
        return -1;
    }

    private int PreviousLivingSlot(int from)
    {
        for (int i = Mathf.Min(from, cm.Players.Count - 1); i >= 0; i--)
            if (cm.Players[i].IsAlive) return i;
        return -1;
    }
    #endregion
}