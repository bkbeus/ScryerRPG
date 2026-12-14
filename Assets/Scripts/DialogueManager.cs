using System;
using UnityEngine;

/// <summary>
/// Backend-only branching dialogue runner. GameManager hands it a LocationData and drives it
/// (StartDialogue / Advance / SelectChoice); UI subscribes to the events. When a node triggers
/// combat, it raises OnCombatRequested and waits for GameManager to call ResumeAfterCombat.
/// </summary>
public class DialogueManager : MonoBehaviour
{
    public enum DialogueState { Inactive, ShowingLine, AwaitingChoice, AwaitingCombat }
    public enum DialogueEndReason { Completed, Defeated, Cancelled }

    [SerializeField] private LocationData currentLocation;
    public LocationData CurrentLocation => currentLocation;

    public DialogueState State { get; private set; } = DialogueState.Inactive;
    public DialogueNode CurrentNode { get; private set; }
    public bool IsActive => State != DialogueState.Inactive;

    // ------------------------------------------------------------- events
    #region Events
    public event Action<LocationData> OnDialogueStarted;
    public event Action<DialogueNode> OnNodeShown;               // UI: check node.HasChoices to show buttons
    public event Action<EntityData[]> OnCombatRequested;         // GameManager: CombatManager.StartCombat(party, enemies)
    public event Action<DialogueEndReason> OnDialogueEnded;

    private DialogueNode combatNode; // node that requested the pending combat
    #endregion
    // --------------------------------------------------------------- setup
    #region Setup
    /// <summary>Called by GameManager when the player token arrives at a location.</summary>
    public void SetLocationData(LocationData locationData)
    {
        if (IsActive) CancelDialogue();
        currentLocation = locationData;
    }
    #endregion
    // ------------------------------------------------------------ control
    #region Control
    /// <summary>Begins the location's dialogue at its start node. Returns false if it can't start.</summary>
    public bool StartDialogue()
    {
        if (IsActive || currentLocation == null) return false;

        var start = currentLocation.GetStartNode();
        if (start == null) return false;

        OnDialogueStarted?.Invoke(currentLocation);
        Show(start);
        return true;
    }

    /// <summary>
    /// Space/Enter handler. Moves past a line: to the next node, into combat if the node
    /// triggers it, or ends the dialogue. Returns false while a choice or combat is pending.
    /// </summary>
    public bool Advance()
    {
        if (State != DialogueState.ShowingLine) return false;

        if (CurrentNode.TriggersCombat)
            RequestCombat(CurrentNode);
        else
            GoTo(CurrentNode.nextNodeID);

        return true;
    }

    public bool SelectChoice(int index)
    {
        if (State != DialogueState.AwaitingChoice) return false;

        var choices = CurrentNode.choices;
        if (index < 0 || index >= choices.Length || choices[index] == null) return false;

        GoTo(choices[index].nextNodeID);
        return true;
    }

    /// <summary>GameManager calls this when combat ends. A loss ends the dialogue as Defeated.</summary>
    public bool ResumeAfterCombat(bool victory)
    {
        if (State != DialogueState.AwaitingCombat) return false;

        var node = combatNode;
        combatNode = null;

        if (!victory)
        {
            End(DialogueEndReason.Defeated);
            return true;
        }

        GoTo(node.victoryNodeID);
        return true;
    }

    public void CancelDialogue()
    {
        if (IsActive) End(DialogueEndReason.Cancelled);
    }
    #endregion
    // ------------------------------------------------------------ internals
    #region Internals
    private void Show(DialogueNode node)
    {
        CurrentNode = node;
        State = node.HasChoices ? DialogueState.AwaitingChoice : DialogueState.ShowingLine;
        OnNodeShown?.Invoke(node);
    }

    private void GoTo(string nodeID)
    {
        if (string.IsNullOrEmpty(nodeID))
        {
            End(DialogueEndReason.Completed);
            return;
        }

        if (!currentLocation.TryGetNode(nodeID, out var next))
        {
            Debug.LogError($"DialogueManager: node '{nodeID}' not found in {currentLocation.name}.");
            End(DialogueEndReason.Cancelled);
            return;
        }

        Show(next);
    }

    private void RequestCombat(DialogueNode node)
    {
        if (!currentLocation.TryGetEncounter(node.encounterID, out var encounter) ||
            encounter.enemies == null || encounter.enemies.Length == 0)
        {
            Debug.LogError($"DialogueManager: encounter '{node.encounterID}' missing or empty in {currentLocation.name}.");
            End(DialogueEndReason.Cancelled);
            return;
        }

        combatNode = node;
        State = DialogueState.AwaitingCombat;
        OnCombatRequested?.Invoke((EntityData[])encounter.enemies.Clone());
    }

    private void End(DialogueEndReason reason)
    {
        State = DialogueState.Inactive;
        CurrentNode = null;
        combatNode = null;
        OnDialogueEnded?.Invoke(reason);
    }
    #endregion
}
 





/*
OLD 

using UnityEngine;

public class DialogueManager : MonoBehaviour
{
    [SerializeField] private LocationData currentLocation;
    public LocationData CurrentLocation => currentLocation;

    private int diterator = 0;

    public string GetDialogue()
    {
        if(diterator < currentLocation.dialogue.Length)
        {
            return currentLocation.dialogue[diterator++];
        }
        else 
            return "End of Dialogue Array";
    }

    public EntityData[] GetEnemies(int[] enemyValues)
    {
        EntityData[] enemies = new EntityData[enemyValues.Length];
        for(int i = 0; i < enemies.Length; i++)
        {
            enemies[i] = currentLocation.enemies[enemyValues[i]];
        }
        return enemies;
    }

    public void SetLocationData(LocationData locationData)
    {
        currentLocation = locationData;
    }
}
*/