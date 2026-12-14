using System;
using System.Collections.Generic;
using UnityEngine;

// -----------------------------------------------------------------------------
// Dialogue / encounter data types. Kept in this file so a location is
// fully described by one asset.
// -----------------------------------------------------------------------------

[Serializable]
public class DialogueChoice
{
    public string text;
    public string nextNodeID;     // empty = ends the dialogue
}

[Serializable]
public class DialogueNode
{
    public string nodeID;         // unique within the location
    public string speaker;        // empty = narration
    [TextArea(2, 5)] public string text;

    [Header("Flow (use choices OR nextNodeID)")]
    public DialogueChoice[] choices;   // if any exist, the player must pick one
    public string nextNodeID;          // used when there are no choices; empty = ends the dialogue

    [Header("Combat (optional)")]
    public string encounterID;         // when the player advances past this node, start this encounter
    public string victoryNodeID;       // node to resume at after winning; empty = dialogue ends

    public bool HasChoices => choices != null && choices.Length > 0;
    public bool TriggersCombat => !string.IsNullOrEmpty(encounterID);
}

[Serializable]
public class EncounterData
{
    public string encounterID;         // unique within the location
    public EntityData[] enemies;       // 1-6 enemies (CombatManager.MaxEnemies)
}

[CreateAssetMenu(fileName = "LocationData", menuName = "Scriptable Objects/LocationData")]
public class LocationData : ScriptableObject
{
    [Header("Meta")]
    public string locationName;
    public string locationID;
    [TextArea] public string description;

    [Header("Map")]
    public Vector2 mapPosition;                    // for the map UI to place this location
    public LocationData[] connectedLocations;      // locations the token may move to from here

    [Header("Dialogue")]
    public string startNodeID;                     // empty = first node in the array
    public DialogueNode[] dialogue;

    [Header("Encounters")]
    public EncounterData[] encounters;

    // Runtime lookup caches (not serialized; rebuilt lazily).
    [NonSerialized] private Dictionary<string, DialogueNode> nodeLookup;
    [NonSerialized] private Dictionary<string, EncounterData> encounterLookup;

    // ---------------------------------------------------------------- map

    public bool IsConnectedTo(LocationData other)
    {
        if (other == null || connectedLocations == null) return false;
        foreach (var loc in connectedLocations)
            if (loc == other) return true;
        return false;
    }

    // ----------------------------------------------------------- dialogue

    public DialogueNode GetStartNode()
    {
        if (dialogue == null || dialogue.Length == 0) return null;
        if (!string.IsNullOrEmpty(startNodeID) && TryGetNode(startNodeID, out var node)) return node;
        return dialogue[0];
    }

    public bool TryGetNode(string id, out DialogueNode node)
    {
        if (nodeLookup == null)
        {
            nodeLookup = new Dictionary<string, DialogueNode>();
            if (dialogue != null)
                foreach (var n in dialogue)
                    if (n != null && !string.IsNullOrEmpty(n.nodeID) && !nodeLookup.ContainsKey(n.nodeID))
                        nodeLookup.Add(n.nodeID, n);
        }
        node = null;
        return !string.IsNullOrEmpty(id) && nodeLookup.TryGetValue(id, out node);
    }

    public bool TryGetEncounter(string id, out EncounterData encounter)
    {
        if (encounterLookup == null)
        {
            encounterLookup = new Dictionary<string, EncounterData>();
            if (encounters != null)
                foreach (var e in encounters)
                    if (e != null && !string.IsNullOrEmpty(e.encounterID) && !encounterLookup.ContainsKey(e.encounterID))
                        encounterLookup.Add(e.encounterID, e);
        }
        encounter = null;
        return !string.IsNullOrEmpty(id) && encounterLookup.TryGetValue(id, out encounter);
    }

    // ---------------------------------------------------------- validation

