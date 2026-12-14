using System;
using UnityEngine;

public enum MoveCategory { Damage, Heal }

public enum MoveTarget{ SingleEnemy, AllEnemies, SingleAlly, Self}

[Serializable]
public class MoveData
{
    public string moveName = "Attack";
    public MoveCategory category = MoveCategory.Damage;
    public MoveTarget target = MoveTarget.SingleEnemy;

    [Min(0)] public int power = 0;                 // added to attack (Damage) or flat heal amount (Heal)
    [Range(0, 100)] public int accuracy = 100;     // % chance to hit; ignored for Heal
    public int priority = 0;                       // higher acts first regardless of initiative

    [TextArea] public string description;

    public bool IsValid => !string.IsNullOrWhiteSpace(moveName);
}

[CreateAssetMenu(fileName = "EntityData", menuName = "Scriptable Objects/EntityData")]
public class EntityData : ScriptableObject
{
    public const int MaxMoves = 4;

    // Meta
    [Header("Meta")]
    public bool isPlayer;
    public bool IsPlayer => isPlayer;
    public string entityName;
    public Sprite sprite;

    //Primary Stats
    //WeaponSkill,BallisticSkill,Strength,Toughness,Initiative,Agility,Dexterity,Intelligence,Willpower,Fellowship
    [Header("Stats")]
    [Min(1)] public int MaxHp = 20;
    [Min(0)] public int attack = 5;
    [Min(0)] public int defense = 2;
    public int initiative = 5;

    [Header("Critical Hits")]
    [Range(0, 100)] public int critChance = 5;             // % per damaging hit
    [Min(1f)] public float critMultiplier = 1.5f;

    // Moves
    [Header("Moves (max 4)")]
    public MoveData[] moves = { new MoveData() };

    // Rewards (enemies only; read by GameManager after Victory)
    [Header("Rewards (enemies)")]
    [Min(0)] public int xpReward = 10;
    [Min(0)] public int goldReward = 5;

    //Derived Stats
    //Wounds,etc


    // Helpers
    public bool HasMove(int index) => moves != null && index >= 0 && index < moves.Length && moves[index] != null && moves[index].IsValid;

    public MoveData GetMove(int index) => HasMove(index) ? moves[index] : null;

    public int UsableMoveCount
    {
        get
        {
            int count = 0;
            if (moves == null) return 0;
            for (int i = 0; i < moves.Length; i++) if (HasMove(i)) count++;
            return count;
        }
    }

    private void OnValidate()
    {
        if (moves != null && moves.Length > MaxMoves)
            Debug.LogWarning($"{name}: has {moves.Length} moves; only the first {MaxMoves} are usable.", this);
    }
}
