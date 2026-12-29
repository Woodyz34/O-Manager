using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// A place from "Where did you start?" seen again in 3D (2026-12-29, Anders: from the leaderboard one is to be able to stand where
// somebody stood, look round and see how hard it was). From the leaderboard and the contests in the main menu (a session of its
// own, made for this and gone afterwards), and from the last page of a game (in the game's own session and world).
// It is as in the game itself (the same day, Anders): the mouse turns the head by itself, one runs with the keys whatever the
// level was, the left button opens the big map and B goes back to the start. Esc goes back to where one came from; with the map
// open the mouse is free, so the buttons can be clicked too.
public partial class RunSession
{
    // What to look at
    public class LookPlace
    {
        public MapDefinition map;
        public CoursePoint start;
        public CoursePoint? pin;
        public float yaw;
        public Color color = CourseUI.Accent;
        public string title, under;
    }

    bool lookOnly;                  // this session is only for looking
    LookPlace look;
    Canvas lookCanvas;
    WorldLoading lookLoad;
    CompassStrip lookCompass;
    bool lookReady, lookBusy, lookMapOpen;
    GuessMapView lookMap;
    GameObject lookBeside, lookCross;
    TextMeshProUGUI lookMapTip;
    float lookMapOpenedAt;
    Vector3 lookMapView;        // how the big map was last seen
    int lookAsked;
    float lookZoom, lookZoomWanted;
    readonly List<Canvas> lookHid = new List<Canvas>();

    // The world can be shown now: no race is on
    public static bool CanLook => Active == null || Active.guessing && Active.guessEnded || Active.lookOnly;

    public static void Look(LookPlace place)
    {
        if (!CanLook || place?.map == null) return;
        if (Active == null)
        {
            RunSession s = new GameObject("Look at a place").AddComponent<RunSession>();
            s.lookOnly = true;
            s.look = place;         // (begins in Start)
            return;
        }
        Active.LookBegin(place);
    }

    public static bool CloseLookOnEscape()
    {
        if (Active == null || Active.look == null) return false;
        if (Active.lookMapOpen) Active.LookOpenMap(false);
        else Active.LookEnd();
        return true;
    }

    void LookStart()
    {
        // The scene's own camera and the 2D runners are out of the way meanwhile (OnDestroy brings them back)
        HideTwoD();
        LookBegin(look);
    }

