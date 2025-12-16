using UnityEngine;

public class Fighter : MonoBehaviour
{
    public string fighterName
    ,description;
    public int maxHunger, hunger
    , maxFocus, focus
    , maxMotivation, motivation
    , maxFrustration, frustration;
    public GameObject target { get; set; }
    public bool active { get; set; }
    
    public void ClearTarget()
    {
        target = null;
    }

    //Damage to one
    public void Punch()
    {
        //go to target selection
    }
    //Damage to all
    public void Scream(){}
}
