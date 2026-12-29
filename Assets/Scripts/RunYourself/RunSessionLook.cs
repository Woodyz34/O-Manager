using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// A place from "Where did you start?" seen again in 3D (2026-12-29, Anders: from the leaderboard one is to be able to stand where
// somebody stood, look round and see how hard it was). From the leaderboard and the contests in the main menu (a session of its
// own, made for this and gone afterwards), and from the last page of a game (in the game's own session and world).
public partial class RunSession
{
    // What to look at
    public class LookPlace
    {
        public MapDefinition map;
        public CoursePoint start;
        public CoursePoint? pin;
        public CourseData course;       // its flags stand in the terrain and its lines are on the small map
        public float yaw;
        public Color color = CourseUI.Accent;
        public string title, under;
    }

    bool lookOnly;                  // this session is only for looking
    LookPlace look;
    Canvas lookCanvas;
    WorldLoading lookLoad;
    CompassStrip lookCompass;
    bool lookReady, lookTurning, lookBusy;
    int lookAsked;
    float lookZoom, lookZoomWanted;
    readonly List<Canvas> lookHid = new List<Canvas>();

    // The world can be shown now: no race is on
    public static bool CanLook => Active == null || Active.guessing && Active.guessEnded || Active.lookOnly || Active.atResults && Active.world != null;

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
        Active.LookEnd();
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
        // After a race: its own world is still there
        if (atResults)
        {
            guessWorldMap = mapDef;
            if (mainCam != null) mainCam.cullingMask = 0;
        }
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
                TvWorldData.Data data = await ReadGround(look.course != null ? look.course.forbidden : new List<ForbiddenArea>());
                if (data == null || LookGone(asked)) return;
                guessData = data;
                guessWorldMap = look.map;
                var flags = new List<CoursePoint>();
                if (look.course != null)
                {
                    flags = look.course.AllPoints();
                    flags.RemoveAt(0);
                    for (int i = 0; i < flags.Count; i++) flags[i] = PunchSides.FlagPoint(look.course, flags[i]);
                }
                world = RunWorld.Create(guessData, terrain, spot, flags, passable, look.course);
                world.transform.SetParent(transform, true);
            }
            if (look.course != null && terrain != null)
            {
                // (not in a wall or a fence that the control stands at)
                double e = spot.e, n = spot.n;
                FreeSpot(ref e, ref n);
                spot = new CoursePoint(e, n);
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
            player.controlsOn = false;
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
        Image tip = Chip("Tip", page, new Vector2(0.5f, 0f), new Vector2(0f, 28f), new Vector2(640f, 46f));
        TextMeshProUGUI how = CourseUI.Text("Text", tip.transform, "Hold a mouse button and move the mouse to look around. The wheel zooms", 20, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(how.rectTransform, 10, 10, 0, 0);
        how.enableWordWrapping = false;
        tip.rectTransform.sizeDelta = new Vector2(how.GetPreferredValues(how.text).x + 48f, 46f);
        Button back = CourseUI.Button("Back", page, "Back", CourseUI.ButtonKind.Primary, LookEnd, 28);
        CourseUI.Place((RectTransform)back.transform, Vector2.zero, Vector2.zero, new Vector2(28f, 28f), new Vector2(240f, 68f));
        // Where it was, and where the guess was
        GuessMapView small = GuessMapView.Create(page);
        small.Frame(new Vector2(1f, 0f), new Vector2(-28f, 28f), new Vector2(400f, 400f));
        Canvas.ForceUpdateCanvases();
        if (small.Show(look.map))
        {
            var places = new List<CoursePoint> { look.start };
            if (look.pin != null)
            {
                small.AddLine(look.start, look.pin.Value, new Color(0.05f, 0.07f, 0.06f, 0.95f));
                places.Add(look.pin.Value);
            }
            small.AddPin(look.start, CourseUI.Ink, true, null, 38f);
            if (look.pin != null) small.AddPin(look.pin.Value, look.color, false, null, 42f);
            small.Fit(places);
            small.interactive = true;
        }
        else small.gameObject.SetActive(false);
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
        // The mouse is free for the buttons; held down on the world it turns the head
        bool over = UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
        bool held = Input.GetMouseButton(0) || Input.GetMouseButton(1);
        if (!held || menuOpen) lookTurning = false;
        else if ((Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) && !over) lookTurning = true;
        Cursor.lockState = lookTurning ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !lookTurning;
        player.eyesHeld = !lookTurning;
        player.inputOff = menuOpen;
        if (!menuOpen && (!over || lookTurning) && Input.mouseScrollDelta.y != 0f)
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
        if (lookLoad != null) lookLoad.Close();
        if (loadingCard == lookLoad) loadingCard = null;    // (a build still going on says no more)
        lookLoad = null;
    }

    // Back to where one came from
    void LookEnd()
    {
        look = null;
        lookReady = lookTurning = false;
        LookCloseUI();
        foreach (Canvas c in lookHid) if (c != null) c.enabled = true;
        lookHid.Clear();
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        if (player != null) player.cam.enabled = false;
        if (atResults) ShowTwoDMap(true);
        // (in a game the session goes on; its world is kept for the next look)
        if (lookOnly) Destroy(gameObject);
    }
}
