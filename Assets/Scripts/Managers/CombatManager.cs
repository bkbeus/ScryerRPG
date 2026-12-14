using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Backend-only combat logic for a Pokemon-style turn-based RPG.
/// Holds up to 3 player and 6 enemy combatants (built from EntityData templates),
/// collects player move choices, orders all actions (move priority, then initiative),
/// and resolves them. GameManager calls the public methods; UI subscribes to events.
/// EntityData assets are never modified; runtime HP lives on Combatant.
/// </summary>
public class CombatManager : MonoBehaviour
{
    public const int MaxPlayers = 3;
    public const int MaxEnemies = 6;

    // ---------------------------------------------------------------- types
    #region Types
    public enum CombatState { Inactive, AwaitingPlayerInput, Resolving, Victory, Defeat }
    public enum Side { Player, Enemy }

    [Serializable]
    public class Combatant
    {
        public EntityData data;
        public Side side;
        public int slot;
        public int currentHealth;

        public bool IsAlive => currentHealth > 0;
        public string Name => data != null ? data.entityName : "???";
        public int MaxHealth => data.MaxHp;

        public Combatant(EntityData data, Side side, int slot)
        {
            this.data = data;
            this.side = side;
            this.slot = slot;
            currentHealth = data.MaxHp;
        }

        /// <summary>Returns the HP actually lost.</summary>
        public int TakeDamage(int amount)
        {
            int before = currentHealth;
            currentHealth = Mathf.Max(0, currentHealth - Mathf.Max(0, amount));
            return before - currentHealth;
        }

        /// <summary>Returns the HP actually restored.</summary>
        public int Heal(int amount)
        {
            int before = currentHealth;
            currentHealth = Mathf.Min(MaxHealth, currentHealth + Mathf.Max(0, amount));
            return currentHealth - before;
        }
    }

    public struct CombatAction
    {
        public Combatant actor;
        public MoveData move;
        public Combatant primaryTarget; // only used by SingleEnemy / SingleAlly; may be retargeted
    }

    public struct ActionResult
    {
        public Combatant actor;
        public Combatant target;
        public MoveData move;
        public bool missed;
        public bool crit;
        public int amount;          // damage dealt, or HP healed
        public bool wasHeal;
        public bool targetDefeated;
    }
    #endregion
    // --------------------------------------------------------------- state
    #region State
    public CombatState State { get; private set; } = CombatState.Inactive;
    public int TurnNumber { get; private set; }

    public IReadOnlyList<Combatant> Players => players;
    public IReadOnlyList<Combatant> Enemies => enemies;

    private readonly List<Combatant> players = new List<Combatant>(MaxPlayers);
    private readonly List<Combatant> enemies = new List<Combatant>(MaxEnemies);
    private readonly Dictionary<int, CombatAction> pendingPlayerActions = new Dictionary<int, CombatAction>();

    // ------------------------------------------------------------- events

    public event Action OnCombatStarted;
    public event Action<int> OnTurnStarted;
    public event Action<Combatant, MoveData> OnMoveUsed;        // "X used Y!" (before per-target results)
    public event Action<ActionResult> OnActionExecuted;         // one per target
    public event Action<Combatant> OnCombatantDefeated;
    public event Action<int> OnTurnEnded;
    public event Action<CombatState> OnCombatEnded;             // Victory or Defeat

    // ------------------------------------------------------- setup / teardown

    public bool StartCombat(IList<EntityData> playerData, IList<EntityData> enemyData)
    {
        if (playerData == null || playerData.Count == 0 || playerData.Count > MaxPlayers)
        {
            Debug.LogError($"CombatManager: need 1-{MaxPlayers} player entities.");
            return false;
        }
        if (enemyData == null || enemyData.Count == 0 || enemyData.Count > MaxEnemies)
        {
            Debug.LogError($"CombatManager: need 1-{MaxEnemies} enemy entities.");
            return false;
        }
        if (playerData.Any(d => d == null || d.UsableMoveCount == 0) ||
            enemyData.Any(d => d == null || d.UsableMoveCount == 0))
        {
            Debug.LogError("CombatManager: every entity needs EntityData with at least one valid move.");
            return false;
        }

        ClearCombat();

        for (int i = 0; i < playerData.Count; i++) players.Add(new Combatant(playerData[i], Side.Player, i));
        for (int i = 0; i < enemyData.Count; i++) enemies.Add(new Combatant(enemyData[i], Side.Enemy, i));

        OnCombatStarted?.Invoke();
        BeginNextTurn();
        return true;
    }