    void LookBegin(LookPlace place)
    {
        look = place;
        lookReady = false;
        LookCloseUI();
        // Everything else on the screen goes away, but for a short message in the corner
        foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!c.enabled || !c.isRootCanvas || c.renderMode == RenderMode.WorldSpace || c.name == "Toast") continue;
            c.enabled = false;
            lookHid.Add(c);
        }
        lookLoad = WorldLoading.Show(transform, place.title, place.map.displayName + "  ·  Reading the map");
        LookLoad(++lookAsked);
    }

    async void LookLoad(int asked)
    {
        try { await LookBuild(asked); }
        catch (Exception e)
        {
            Debug.LogException(e);
            if (this != null && asked == lookAsked) LookFailed("This place could not be shown in 3D.");
        }
    }

    bool LookGone(int asked) => this == null || look == null || asked != lookAsked;

    async Task LookBuild(int asked)
    {
        // Only one build at a time (one that was closed while it loaded is let out first)
        while (lookBusy)
        {
            await Task.Yield();
            if (LookGone(asked)) return;
        }
        lookBusy = true;
        try
        {
            CoursePoint spot = look.start;
            float yaw = look.yaw;
            loadingCard = lookLoad;
            if (guessWorldMap != look.map || world == null)
            {
                DropGuessWorld();
                mapDef = look.map;
                await Task.Yield();
                await Task.Yield();
                if (LookGone(asked)) return;
                TvWorldData.Data data = await ReadGround(new List<ForbiddenArea>());
                if (data == null || LookGone(asked)) return;
                guessData = data;
                guessWorldMap = look.map;
                world = RunWorld.Create(guessData, terrain, spot, new List<CoursePoint>(), passable, null);
                world.transform.SetParent(transform, true);
            }
            world.gameObject.SetActive(true);
            world.Loading = true;
            if (player != null) player.Place(spot.e, spot.n, yaw);
            world.SetPlayer(spot.e, spot.n);
            float waited = 0f;
            while (waited < 30f)
            {
                float share = world.Ready(spot.e, spot.n, Mathf.Min(world.ViewDistance, 120f), true);
                lookLoad.Set(LoadingText(mapDef.IsSprint ? "Building the town" : "Building the forest"), 0.1f + 0.9f * share);
                if (share >= 1f && waited > 0.3f) break;
                await Task.Yield();
                if (LookGone(asked)) return;
                waited += Time.unscaledDeltaTime;
            }
            await WarmUp(spot.e, spot.n);
            if (LookGone(asked)) return;
            world.Loading = false;
            if (player == null)
            {
                if (sounds == null) sounds = RunSounds.Create(transform, RunSettings.Woman, UnityEngine.Random.Range(0, int.MaxValue));
                player = RunPlayer.Create(world, terrain, sounds, spot.e, spot.n, yaw, UnityEngine.Random.Range(0, int.MaxValue));
                RunSmooth.Create(player.cam, world);
                player.transform.SetParent(transform, true);
                EnsureListener();
            }
            if (guessAmbience == null && guessData != null) guessAmbience = RunAmbience.Create(transform, world, guessData.layer, guessData.heights, guessData.town != null);
            player.controlsOn = true;
            player.cam.enabled = true;
            world.viewCamera = player.cam;
            player.Place(spot.e, spot.n, yaw);
            for (int i = 0; i < 3; i++)
            {
                await Task.Yield();
                if (LookGone(asked)) return;
            }
            lookZoom = lookZoomWanted = 1f;
            LookBuildUI();
            lookLoad.Close();
            lookLoad = null;
            lookReady = true;
        }
        finally
        {
            lookBusy = false;
            loadingCard = null;
        }
    }

    void LookBuildUI()
    {
        lookCanvas = new GameObject("Look at a place", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
        lookCanvas.transform.SetParent(transform, false);
        lookCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        lookCanvas.sortingOrder = 60;
        ScreenSettings.Fit(lookCanvas.GetComponent<CanvasScaler>());
        Transform page = lookCanvas.transform;
        Image title = Chip("Place", page, new Vector2(0f, 1f), new Vector2(28f, -20f), new Vector2(500f, 88f));
        TextMeshProUGUI text = CourseUI.Text("Title", title.transform, look.title, 26, Color.white, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(text.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -10f), new Vector2(456f, 36f));
        TextMeshProUGUI under = CourseUI.Text("Under", title.transform, look.under, 21, GuessInk, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(under.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -46f), new Vector2(456f, 32f));
        foreach (TextMeshProUGUI t in new[] { text, under })
        {
            t.richText = false;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
        }
        lookCompass = CompassStrip.Create(page);
        // Beside the big map: a click there closes it
        Image beside = CourseUI.Panel("Beside the map", page, new Color(0f, 0f, 0f, 0.001f), false);
        CourseUI.Stretch(beside.rectTransform);
        Button close = beside.gameObject.AddComponent<Button>();
        close.transition = Selectable.Transition.None;
        close.onClick.AddListener(() => { if (Time.unscaledTime > lookMapOpenedAt + 0.25f) LookOpenMap(false); });
        lookBeside = beside.gameObject;
        beside.transform.SetAsFirstSibling();

        // The ways out: both by key (the mouse turns the head), and by a click with the map open
        Button back = CourseUI.Button("Back", page, "Go back  <color=#FFFFFFC0>Esc</color>", CourseUI.ButtonKind.Primary, LookEnd, 26);
        CourseUI.Place((RectTransform)back.transform, Vector2.zero, Vector2.zero, new Vector2(28f, 28f), new Vector2(300f, 64f));
        Button home = CourseUI.Button("Back to start", page, "Back to start  <color=#5B7563>" + KeyBinds.Name(KeyBinds.Get(KeyBinds.Act.GuessBack, 0)) + "</color>", CourseUI.ButtonKind.Light, LookHome, 26);
        home.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.94f);
        CourseUI.Place((RectTransform)home.transform, Vector2.zero, Vector2.zero, new Vector2(28f, 104f), new Vector2(300f, 64f));

        // Where it was, and where the guess was
        lookMap = GuessMapView.Create(page);
        Button cross = CourseUI.Button("Close the map", lookMap.transform, "X", CourseUI.ButtonKind.Light, () => LookOpenMap(false), 24);
        cross.GetComponent<Image>().color = Color.white;
        CourseUI.Place((RectTransform)cross.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(22f, -22f), new Vector2(52f, 52f));
        lookCross = cross.gameObject;
        Image tip = Chip("Tip", lookMap.transform, new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(290f, 38f));
        lookMapTip = CourseUI.Text("Text", tip.transform, "", 19, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(lookMapTip.rectTransform, 10, 10, 0, 0);
        lookMapTip.enableWordWrapping = false;
        string key = KeyBinds.Name(KeyBinds.Get(KeyBinds.Act.GuessMap, 0));
        lookMapTip.text = key == "Left mouse" ? "Left click: open the map" : key + ": open the map";
        lookMapView = Vector3.zero;
        lookMap.Frame(new Vector2(1f, 0f), new Vector2(-28f, 28f), new Vector2(360f, 400f));
        Canvas.ForceUpdateCanvases();
        if (lookMap.Show(look.map))
        {
            if (look.pin != null) lookMap.AddLine(look.start, look.pin.Value, new Color(0.05f, 0.07f, 0.06f, 0.95f));
            lookMap.AddPin(look.start, CourseUI.Ink, true, null, 38f);
            if (look.pin != null) lookMap.AddPin(look.pin.Value, look.color, false, null, 42f);
            LookOpenMap(false);
        }
        else
        {
            lookMap.gameObject.SetActive(false);
            lookBeside.SetActive(false);
        }
    }

    void LookOpenMap(bool open)
    {
        if (lookMap == null || open && !lookMap.gameObject.activeSelf) return;
        // Zoomed in on a place: it is still there when the map is opened again
        if (!open && lookMapOpen) lookMapView = lookMap.View;
        lookMapOpen = open;
        lookMapOpenedAt = Time.unscaledTime;
        lookMap.interactive = open;
        lookBeside.SetActive(open);
        lookCross.SetActive(open);
        lookMapTip.transform.parent.gameObject.SetActive(!open);
        lookMap.Frame(new Vector2(1f, 0f), new Vector2(-28f, open ? 24f : 28f), open ? new Vector2(1216f, 902f) : new Vector2(360f, 400f));
        if (open && lookMapView.z > 0f)
        {
            lookMap.View = lookMapView;
            return;
        }
        var places = new List<CoursePoint> { look.start };
        if (look.pin != null) places.Add(look.pin.Value);
        lookMap.Fit(places);
    }

    // Back to where the round began. Far off, the world there may have to be built again: a moment behind a sheet
    async void LookHome()
    {
        if (!lookReady || player == null || world == null) return;
        int asked = lookAsked;
        CoursePoint spot = look.start;
        float yaw = look.yaw;
        bool far = Apart(spot, new CoursePoint(player.e, player.n)) > 40.0;
        LookOpenMap(false);
        lookZoomWanted = 1f;
        player.Place(spot.e, spot.n, yaw);
        if (!far) return;
        lookReady = false;
        WorldLoading sheet = WorldLoading.Show(transform, "Back to the start", LoadingText("Going back"));
        lookLoad = sheet;
        for (float waited = 0f; waited < 8f; waited += Time.unscaledDeltaTime)
        {
            await Task.Yield();
            if (LookGone(asked) || world == null) return;      // (the sheet is gone with the rest: LookCloseUI)
            float share = world.Ready(spot.e, spot.n, 70f);
            sheet.Set(LoadingText("Going back"), share);
            if (waited > 0.15f && share >= 1f) break;
        }
        if (player != null) player.Place(spot.e, spot.n, yaw);
        sheet.Close();
        if (lookLoad == sheet) lookLoad = null;
        lookReady = true;
    }

    // Every frame while a place is looked at
    void LookTick()
    {
        if (!lookReady || player == null) return;
        if (Time.unscaledTime >= nextMenuCheck)
        {
            nextMenuCheck = Time.unscaledTime + 0.15f;
            menuOpen = MenuOpen();
        }
        if (!menuOpen)
        {
            if (!lookMapOpen && KeyBinds.Down(KeyBinds.Act.GuessMap)) LookOpenMap(true);
            else if (lookMapOpen && KeyBinds.Down(KeyBinds.Act.GuessMap) && !Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1)) LookOpenMap(false);
            if (KeyBinds.Down(KeyBinds.Act.GuessBack)) LookHome();
            if (!lookReady || player == null) return;
        }
        bool looking = !lookMapOpen && !menuOpen;
        Cursor.lockState = looking ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !looking;
        player.eyesHeld = false;
        player.controlsOn = true;
        player.inputOff = menuOpen;
        if (looking && Input.mouseScrollDelta.y != 0f)
            lookZoomWanted = Mathf.Clamp(lookZoomWanted * Mathf.Pow(1.2f, Mathf.Clamp(Input.mouseScrollDelta.y, -3f, 3f)), 1f, GuessMostZoom);
        lookZoom = Mathf.Lerp(lookZoom, lookZoomWanted, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 14f));
        player.cam.fieldOfView = 2f * Mathf.Atan(Mathf.Tan(GuessFov * 0.5f * Mathf.Deg2Rad) / lookZoom) * Mathf.Rad2Deg;
        player.lookScale = 1f / lookZoom;
        player.Tick(Time.deltaTime);
        lookCompass.Set(player.yaw);
    }

    void LookFailed(string message)
    {
        UIToast.Show(message);
        LookEnd();
    }

    void LookCloseUI()
    {
        if (lookCanvas != null) Destroy(lookCanvas.gameObject);
        lookCanvas = null;
        lookMap = null;
        lookMapOpen = false;
        if (lookLoad != null) lookLoad.Close();
        if (loadingCard == lookLoad) loadingCard = null;    // (a build still going on says no more)
        lookLoad = null;
    }

    // Back to where one came from
    void LookEnd()
    {
        look = null;
        lookReady = false;
        LookCloseUI();
        foreach (Canvas c in lookHid) if (c != null) c.enabled = true;
        lookHid.Clear();
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        if (player != null) player.cam.enabled = false;
        // (in a game the session goes on; its world is kept for the next look)
        if (lookOnly) Destroy(gameObject);
    }
}
