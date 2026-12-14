using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Owns everything drawn in world space: the map (hand-placed nodes, player token) and the
/// combat stage (background, combatant sprites, highlights, hit / defeat effects).
/// The Canvas (UIManager) only holds menus.
///
/// Like the other managers it is called by GameManager (wm) and never calls another manager.
/// It does no input polling: GameManager passes in the object under the mouse
/// (InputManager.HoveredObject) and asks which node / combatant it belongs to.
///
/// Put this component on an always-active object (e.g. "Managers"), NOT on mapRoot / combatRoot,
/// because its coroutines must keep running while those roots are switched on and off.
/// </summary>
public class WorldManager : MonoBehaviour
{
    public enum WorldView { Map, Combat }

    /// <summary>Outcome of TryTravelTo, so GameManager can react (e.g. show a notification) without knowing the map rules.</summary>
    public enum TravelResult { Started, Busy, AlreadyThere, NotConnected, Unavailable }

    private enum HighlightKind { None, Actor, Target }

    #region Visual Helpers

    private class NodeVisual
    {
        public LocationData location;
        public GameObject go;
        public SpriteRenderer sprite;
    }

    private class CombatantVisual
    {
        public CombatManager.Combatant combatant;
        public GameObject go;
        public SpriteRenderer sprite;
        public SpriteRenderer highlight;       // optional marker object
        public Vector3 home;                   // resting world position
        public Color baseColor = Color.white;
        public HighlightKind kind;
        public bool defeated;
        public Coroutine routine;              // running effect, if any
    }

    #endregion

    #region Inspector

    [Header("Roots (switched by SetView)")]
    [SerializeField] private GameObject mapRoot;                 // map art, lines, token and the hand-placed nodes live under this
    [SerializeField] private GameObject combatRoot;              // combat background and slot transforms live under this

    [Header("Rendering (spawned combat sprites)")]
    [SerializeField] private string sortingLayerName = "Default";
    [SerializeField] private int combatantSortingOrder = 2;      // highlights use +1

    [Header("Map")]
    public MapNode[] mapNodes;                                   // the hand-placed MapNode objects in the scene (MapNode.locationData links each to a location)
    private LocationData startLocation;         // where the token begins; must have a MapNode in mapNodes
    [SerializeField] private Transform playerToken;              // scene object; give it NO collider
    [SerializeField] private float tokenMoveDuration = 0.6f;
    [SerializeField] private Color currentNodeColor = new Color(1f, 0.85f, 0.3f);
    [SerializeField] private Color reachableNodeColor = Color.white;
    [SerializeField] private Color lockedNodeColor = new Color(0.55f, 0.55f, 0.55f);

    [Header("Combat Stage")]
    [SerializeField] private SpriteRenderer combatBackground;
    [SerializeField] private Transform[] partySlots = new Transform[CombatManager.MaxPlayers];
    [SerializeField] private Transform[] enemySlots = new Transform[CombatManager.MaxEnemies];
    [SerializeField] private GameObject combatantPrefab;         // optional: SpriteRenderer (+ Collider2D, + child named "Highlight")
    [SerializeField] private Sprite highlightSprite;             // optional marker shown above a head when the prefab has no "Highlight" child
    [SerializeField] private bool flipPartySprites;
    [SerializeField] private bool flipEnemySprites = true;

    [Header("Highlights")]
    [SerializeField] private Color actorHighlightColor = new Color(1f, 0.85f, 0.3f);
    [SerializeField] private Color targetHighlightColor = new Color(1f, 0.4f, 0.35f);
    [SerializeField] private Color hoverHighlightColor = Color.white;     // a valid target while the mouse is over it
    [SerializeField, Range(0f, 1f)] private float tintStrength = 0.35f;   // used when there is no highlight object

    [Header("Combat Effects")]
    [SerializeField] private float lungeDistance = 0.6f;
    [SerializeField] private float lungeDuration = 0.25f;
    [SerializeField] private float hitDuration = 0.3f;
    [SerializeField] private float shakeMagnitude = 0.12f;
    [SerializeField] private Color hitColor = new Color(1f, 0.3f, 0.3f);
    [SerializeField] private Color healColor = new Color(0.4f, 1f, 0.5f);
    [SerializeField] private float defeatFadeDuration = 0.5f;
    [SerializeField] private Color defeatedColor = new Color(0.3f, 0.3f, 0.3f, 0.4f);

    #endregion

    #region State

    public bool IsMoving { get; private set; }

    /// <summary>The location the token is on (the start location until the first completed move).</summary>
    public LocationData CurrentLocation => currentLocation;