    public void ClearCombat()
    {
        players.Clear();
        enemies.Clear();
        pendingPlayerActions.Clear();
        TurnNumber = 0;
        State = CombatState.Inactive;
    }
    #endregion
    // ---------------------------------------------------------- player input
    #region Input
    /// <summary>
    /// Queue a move for one player character. targetSlot is an index into the enemy list for
    /// SingleEnemy moves, or the player list for SingleAlly moves; ignored for Self/AllEnemies.
    /// Overwrites any earlier choice for that character this turn.
    /// </summary>
    public bool SubmitPlayerAction(int playerSlot, int moveIndex, int targetSlot = -1)
    {
        if (State != CombatState.AwaitingPlayerInput) return false;
        if (!IsValidSlot(players, playerSlot) || !players[playerSlot].IsAlive) return false;

        var actor = players[playerSlot];
        var move = actor.data.GetMove(moveIndex);
        if (move == null) return false;

        Combatant target = null;
        switch (move.target)
        {
            case MoveTarget.SingleEnemy:
                if (!IsValidSlot(enemies, targetSlot) || !enemies[targetSlot].IsAlive) return false;
                target = enemies[targetSlot];
                break;
            case MoveTarget.SingleAlly:
                if (!IsValidSlot(players, targetSlot) || !players[targetSlot].IsAlive) return false;
                target = players[targetSlot];
                break;
        }

        pendingPlayerActions[playerSlot] = new CombatAction { actor = actor, move = move, primaryTarget = target };
        return true;
    }

    public void CancelPlayerAction(int playerSlot) => pendingPlayerActions.Remove(playerSlot);

    public bool AllPlayerActionsSubmitted()
    {
        foreach (var p in players)
            if (p.IsAlive && !pendingPlayerActions.ContainsKey(p.slot)) return false;
        return true;
    }

    /// <summary>Living targets a UI can offer for a given player move (empty for Self/AllEnemies).</summary>
    public IReadOnlyList<Combatant> GetValidTargets(int playerSlot, int moveIndex)
    {
        if (!IsValidSlot(players, playerSlot)) return Array.Empty<Combatant>();
        var move = players[playerSlot].data.GetMove(moveIndex);
        if (move == null) return Array.Empty<Combatant>();

        switch (move.target)
        {
            case MoveTarget.SingleEnemy: return enemies.Where(c => c.IsAlive).ToList();
            case MoveTarget.SingleAlly: return players.Where(c => c.IsAlive).ToList();
            default: return Array.Empty<Combatant>();
        }
    }
    #endregion
    // ------------------------------------------------------------ resolution
    #region Resolution
    public bool ExecuteTurn()
    {
        if (State != CombatState.AwaitingPlayerInput || !AllPlayerActionsSubmitted()) return false;

        State = CombatState.Resolving;

        var queue = new List<CombatAction>(pendingPlayerActions.Values);
        queue.AddRange(BuildEnemyActions());

        var ordered = queue
            .OrderByDescending(a => a.move.priority)
            .ThenByDescending(a => a.actor.data.initiative)
            .ThenBy(_ => UnityEngine.Random.value)   // random tiebreak
            .ToList();

        foreach (var action in ordered)
        {
            if (!action.actor.IsAlive) continue;      // defeated earlier this turn

            var targets = ResolveTargets(action);
            if (targets.Count == 0) continue;         // nothing valid left to act on

            OnMoveUsed?.Invoke(action.actor, action.move);
            foreach (var target in targets)
            {
                ResolveOnTarget(action, target);
                if (CheckForCombatEnd()) return true;
            }
        }

        OnTurnEnded?.Invoke(TurnNumber);
        BeginNextTurn();
        return true;
    }

    private List<Combatant> ResolveTargets(CombatAction a)
    {
        var allies = a.actor.side == Side.Player ? players : enemies;
        var foes = a.actor.side == Side.Player ? enemies : players;

        switch (a.move.target)
        {
            case MoveTarget.Self:
                return new List<Combatant> { a.actor };

            case MoveTarget.AllEnemies:
                return foes.Where(c => c.IsAlive).ToList();

            case MoveTarget.SingleAlly:
                return OneOrRetarget(a.primaryTarget, allies);

            default: // SingleEnemy
                return OneOrRetarget(a.primaryTarget, foes);
        }
    }

