using System.Collections.Generic;
using UnityEngine;

public class CombatArena : MonoBehaviour
{
    //Players
    public GameObject tony, kevin, mario;
    //Enemies
    public GameObject enemy1, enemy2, enemy3, enemy4, enemy5, enemy6, enemy7, enemy8;
    List<GameObject> Combatants;
    
    void Start()
    {
        //Add Combatants
        if(tony!=null) Combatants.Add(tony);
        if(kevin!=null) Combatants.Add(kevin);
        if(mario!=null) Combatants.Add(mario);
        
        if(enemy1!=null) Combatants.Add(enemy1);
        if(enemy2!=null) Combatants.Add(enemy2);
        if(enemy3!=null) Combatants.Add(enemy3);
        if(enemy4!=null) Combatants.Add(enemy4);
        if(enemy5!=null) Combatants.Add(enemy5);
        if(enemy6!=null) Combatants.Add(enemy6);
        if(enemy7!=null) Combatants.Add(enemy7);
        if(enemy8!=null) Combatants.Add(enemy8);
    }
    void Update()
    {
        
    }    

    public void AddEnemy(GameObject enemy)
    {
        Combatants.Add(enemy);
    }
}