    // map
    private readonly Dictionary<LocationData, NodeVisual> nodes = new Dictionary<LocationData, NodeVisual>();
    private readonly Dictionary<GameObject, NodeVisual> nodeByObject = new Dictionary<GameObject, NodeVisual>();
    private LocationData currentLocation;

    // combat
    private readonly Dictionary<CombatManager.Combatant, CombatantVisual> views = new Dictionary<CombatManager.Combatant, CombatantVisual>();
    private readonly Dictionary<GameObject, CombatantVisual> viewByObject = new Dictionary<GameObject, CombatantVisual>();
    private CombatantVisual hovered;                 // valid target currently under the mouse, if any

    #endregion

    #region Unity

    // Initializes itself, so it is ready before any manager's Start; GameManager only reads CurrentLocation afterwards.
    private void Awake()
    {
        startLocation = mapNodes[0].GetComponent<MapNode>().locationData;
        SetView(WorldView.Map);
        InitializeMap();
    }

    #endregion

    #region View

    /// <summary>Shows the map or the combat stage. GameManager calls this when the UI actually switches screens (after any fade midpoint).</summary>
    public void SetView(WorldView view)
    {
        if (mapRoot != null) mapRoot.SetActive(view == WorldView.Map);
        if (combatRoot != null) combatRoot.SetActive(view == WorldView.Combat);
    }

    #endregion

    #region Map

    /// <summary>
    /// Registers the hand-placed nodes from mapNodes, then puts the token on startLocation. Runs once from Awake.
    /// Nodes, connection lines and the map art are placed in the scene by hand (under mapRoot);
    /// which locations the player may travel between is still decided by LocationData.connectedLocations.
    /// </summary>
    private void InitializeMap()
    {
        nodes.Clear();
        nodeByObject.Clear();

        if (mapNodes == null || mapNodes.Length == 0)
        {
            Debug.LogError("WorldManager: mapNodes is empty. Drag the MapNode objects from the scene into the array.", this);
            return;
        }

        foreach (var node in mapNodes)
        {
            if (node == null)
            {
                Debug.LogWarning("WorldManager: mapNodes has an empty slot.", this);
                continue;
            }
            if (node.locationData == null)
            {
                Debug.LogWarning($"WorldManager: '{node.name}' has no locationData.", node);
                continue;
            }
            if (nodes.ContainsKey(node.locationData))
            {
                Debug.LogWarning($"WorldManager: '{node.name}' uses '{node.locationData.locationName}', which another node already has. Ignoring it.", node);
                continue;
            }
            if (node.GetComponentInChildren<Collider2D>() == null)
                Debug.LogWarning($"WorldManager: '{node.name}' has no Collider2D, so it can't be clicked.", node);

            var sprite = node.GetComponent<SpriteRenderer>();
            if (sprite == null) sprite = node.GetComponentInChildren<SpriteRenderer>();

            var visual = new NodeVisual { location = node.locationData, go = node.gameObject, sprite = sprite };
            nodes.Add(node.locationData, visual);
            nodeByObject.Add(node.gameObject, visual);
        }

        // A MapNode in the scene that never made it into the array can't be clicked; say so.
        if (mapRoot != null)
        {
            foreach (var found in mapRoot.GetComponentsInChildren<MapNode>(true))
                if (!nodeByObject.ContainsKey(found.gameObject))
                    Debug.LogWarning($"WorldManager: '{found.name}' is under mapRoot but isn't registered (not in mapNodes, or its location is missing / duplicated).", found);
        }

        // A connection in LocationData with no node to travel to.
        foreach (var loc in nodes.Keys)
        {
            if (loc.connectedLocations == null) continue;
            foreach (var other in loc.connectedLocations)
                if (other != null && !nodes.ContainsKey(other))
                    Debug.LogWarning($"WorldManager: '{loc.locationName}' connects to '{other.locationName}', which has no MapNode in mapNodes.", this);
        }

        if (startLocation == null)
        {
            Debug.LogError("WorldManager: startLocation is not assigned.", this);
            RefreshNodes();
            return;
        }
        if (!nodes.ContainsKey(startLocation))
            Debug.LogError($"WorldManager: startLocation '{startLocation.locationName}' has no MapNode in mapNodes.", this);

        SetCurrentLocation(startLocation);
        PlaceTokenAt(startLocation);
    }

    /// <summary>Marks the current node, tints reachable vs locked nodes.</summary>
    private void SetCurrentLocation(LocationData location)
    {
        currentLocation = location;
        RefreshNodes();
    }