    private static List<Combatant> OneOrRetarget(Combatant preferred, List<Combatant> pool)
    {
        if (preferred != null && preferred.IsAlive) return new List<Combatant> { preferred };
        var fallback = PickRandomLiving(pool);
        return fallback != null ? new List<Combatant> { fallback } : new List<Combatant>();
    }

    private void ResolveOnTarget(CombatAction action, Combatant target)
    {
        var move = action.move;
        var result = new ActionResult { actor = action.actor, target = target, move = move };

        switch (move.category)
        {
            case MoveCategory.Damage:
                if (UnityEngine.Random.Range(0, 100) >= move.accuracy)
                {
                    result.missed = true;
                    break;
                }
                result.crit = UnityEngine.Random.Range(0, 100) < action.actor.data.critChance;
                result.amount = target.TakeDamage(CalculateDamage(action.actor, target, move, result.crit));
                break;

            case MoveCategory.Heal:
                result.wasHeal = true;
                result.amount = target.Heal(CalculateHeal(action.actor, move));
                break;
        }

        result.targetDefeated = !target.IsAlive;
        OnActionExecuted?.Invoke(result);
        if (result.targetDefeated) OnCombatantDefeated?.Invoke(target);
    }

    /// <summary>Placeholder formulas; override or replace as the design firms up.</summary>
    protected virtual int CalculateDamage(Combatant attacker, Combatant defender, MoveData move, bool crit)
    {
        float raw = attacker.data.attack + move.power - defender.data.defense;
        raw *= UnityEngine.Random.Range(0.85f, 1f);
        if (crit) raw *= attacker.data.critMultiplier;
        return Mathf.Max(1, Mathf.RoundToInt(raw));
    }

    protected virtual int CalculateHeal(Combatant healer, MoveData move) => move.power;
    #endregion
    // --------------------------------------------------------------- enemy AI
    #region Enemy AI
    /// <summary>Placeholder AI: each living enemy uses a random valid move on a random valid target.</summary>
    protected virtual List<CombatAction> BuildEnemyActions()
    {
        var actions = new List<CombatAction>();
        foreach (var enemy in enemies)
        {
            if (!enemy.IsAlive) continue;

            var usable = new List<MoveData>();
            for (int i = 0; i < EntityData.MaxMoves; i++)
            {
                var m = enemy.data.GetMove(i);
                if (m != null) usable.Add(m);
            }
            if (usable.Count == 0) continue;

            var move = usable[UnityEngine.Random.Range(0, usable.Count)];
            Combatant target = null;
            if (move.target == MoveTarget.SingleEnemy) target = PickRandomLiving(players);
            else if (move.target == MoveTarget.SingleAlly) target = PickRandomLiving(enemies);

            actions.Add(new CombatAction { actor = enemy, move = move, primaryTarget = target });
        }
        return actions;
    }
    #endregion
    // ---------------------------------------------------------------- rewards
    #region Rewards
    /// <summary>Totals XP/gold from defeated enemies. GameManager reads this after Victory.</summary>
    public (int xp, int gold) GetVictoryRewards()
    {
        if (State != CombatState.Victory) return (0, 0);
        return (enemies.Sum(e => e.data.xpReward), enemies.Sum(e => e.data.goldReward));
    }
    #endregion
    // ---------------------------------------------------------------- helpers
    #region Helpers
    private void BeginNextTurn()
    {
        pendingPlayerActions.Clear();
        TurnNumber++;
        State = CombatState.AwaitingPlayerInput;
        OnTurnStarted?.Invoke(TurnNumber);
    }

    private bool CheckForCombatEnd()
    {
        bool playersAlive = players.Any(p => p.IsAlive);
        bool enemiesAlive = enemies.Any(e => e.IsAlive);
        if (playersAlive && enemiesAlive) return false;

        State = enemiesAlive ? CombatState.Defeat : CombatState.Victory;
        pendingPlayerActions.Clear();
        OnCombatEnded?.Invoke(State);
        return true;
    }

    private static Combatant PickRandomLiving(List<Combatant> pool)
    {
        var living = pool.Where(c => c.IsAlive).ToList();
        return living.Count == 0 ? null : living[UnityEngine.Random.Range(0, living.Count)];
    }