    private void OnValidate()
    {
        nodeLookup = null;
        encounterLookup = null;

        // Collect IDs and flag duplicates.
        var nodeIDs = new HashSet<string>();
        if (dialogue != null)
            foreach (var n in dialogue)
            {
                if (n == null) continue;
                if (string.IsNullOrEmpty(n.nodeID)) Debug.LogWarning($"{name}: a dialogue node has no nodeID.", this);
                else if (!nodeIDs.Add(n.nodeID)) Debug.LogWarning($"{name}: duplicate nodeID '{n.nodeID}'.", this);
            }

        var encounterIDs = new HashSet<string>();
        if (encounters != null)
            foreach (var e in encounters)
            {
                if (e == null) continue;
                if (string.IsNullOrEmpty(e.encounterID)) Debug.LogWarning($"{name}: an encounter has no encounterID.", this);
                else if (!encounterIDs.Add(e.encounterID)) Debug.LogWarning($"{name}: duplicate encounterID '{e.encounterID}'.", this);

                int count = e.enemies != null ? e.enemies.Length : 0;
                if (count < 1 || count > CombatManager.MaxEnemies)
                    Debug.LogWarning($"{name}: encounter '{e.encounterID}' needs 1-{CombatManager.MaxEnemies} enemies (has {count}).", this);
                if (e.enemies != null)
                    foreach (var en in e.enemies)
                    {
                        if (en == null) Debug.LogWarning($"{name}: encounter '{e.encounterID}' has an empty enemy slot.", this);
                        else if (en.isPlayer) Debug.LogWarning($"{name}: encounter '{e.encounterID}' includes '{en.entityName}', which is flagged isPlayer.", this);
                    }
            }

        // Check references.
        void CheckNode(string from, string id, string field)
        {
            if (!string.IsNullOrEmpty(id) && !nodeIDs.Contains(id))
                Debug.LogWarning($"{name}: node '{from}' {field} points to missing node '{id}'.", this);
        }

        if (!string.IsNullOrEmpty(startNodeID) && !nodeIDs.Contains(startNodeID))
            Debug.LogWarning($"{name}: startNodeID '{startNodeID}' not found.", this);

        if (dialogue != null)
            foreach (var n in dialogue)
            {
                if (n == null) continue;
                CheckNode(n.nodeID, n.nextNodeID, "nextNodeID");
                CheckNode(n.nodeID, n.victoryNodeID, "victoryNodeID");

                if (n.HasChoices)
                {
                    if (!string.IsNullOrEmpty(n.nextNodeID)) Debug.LogWarning($"{name}: node '{n.nodeID}' has choices and a nextNodeID; nextNodeID is ignored.", this);
                    if (n.TriggersCombat) Debug.LogWarning($"{name}: node '{n.nodeID}' has choices and an encounterID; combat will never trigger. Put the encounter on a following node.", this);
                    foreach (var c in n.choices)
                    {
                        if (c == null) continue;
                        if (string.IsNullOrWhiteSpace(c.text)) Debug.LogWarning($"{name}: node '{n.nodeID}' has a choice with no text.", this);
                        CheckNode(n.nodeID, c.nextNodeID, "choice target");
                    }
                }

                if (n.TriggersCombat && !encounterIDs.Contains(n.encounterID))
                    Debug.LogWarning($"{name}: node '{n.nodeID}' references missing encounter '{n.encounterID}'.", this);
            }

        if (connectedLocations != null)
            foreach (var loc in connectedLocations)
            {
                if (loc == null) Debug.LogWarning($"{name}: has an empty connectedLocations slot.", this);
                else if (loc == this) Debug.LogWarning($"{name}: is connected to itself.", this);
            }
    }
}

























/*
OLD

using UnityEngine;

[CreateAssetMenu(fileName = "LocationData", menuName = "Scriptable Objects/LocationDialogueData")]
public class LocationData : ScriptableObject
{
    public string locationName;
    public string locationID;
    public string description;
    public string[] dialogue;
    public EntityData[] enemies;
}
*/