    private void RefreshNodes()
    {
        foreach (var kv in nodes)
        {
            if (kv.Value.sprite == null) continue;
            bool isCurrent = kv.Key == currentLocation;
            bool reachable = currentLocation != null && currentLocation.IsConnectedTo(kv.Key);
            kv.Value.sprite.color = isCurrent ? currentNodeColor : (reachable ? reachableNodeColor : lockedNodeColor);
        }
    }

    /// <summary>Which node (if any) does this object belong to? False while the token is moving.</summary>
    public bool TryGetLocation(GameObject hit, out LocationData location)
    {
        location = null;
        if (IsMoving || !Resolve(hit, nodeByObject, out var visual)) return false;
        location = visual.location;
        return true;
    }

    #region Player Token

    private void PlaceTokenAt(LocationData location)
    {
        if (playerToken == null || location == null) return;
        if (!nodes.TryGetValue(location, out var node))
        {
            Debug.LogWarning($"WorldManager: no MapNode in mapNodes uses '{location.locationName}', so the token can't be placed there.", this);
            return;
        }

        Vector3 p = node.go.transform.position;
        p.z = playerToken.position.z;
        playerToken.position = p;
    }

    /// <summary>
    /// Travels from CurrentLocation to a connected location: animates the token, makes the destination the
    /// current location, then calls onArrived(destination). Nothing happens unless the result is Started.
    /// </summary>
    public TravelResult TryTravelTo(LocationData destination, Action<LocationData> onArrived = null)
    {
        if (IsMoving) return TravelResult.Busy;
        if (destination == null || currentLocation == null || !nodes.ContainsKey(destination)) return TravelResult.Unavailable;
        if (destination == currentLocation) return TravelResult.AlreadyThere;
        if (!currentLocation.IsConnectedTo(destination)) return TravelResult.NotConnected;

        if (playerToken == null)   // no token assigned: snap so the game isn't stuck
        {
            SetCurrentLocation(destination);
            onArrived?.Invoke(destination);
            return TravelResult.Started;
        }

        StartCoroutine(MoveTokenRoutine(destination, onArrived));
        return TravelResult.Started;
    }

    private IEnumerator MoveTokenRoutine(LocationData destination, Action<LocationData> onArrived)
    {
        IsMoving = true;

        Vector3 from = playerToken.position;
        Vector3 to = nodes[destination].go.transform.position;
        to.z = from.z;

        float t = 0f;
        while (t < tokenMoveDuration)
        {
            t += Time.deltaTime;
            float k = tokenMoveDuration > 0f ? Mathf.SmoothStep(0f, 1f, t / tokenMoveDuration) : 1f;
            playerToken.position = Vector3.Lerp(from, to, k);
            yield return null;
        }
        playerToken.position = to;

        IsMoving = false;
        SetCurrentLocation(destination);
        onArrived?.Invoke(destination);
    }

    #endregion

    #endregion

    #region Combat Stage

    /// <summary>Optional per-encounter background. Null keeps the current one.</summary>
    public void SetCombatBackground(Sprite background)
    {
        if (combatBackground != null && background != null) combatBackground.sprite = background;
    }

    /// <summary>Spawns a sprite per combatant at its slot (slot index = CombatManager slot).</summary>
    public void BindCombat(IReadOnlyList<CombatManager.Combatant> players, IReadOnlyList<CombatManager.Combatant> enemies)
    {
        ClearCombat();
        SpawnSide(players, partySlots, flipPartySprites);
        SpawnSide(enemies, enemySlots, flipEnemySprites);
    }

    private void SpawnSide(IReadOnlyList<CombatManager.Combatant> list, Transform[] slots, bool flip)
    {
        if (list == null) return;

        for (int i = 0; i < list.Count; i++)
        {
            if (slots == null || i >= slots.Length || slots[i] == null)
            {
                Debug.LogWarning($"WorldManager: no stage slot assigned for {list[i].side} #{i}.", this);
                continue;
            }

            var visual = CreateVisual(list[i], slots[i], flip);
            views.Add(list[i], visual);
            viewByObject.Add(visual.go, visual);
        }
    }

