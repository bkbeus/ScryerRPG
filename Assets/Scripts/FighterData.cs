using UnityEngine;

[CreateAssetMenu(fileName = "FighterData", menuName = "Scriptable Objects/FighterData")]
public class FighterData : ScriptableObject
{
    public string fighterName
    ,description;
    public int fighterID;
    public int level,experience;
    public int maxHunger, hunger
    , maxFocus, focus
    , maxMotivation, motivation
    , maxFrustration, frustration;
    public int initiative;
    public bool active { get; set; } = false; 
}