    private static bool IsValidSlot(List<Combatant> list, int slot) => slot >= 0 && slot < list.Count;
    #endregion
}










































































/*

///////OLD COMBAT MANAGER: 

using UnityEngine;
using System;


public class CombatManager : MonoBehaviour
{
    [SerializeField] GameObject[] playerLocation;
    [SerializeField] GameObject[] enemyLocations;
    [SerializeField] GameObject selectionTriangle;
    [SerializeField] EntityData[] players;
    private EntityData[] enemies;
    private EntityData[] combatants;
    private int selectedEntity = 0;  
    
    #region SelectionTriangle
    private void SetSelectionTriangleLocation(int entityNum){}
    private void MoveSelectionTriangleLeft(){}
    private void MoveSelectionTriangleRight(){}
    private void EnableSelectionTriangle()
    {
        selectionTriangle.SetActive(true);
    }
    private void DisableSelectionTriangle()
    {
        selectionTriangle.SetActive(false);
    }
    #endregion
    
    #region Combat buttons
    private String displayText = "";
    private String[] buttonText = {"","","",""};
    private void SetButtonTextToEntityMoves(EntityData ed)
    {
        buttonText[0] = ed.moves[0];
        buttonText[1] = ed.moves[1];
        buttonText[2] = ed.moves[2];
        buttonText[3] = ed.moves[3];
    }
    #endregion


    public void StartCombat(string combatCode, LocationData locationData)
    {
        LoadCombatants(combatCode,locationData);
        LoadSprites();
    }
    public void PlayTurn(int[] playerMoves, int[][] playerTargets)
    {
        for (int i = 0; i < players.Length; i++)
        {
            PlayIndividualCombatantTurn(combatants[i].IsPlayer, i, playerMoves[i], playerTargets[i]);
        }
    }
    



    private void LoadCombatants(string combatCode, LocationData locationData)
    {
        selectionTriangle.SetActive(false);
        //converts characters after "cmbt" from the combat code into an array of int
        string enemyValuesString = combatCode.Substring(4);
        Debug.Log(enemyValuesString);
        char[] enemyValuesChar = enemyValuesString.ToCharArray();
        int[] enemyValues = new int[enemyValuesChar.Length];
        for(int i = 0; i < enemyValues.Length; i++)
        {
            enemyValues[i] = enemyValuesChar[i] - '0';
        }
        
        enemies = new EntityData[enemyValues.Length];
        for(int i = 0; i < enemies.Length; i++)
        {
            enemies[i] = locationData.enemies[enemyValues[i]];
        }

        //Populates combatants by adding players and enemeies. 
        int numOfCombatants = enemies.Length + players.Length;
        combatants = new EntityData[numOfCombatants];
        int enemiesIterator = 0;
        for(int i = 0; i < combatants.Length; i++)
        {
            if (i < players.Length)
            {
                combatants[i] = players[i];
            }
            else
            {
                combatants[i] = enemies[enemiesIterator++];
            }
        }
    }

    private void LoadSprites()
    {
        for(int i = 0; i < enemyLocations.Length; i++)
        {
            if (i < enemies.Length)
            {  
                enemyLocations[i].GetComponent<SpriteRenderer>().sprite = enemies[i].sprite;
            }
            else
            {
                enemyLocations[i].GetComponent<SpriteRenderer>().sprite = null;
            }
        }
        playerLocation[0].GetComponent<SpriteRenderer>().sprite = players[0].sprite;
        playerLocation[1].GetComponent<SpriteRenderer>().sprite = players[1].sprite;
        playerLocation[2].GetComponent<SpriteRenderer>().sprite = players[2].sprite;
    }
    
    private void PlayIndividualCombatantTurn(bool isPlayer, int combatant, int move, int[] targets)
    {
        //GUS TIME
        switch (combatants[combatant].moves[move])
        {
            case "attack": 
                Debug.Log("doodoo");
                break;
        }
    }

    //Baseline Effects of Moves
    private void DealDamage(int target, int dmg)
    {
        combatants[target].TakeDamage(dmg);
    }
    
    //List of all Moves
    private void Attack(int actingEntity, int target, int dmg)
    {
        DealDamage(target,combatants[actingEntity].Strength);
    }


}
*/