    private CombatantVisual CreateVisual(CombatManager.Combatant c, Transform slot, bool flip)
    {
        GameObject go = combatantPrefab != null ? Instantiate(combatantPrefab, slot) : new GameObject();
        go.transform.SetParent(slot, false);
        go.transform.localPosition = Vector3.zero;
        go.name = $"{c.Name} ({c.side} {c.slot})";

        var sr = go.GetComponent<SpriteRenderer>();
        if (sr == null) sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = c.data.sprite;
        sr.flipX = flip;
        sr.sortingLayerName = sortingLayerName;
        sr.sortingOrder = combatantSortingOrder;
        if (sr.sprite == null) Debug.LogWarning($"WorldManager: '{c.Name}' has no sprite in its EntityData.", go);

        // Click-to-target needs a collider. Fit one to the sprite if the prefab didn't bring its own.
        if (go.GetComponentInChildren<Collider2D>() == null)
        {
            var box = go.AddComponent<BoxCollider2D>();
            if (sr.sprite != null)
            {
                box.size = sr.sprite.bounds.size;
                Vector2 offset = sr.sprite.bounds.center;
                if (flip) offset.x = -offset.x;
                box.offset = offset;
            }
        }

        SpriteRenderer highlight = null;
        var child = go.transform.Find("Highlight");
        if (child != null)
        {
            highlight = child.GetComponent<SpriteRenderer>();
        }
        else if (highlightSprite != null)
        {
            var hgo = new GameObject("Highlight");
            hgo.transform.SetParent(go.transform, false);
            highlight = hgo.AddComponent<SpriteRenderer>();
            highlight.sprite = highlightSprite;
            float top = sr.sprite != null ? sr.sprite.bounds.max.y : 0.5f;
            hgo.transform.localPosition = new Vector3(0f, top + highlightSprite.bounds.extents.y + 0.1f, 0f);
        }

        if (highlight != null)
        {
            highlight.sortingLayerName = sortingLayerName;
            highlight.sortingOrder = combatantSortingOrder + 1;
            highlight.gameObject.SetActive(false);
        }

        return new CombatantVisual
        {
            combatant = c,
            go = go,
            sprite = sr,
            highlight = highlight,
            home = go.transform.position
        };
    }

    /// <summary>Removes all combatant sprites. GameManager calls this once the combat screen is gone.</summary>
    public void ClearCombat()
    {
        foreach (var v in views.Values)
        {
            if (v.routine != null) StopCoroutine(v.routine);
            if (v.go != null) Destroy(v.go);
        }
        views.Clear();
        viewByObject.Clear();
        hovered = null;
    }

    /// <summary>Which combatant (if any) does this object belong to?</summary>
    public bool TryGetCombatant(GameObject hit, out CombatManager.Combatant combatant)
    {
        combatant = null;
        if (!Resolve(hit, viewByObject, out var visual)) return false;
        combatant = visual.combatant;
        return true;
    }

    /// <summary>
    /// Marks the acting character and the valid targets. Null / empty clears them.
    /// Uses a "Highlight" child if there is one, otherwise tints the sprite.
    /// </summary>
    public void SetHighlights(CombatManager.Combatant actor, IReadOnlyList<CombatManager.Combatant> targets)
    {
        hovered = null;   // targets changed; SetHoveredTarget re-establishes the hover on the next frame

        foreach (var v in views.Values)
        {
            var kind = HighlightKind.None;
            if (targets != null && Contains(targets, v.combatant)) kind = HighlightKind.Target;
            else if (actor != null && v.combatant == actor) kind = HighlightKind.Actor;

            v.kind = kind;
            if (v.highlight != null)
                v.highlight.gameObject.SetActive(kind != HighlightKind.None && !v.defeated);

            ApplyHighlightColors(v);
        }
    }

    /// <summary>
    /// Call every frame with the object under the mouse (null when targeting isn't active).
    /// If it is one of the current valid targets, its highlight switches to hoverHighlightColor.
    /// </summary>
    public void SetHoveredTarget(GameObject hit)
    {
        CombatantVisual next = null;
        if (hit != null && Resolve(hit, viewByObject, out var v) && v.kind == HighlightKind.Target && !v.defeated)
            next = v;

        if (next == hovered) return;

        var previous = hovered;
        hovered = next;
        if (previous != null) ApplyHighlightColors(previous);
        if (next != null) ApplyHighlightColors(next);
    }

    private Color HighlightColor(CombatantVisual v)
    {
        if (v == hovered) return hoverHighlightColor;
        return v.kind == HighlightKind.Actor ? actorHighlightColor : targetHighlightColor;
    }

    private void ApplyHighlightColors(CombatantVisual v)
    {
        if (v == null || v.go == null) return;
        if (v.highlight != null) v.highlight.color = HighlightColor(v);
        if (v.routine == null) v.sprite.color = RestColor(v);   // a running effect restores the color when it ends
    }

    private Color RestColor(CombatantVisual v)
    {
        if (v.defeated) return defeatedColor;
        if (v.highlight == null && v.kind != HighlightKind.None)
            return Color.Lerp(v.baseColor, HighlightColor(v), tintStrength);
        return v.baseColor;
    }

    #region Effects (call when the matching log line is shown)

