using UnityEngine;
using TMPro;
public class PlayerMapToken : MonoBehaviour
{
    public float speed = 5.0f;
    public GameObject currentLocation;
    private GameObject moveTarget;
    
    void Update()
    {
        if(moveTarget != null)
        {
            float step = speed * Time.deltaTime;
            transform.position = Vector3.MoveTowards(transform.position, moveTarget.transform.position, step);
            
            if (Vector3.Distance(transform.position, moveTarget.transform.position) < .001f)
            {
                currentLocation = moveTarget;
                moveTarget = null;
            }
        }

    }

    public void SetMoveTarget(GameObject target)
    {
        moveTarget = target;
        currentLocation = null;
    }
}
