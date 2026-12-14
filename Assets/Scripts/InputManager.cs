using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Single source of input for the game. GameManager reads these flags once per frame and
/// forwards what it needs (e.g. Ok -> UIManager.HandleConfirm). Runs before other scripts so
/// the flags are never a frame stale.
/// </summary>
[DefaultExecutionOrder(-100)]
public class InputManager : MonoBehaviour
{
    private bool
        left
        , right
        , up
        , down
        , ok
        , one
        , two
        , three
        , four
        , back
        , esc
        , space
        , mouseLeft
        , mouseRight
        , mouseRightHold
        , mouseRightRelease
    ;
    public bool Left => left;
    public bool Right => right;
    public bool Up => up;
    public bool Down => down;
    public bool Ok => ok;                 // Enter / Numpad Enter / Space
    public bool One => one;
    public bool Two => two;
    public bool Three => three;
    public bool Four => four;
    public bool Back => back;             // Backspace / PageUp
    public bool Esc => esc;
    public bool Space => space;
    public bool MouseLeft => mouseLeft;
    public bool MouseRight => mouseRight;
    public bool MouseRightHold => mouseRightHold;
    public bool MouseRightRelease => mouseRightRelease;

    // Mouse tracking (world space). The map is UI-driven now, so this is only for any
    // future world-space interaction; UI clicks go through the EventSystem.
    private Vector3 mousePosition;
    private RaycastHit2D hit;
    private GameObject hoveredObject;
    private Camera cam;

    public Vector3 MousePosition => mousePosition;
    public GameObject HoveredObject => hoveredObject;
    public bool IsPointerOverUI => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

    private static bool Pressed(Keyboard kb, Key key) => kb != null && kb[key].wasPressedThisFrame;

    private void Update()
    {
        // Fetched every frame so a keyboard/mouse connected after startup still works.
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;

        left = Pressed(keyboard, Key.LeftArrow) || Pressed(keyboard, Key.A);
        right = Pressed(keyboard, Key.RightArrow) || Pressed(keyboard, Key.D);
        up = Pressed(keyboard, Key.UpArrow) || Pressed(keyboard, Key.W);
        down = Pressed(keyboard, Key.DownArrow) || Pressed(keyboard, Key.S);
        ok = Pressed(keyboard, Key.Enter) || Pressed(keyboard, Key.NumpadEnter) || Pressed(keyboard, Key.Space);
        one = Pressed(keyboard, Key.Digit1);
        two = Pressed(keyboard, Key.Digit2);
        three = Pressed(keyboard, Key.Digit3);
        four = Pressed(keyboard, Key.Digit4);
        back = Pressed(keyboard, Key.Backspace) || Pressed(keyboard, Key.PageUp);
        esc = Pressed(keyboard, Key.Escape);
        space = Pressed(keyboard, Key.Space);

        mouseLeft = mouse != null && mouse.leftButton.wasPressedThisFrame;
        mouseRight = mouse != null && mouse.rightButton.wasPressedThisFrame;
        mouseRightHold = mouse != null && mouse.rightButton.isPressed;
        mouseRightRelease = mouse != null && mouse.rightButton.wasReleasedThisFrame;

        hoveredObject = null;
        if (mouse == null) return;
        if (cam == null) cam = Camera.main;
        if (cam == null) return;

        mousePosition = cam.ScreenToWorldPoint(mouse.position.ReadValue());
        if (IsPointerOverUI) return; // don't hover world objects through UI

        hit = Physics2D.Raycast(mousePosition, Vector2.zero);
        if (hit.collider != null) hoveredObject = hit.collider.gameObject;
    }
}