    /// <summary>"X used Y!" — attackers lunge toward the opposing side, everything else hops.</summary>
    public void PlayMoveUsed(CombatManager.Combatant actor, MoveData move)
    {
        if (actor == null || move == null || !views.TryGetValue(actor, out var v) || v.defeated) return;

        bool offensive = move.category == MoveCategory.Damage;
        Vector3 dir = offensive ? DirectionToOpponents(v) : Vector3.up;
        float distance = offensive ? lungeDistance : lungeDistance * 0.4f;
        Run(v, LungeRoutine(v, dir, distance));
    }

    /// <summary>Hit flash + shake on damage, green flash on heal, a small hop on a miss.</summary>
    public void PlayActionResult(CombatManager.ActionResult r)
    {
        if (r.target == null || !views.TryGetValue(r.target, out var v) || v.defeated) return;

        if (r.missed) Run(v, LungeRoutine(v, Vector3.up, lungeDistance * 0.4f));
        else if (r.wasHeal) Run(v, FlashRoutine(v, healColor, false));
        else Run(v, FlashRoutine(v, hitColor, true));
    }

    /// <summary>Fades the sprite to its defeated look.</summary>
    public void PlayDefeat(CombatManager.Combatant combatant)
    {
        if (combatant == null || !views.TryGetValue(combatant, out var v)) return;

        v.defeated = true;
        v.kind = HighlightKind.None;
        if (hovered == v) hovered = null;
        if (v.highlight != null) v.highlight.gameObject.SetActive(false);
        Run(v, DefeatRoutine(v));
    }

    private void Run(CombatantVisual v, IEnumerator routine)
    {
        if (v.routine != null)
        {
            StopCoroutine(v.routine);
            ResetVisual(v);
        }
        v.routine = StartCoroutine(routine);
    }

    private void ResetVisual(CombatantVisual v)
    {
        v.routine = null;
        if (v.go == null) return;
        v.go.transform.position = v.home;
        v.sprite.color = RestColor(v);
    }

    private Vector3 DirectionToOpponents(CombatantVisual v)
    {
        Vector3 sum = Vector3.zero;
        int count = 0;
        foreach (var other in views.Values)
        {
            if (other.combatant.side == v.combatant.side || other.defeated) continue;
            sum += other.go.transform.position;
            count++;
        }

        Vector3 dir = count > 0
            ? sum / count - v.go.transform.position
            : Vector3.right * (v.combatant.side == CombatManager.Side.Player ? 1f : -1f);
        dir.z = 0f;
        return dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.right;
    }

    private IEnumerator LungeRoutine(CombatantVisual v, Vector3 dir, float distance)
    {
        float half = Mathf.Max(0.01f, lungeDuration * 0.5f);
        Vector3 peak = v.home + dir * distance;

        for (float t = 0f; t < half; t += Time.deltaTime)
        {
            v.go.transform.position = Vector3.Lerp(v.home, peak, t / half);
            yield return null;
        }
        for (float t = 0f; t < half; t += Time.deltaTime)
        {
            v.go.transform.position = Vector3.Lerp(peak, v.home, t / half);
            yield return null;
        }
        ResetVisual(v);
    }

    private IEnumerator FlashRoutine(CombatantVisual v, Color flash, bool shake)
    {
        float duration = Mathf.Max(0.01f, hitDuration);
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float k = t / duration;
            v.sprite.color = Color.Lerp(flash, RestColor(v), k);
            v.go.transform.position = shake
                ? v.home + (Vector3)(UnityEngine.Random.insideUnitCircle * shakeMagnitude * (1f - k))
                : v.home;
            yield return null;
        }
        ResetVisual(v);
    }

    private IEnumerator DefeatRoutine(CombatantVisual v)
    {
        Color from = v.sprite.color;
        float duration = Mathf.Max(0.01f, defeatFadeDuration);
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            v.sprite.color = Color.Lerp(from, defeatedColor, t / duration);
            yield return null;
        }
        ResetVisual(v);
    }

    #endregion

    #endregion

    #region Helpers

    /// <summary>Finds the registered object at or above the hit object (colliders can sit on children).</summary>
    private static bool Resolve<T>(GameObject hit, Dictionary<GameObject, T> map, out T result) where T : class
    {
        for (var t = hit != null ? hit.transform : null; t != null; t = t.parent)
            if (map.TryGetValue(t.gameObject, out result)) return true;

        result = null;
        return false;
    }

    private static bool Contains(IReadOnlyList<CombatManager.Combatant> list, CombatManager.Combatant c)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == c) return true;
        return false;
    }

    #endregion
}