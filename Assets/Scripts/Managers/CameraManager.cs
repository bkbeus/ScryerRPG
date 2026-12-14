using UnityEngine;

public class CameraManager : MonoBehaviour
{
    public GameObject inputManager;
    InputManager im;
    Vector3 panMouseInitialPosition;
    Vector3 panCamInitialPosition;
    public bool panning;

    void Start()
    {
       im = inputManager.GetComponent<InputManager>();
       panning = false;
    }
    void Update()
    {
        // if (!panning)
        // {
        //     if (im.MouseRight)
        //     {
        //         panCamInitialPosition = transform.position;
        //         panMouseInitialPosition = Camera.main.ScreenToViewportPoint(im.MousePosition);
        //         panning = true;
        //     }
        // }
        // else
        // {
        //     if (im.MouseRightHold)
        //     {
        //         var mouse = Camera.main.ScreenToViewportPoint(im.MousePosition);
        //         var delta = mouse - panMouseInitialPosition;
        //         delta.x *= Camera.main.aspect * Camera.main.orthographicSize / 0.5f;
        //         delta.y *= Camera.main.orthographicSize / 0.5f;
        //         transform.position = panCamInitialPosition - delta;
        //     }
        //     else
        //     {
        //         panning = false;
        //     }
        // }
    }
}