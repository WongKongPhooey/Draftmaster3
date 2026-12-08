using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;

// The title screen's hero art, in two beats. First the field goes past at racing speed, down the empty half
// of the screen and out of the bottom of it, on a clock that has not started slowing down. Then four cars
// come down from above the top edge and time eases to a dead stop, so the moment stays there: two of them
// racing in company and never touching, the other two a T-bone — one already sideways and sliding, the other
// arriving square into its door exactly as the clock drops into slow motion.
//
// The first beat is there to be the speed of the second one. Opening straight on the slam gives the eye
// nothing to measure it against, and half a second of blur followed by a second and a half of crawl reads as
// a slow animation rather than as time being stopped.
//
// The hit is scripted rather than solved. It used to be four cars thrown at the same spot with
// TitleCrash.Settle pushing the overlaps apart every frame, which is a physics solver running at speed on
// four bodies and looked like one — jitter, and sparks on frames where nothing had really happened. Now the
// choreography guarantees the only two cars that ever come near each other are the crash pair, and the one
// impact fires on a time rather than on an overlap. Settle still runs underneath, holding the two of them
// apart while the hero keeps driving in, which is what makes the shunt visible.
//
// The shot exists to show the bodywork model off. It is staged as a T-bone because that is the case a
// crater model cannot fake: one contact, and the two panels either side of it have to deform completely
// differently — a narrow nose gouging deep into a flank, and that flank's long flat side creasing the nose
// right across. And it is crushed in over the whole slow-motion beat rather than stamped on in a frame, so
// what the screen shows is metal giving way rather than a dent that was suddenly there.
//
// This is the runtime half of TitleCrash — that holds the choreography (who goes where, when, and how the
// clock decelerates), this builds the cars out of it and paints them. Nothing here is authored in the
// scene except the component itself: the cars are real VehicleDamage bodywork built from carset liveries,
// so the dents are the game's own damage model rather than a drawing of one.
//
// Sorting: everything this makes sits below 0, which is the title canvas's order, so the scrim, the
// wordmark and the menu always draw over the crash however far the cars slide.
//
// Time: driven entirely off Time.unscaledDeltaTime and a local clock (TitleCrash.Tempo) — the cars slam in
// over half a second while time brakes to a crawl, creep for another half second, then stop. Time.timeScale
// is deliberately never touched — it survives a scene load, and a title screen that freezes the race you
// load out of it would be a very quiet bug.
[DisallowMultipleComponent]
public class TitleCrashScene : MonoBehaviour
{
    [Header("Cast")]
    [Tooltip("Carset the liveries come from, e.g. cup26 -> Resources/cup26liveryN.")]
    public string carsetPrefix = "cup26";
    [Tooltip("Numbers tried, in order, to dress the cars the player isn't driving. The first ones that " +
             "resolve to a livery sprite get used.")]
    public int[] fillerCarNumbers = { 24, 11, 5, 22, 9, 19, 12, 48, 3, 2, 20, 1 };
    [Tooltip("Number the hero car wears when there's no career save to read one from.")]
    public int fallbackHeroNumber = PlayerDriver.DefaultCarNumber;
    [Tooltip("Seed for the whole staging — who is in the accident, where it happens, how hard, and which " +
             "cars are wearing which paint. Left at 0 a fresh one is drawn every time the title screen " +
             "opens; set it to anything else to pin one shot and get it back every time.")]
    public int seed = 0;

    [Header("Timing")]
    [Tooltip("Beat zero, in seconds: the field streaming past at racing speed, before the accident arrives " +
             "and before anything has slowed down. Zero skips it and opens on the crash.")]
    public float leadInSeconds = 1.6f;
    [Tooltip("Seconds of empty track before anything comes into shot, so the logo has started arriving first. " +
             "The pack is hung off the end of the lead-in, so a bigger pack already starts earlier in it; this " +
             "is on top of that.")]
    public float startDelaySeconds = 0.9f;
    [Tooltip("Extra seconds held back on top of the follow the composer solves. The accident normally drops " +
             "in right on the pack's tail, as close behind it as it can get without touching it; this only " +
             "ever opens that gap up. 0 = as tight as it goes.")]
    public float extraFollowSeconds = 0f;
    [Tooltip("Beat one, in seconds: the cars are thrown into shot and time brakes hard, from far too fast " +
             "to follow down to a crawl. Nearly the whole sequence happens in here.")]
    public float slamSeconds = TitleCrash.Tempo.Default.slamSeconds;
    [Tooltip("Beat two, in seconds: what's left of the sequence played out in super slow motion, then " +
             "everything stops.")]
    public float crawlSeconds = TitleCrash.Tempo.Default.crawlSeconds;
    [Tooltip("How much of the sequence is saved for the crawl. Small on purpose — the slam is meant to do " +
             "almost all of it, or the slow beat isn't slow.")]
    [Range(0.01f, 0.4f)] public float crawlShare = TitleCrash.Tempo.Default.crawlShare;
    [Tooltip("How sharply the slam sheds speed. 0 is a flat-out entry with no brake at all; higher throws " +
             "the cars in and starts stopping time immediately.")]
    [Range(0f, 6f)] public float slamDecay = TitleCrash.Tempo.Default.slamDecay;

    // The clock the whole screen runs on, assembled from the fields above so the inspector is the only place
    // it's tuned.
    TitleCrash.Tempo Tempo => new TitleCrash.Tempo
    {
        slamSeconds = slamSeconds,
        crawlSeconds = crawlSeconds,
        crawlShare = crawlShare,
        slamDecay = slamDecay,
    };

    [Header("Bodywork")]
    [Tooltip("Deformable mesh resolution across the car. Higher = smoother crumple, at this size it's cheap.")]
    public int gridX = 18;
    public int gridY = 12;
    public float dentRadius = 0.9f;
    public float maxDent = 1.4f;
    [Tooltip("How much the metal beside a fold comes with it. 0 leaves a clean stamp of the striker with a " +
             "sheared edge; higher buckles the surrounding panel.")]
    [Range(0f, 1f)] public float crumpleSpread = 0.35f;
    [Tooltip("Smoothing passes per press. The crush presses every frame, so keep this low or the fold " +
             "rounds off into a dish over the half-second it takes.")]
    [Range(0, 4)] public int crumplePasses = 1;

    [Header("Particles")]
    public Color sparkColorA = new Color(1f, 0.95f, 0.65f);
    public Color sparkColorB = new Color(1f, 0.55f, 0.12f);
    public Color smokeColorA = new Color(0.42f, 0.44f, 0.48f, 0.55f);
    public Color smokeColorB = new Color(0.12f, 0.13f, 0.16f, 0.5f);
    [Tooltip("Sparks thrown by the hardest contact. Softer ones scale down from here.")]
    public int sparksPerImpact = 44;
    [Tooltip("Smoke puffs coughed out by the hardest contact.")]
    public int smokePerImpact = 9;
    [Tooltip("Puffs the burning pile gives off across the rest of the sequence.")]
    public int plumePuffs = 26;

    [Header("Render")]
    [Tooltip("Draw order of the rear-most car. Everything here has to stay below the title canvas (0) or " +
             "the crash covers the wordmark.")]
    public int baseSortingOrder = -24;
    [Tooltip("Z the tableau sits at. Behind the canvas plane, in front of the camera's clear colour.")]
    public float depthZ = 0f;

    [Header("Camera shake")]
    [Tooltip("How far (reference px) the camera is thrown about as the pack goes past, at its peak. The title " +
             "UI does not move with it: only the track, the cars and everything else in the world shakes.")]
    public float packShakePx = 3.5f;
    [Tooltip("How fast the shake jitters (Hz).")]
    public float packShakeHz = 26f;

    [Header("Engines")]
    [Tooltip("Loudness of each car going past, at its peak as it crosses the middle of the frame.")]
    [Range(0f, 1f)] public float flybyVolume = 0.7f;
    [Tooltip("The old broadcast 'crank it up' fly-by: each car screams in high and drops away low as it passes. " +
             "Pitch on the way in, and on the way out.")]
    public float flybyPitchApproach = 1.5f;
    public float flybyPitchAway = 0.6f;
    [Tooltip("How sharply the pitch drops as a car crosses the middle, in reference px either side. Smaller = a " +
             "harder, more sudden 'neeee-owww'.")]
    public float flybySweepPx = 45f;
    [Tooltip("How far each car pans across the stereo field with its position, 0..1.")]
    [Range(0f, 1f)] public float flybyPan = 0.6f;
    [Tooltip("Loudness of the accident's cars while they are in shot. Their pitch falls with the clock, so the " +
             "slow motion is heard as well as seen, and they go silent as time stops.")]
    [Range(0f, 1f)] public float crashEngineVolume = 0.6f;
    [Tooltip("A faint crowd under everything, so the engines and the crunch are not in a vacuum.")]
    [Range(0f, 1f)] public float crowdVolume = 0.18f;
    [Tooltip("Seconds the crowd takes to fade up when the title opens.")]
    public float crowdFadeSeconds = 1.5f;
    [Tooltip("Low-pass cutoff (Hz) on the crowd once time has stopped: the mids and treble roll away and what is " +
             "left is a dull roar, as if heard through the moment. Follows the slowing clock down from fully open.")]
    public float crowdStoppedCutoffHz = 320f;
    [Tooltip("Low-pass cutoff (Hz) on the crowd at full speed — high enough to be no filter at all.")]
    public float crowdOpenCutoffHz = 22000f;
    [Tooltip("How fast (octaves per second) the crowd's cutoff may move, so the roll-off sweeps rather than steps.")]
    public float crowdCutoffOctavesPerSecond = 6f;

    [Header("Wiring")]
    [Tooltip("Canvas the reference layout is measured against. Left empty, the title menu's own canvas is used.")]
    public Canvas layoutCanvas;

    class Car
    {
        public Transform t;
        public VehicleDamage damage;
        public TitleCrash.CarPlan plan;
    }

    // Indexed by plan, with a hole where a livery failed to load, so an impact always dents the car the
    // choreography named rather than whichever one happened to fill that slot.
    Car[] _cars = System.Array.Empty<Car>();

    // A car that is only passing through, before any of the above. Same body as everything else in the shot
    // — same size, same material, same draw path — but it is never posed against choreography time, never
    // settled against another body and never dented: it crosses the frame, leaves, and switches itself off.
    class Pass
    {
        public GameObject go;
        public Transform t;
        public TitleCrash.PassPlan plan;
        public AudioSource engine;   // every car its own voice, so passes overlap the way a field does
        public float basePitch = 1f;
        public float lastY = float.NaN;
        public float travel;         // +1 / -1: which way down the frame it is going
    }
    Pass[] _traffic = System.Array.Empty<Pass>();

    // One of these per impact, because a shot can have two or three of them going off at different points
    // along the same car. Everything an impact throws off hangs on its own `at` transform, which is moved to
    // wherever those two cars are meeting on the frame it is moved; the particle systems simulate in ITS
    // space rather than the world's, so the whole shower — the sparks already in the air as well as the ones
    // still to come — travels with the crash instead of being left behind by it as the pile slides on.
    class Flash
    {
        public Transform at;
        public ParticleSystem sparks;
        public ParticleSystem smoke;
    }
    Flash[] _flashes = System.Array.Empty<Flash>();

    // The most of the sequence any single frame is allowed to spend. A twentieth of a second, so anything
    // running at a sane rate is unaffected and only a hitch gets clipped.
    const float MaxFrameSeconds = 0.05f;

    RectTransform _canvasRt;
    Camera _camera;
    float _unit;                 // world units per reference pixel
    float _zoom = 1f;            // TitleCameraZoom's factor when the layout was resolved
    float _panPx;                // TitleCameraZoom's pan when the layout was resolved
    float _panYPx;               // ...and its pan down the screen
    bool _built;
    int _tries;

    float _elapsed;              // wall clock since the first car was due, seconds
    float _u;                    // choreography time, 0..1
    float _plumeCarry;           // fractional puff owed to the plume, carried between frames
    float _plumeSpent;           // puffs the plume has issued so far

    // Working state. Poses are rebuilt from the choreography every frame and settled against each other, so
    // these are buffers rather than memory: the tableau stays a pure function of the clock.
    Shot _shot;
    int _seed;
    TitleCrash.CarPlan[] _plans = System.Array.Empty<TitleCrash.CarPlan>();
    TitleCrash.CarPose[] _poses = System.Array.Empty<TitleCrash.CarPose>();
    readonly List<TitleCrash.Contact> _contacts = new List<TitleCrash.Contact>();

    // The scripted hit, and whether it has gone off yet. One flag per impact is all the memory the shot
    // needs now that a bang is keyed to a moment rather than to two boxes still being inside each other.
    TitleCrash.ImpactPlan[] _impacts = System.Array.Empty<TitleCrash.ImpactPlan>();
    bool[] _impactsFired = System.Array.Empty<bool>();
    // How deep each fold has been pressed so far, 0..1 of its authored severity. The crush only ever
    // deepens, so a frame that has not moved the ramp on has nothing to do.
    float[] _impactCrush = System.Array.Empty<float>();

    // The pack's rumble, 0..1 (strongest with a car crossing the middle of the frame), and the shake currently
    // on the camera. The canvas rides on the camera (ScreenSpace-Camera), so every car placed off it would ride
    // the shake too and cancel it out; PxToWorld takes the applied shake back off so the world holds still and
    // only the view moves.
    float _rumble;
    Camera _shakeCam;
    Vector3 _shakeBase;
    Vector3 _shakeApplied;
    float _shakeClock;

    // The engines: one voice for the field going past, one for the accident's cars (Resources/Audio/TitleFlyby).
    const string EngineClip = "Audio/TitleFlyby";
    const string CrowdClip = "Audio/TitleCrowd";
    AudioSource _crashEngine, _crowd;
    AudioLowPassFilter _crowdFilter;

    float _plumeFrom = -1f;      // choreography time of the first contact; < 0 until something is hit
    int _plumeNext;              // which impact the next puff rises from

    void Update()
    {
        if (!_built)
        {
            if (!TryBuild()) return;
            _built = true;
        }

        // A frame's worth of clock, with the loading hitch taken out of it.
        //
        // The title scene finishes standing itself up on the frame this builds on — managers, the database,
        // the carset, the canvas — so the delta that arrives on the next one is a whole second of setup on a
        // cold boot rather than a frame. Spent straight into the clock, as it used to be, that second came
        // out of the sequence: the field going past was over before it drew once, and on a bad boot the slam
        // was too. Capped, a stuttering machine takes longer in wall time and still sees the whole thing,
        // which for a title flourish is the trade to make.
        _elapsed += Mathf.Min(Time.unscaledDeltaTime, MaxFrameSeconds);

        var tempo = Tempo;
        _u = tempo.Clock(_elapsed);

        PoseTraffic();
        PoseCars();
        TrackContact();
        Collide();
        Smoulder();
        DriveEngines(tempo);

        // The particle systems run on the same decelerating clock, so the sparks hang in the air mid-streak
        // instead of burning out while the cars stand still. Rate is in choreography per second, where 1 is
        // the pace the bursts below are authored at — so the crawl runs them at a few percent of normal.
        float rate = tempo.Rate(_elapsed);
        for (int i = 0; i < _flashes.Length; i++)
        {
            SetSimulationSpeed(_flashes[i].sparks, rate);
            SetSimulationSpeed(_flashes[i].smoke, rate);
        }
    }

    // ------------------------------------------------------------------ build

    bool TryBuild()
    {
        // A title screen opened straight out of the editor can be a frame or two ahead of the canvas's first
        // layout pass, and a canvas with no rect yet would scale every car to nothing.
        if (!ResolveLayout())
        {
            if (++_tries < 120) return false;
            Debug.LogWarning("TitleCrashScene: no canvas or camera to measure the layout against.", this);
            enabled = false;
            return false;
        }

        // A different accident every time the screen opens, unless a seed has been pinned in the inspector.
        // Everything downstream — who is in it, where, how hard, and which paint is on which car — is a
        // function of this one number, so a shot somebody liked can always be got back.
        _seed = seed != 0 ? seed : Random.Range(1, int.MaxValue);
        _shot = TitleCrashComposer.Compose(_seed, leadInSeconds);

        var plans = _shot.cars;
        _plans = plans;
        _poses = new TitleCrash.CarPose[plans.Length];
        _impacts = _shot.impacts;
        _impactsFired = new bool[_impacts.Length];
        _impactCrush = new float[_impacts.Length];

        var traffic = _shot.traffic ?? System.Array.Empty<TitleCrash.PassPlan>();

        // One cast for the whole screen, dealt in one go: the pile first, then the field that went past
        // before it, so no number turns up twice across the two beats.
        var liveries = PickLiveries(plans.Length + traffic.Length, _seed);

        _cars = new Car[plans.Length];
        int built = 0;
        for (int i = 0; i < plans.Length; i++)
        {
            var sprite = liveries[i];
            if (sprite == null) continue;

            _cars[i] = BuildCar(i, plans[i], sprite);
            built++;
        }

        // Behind the pile in the draw order, because a car still leaving the bottom of the frame as the
        // accident arrives should pass under it rather than over it.
        _traffic = new Pass[traffic.Length];
        for (int i = 0; i < traffic.Length; i++)
        {
            var sprite = liveries[plans.Length + i];
            if (sprite == null) continue;

            var body = BuildBody($"PassCar_{i}_{sprite.name}", sprite, baseSortingOrder - 2 - traffic[i].depth * 2);
            body.t.gameObject.SetActive(false);
            _traffic[i] = new Pass { go = body.t.gameObject, t = body.t, plan = traffic[i] };
        }

        if (built == 0)
        {
            Debug.LogWarning($"TitleCrashScene: no '{carsetPrefix}' liveries in Resources — no crash to show.", this);
            enabled = false;
            return false;
        }

        _flashes = new Flash[_impacts.Length];
        for (int i = 0; i < _flashes.Length; i++)
        {
            var at = new GameObject($"Contact_{i}").transform;
            at.SetParent(transform, false);
            _flashes[i] = new Flash { at = at, sparks = BuildSparks(at, i), smoke = BuildSmoke(at, i) };
        }

        // Pose once before the first frame is drawn, or every car flashes at the origin for a frame. The
        // clock starts far enough back to cover the whole lead-in AND the gap after it: the crash's own
        // zero is still the moment its first car is due, so nothing in the choreography has to know the
        // beat in front of it exists.
        _elapsed = -(Follow + Mathf.Max(0f, leadInSeconds) + Mathf.Max(0f, startDelaySeconds));
        PoseTraffic();
        PoseCars();

        var engine = Resources.Load<AudioClip>(EngineClip);
        var rng = new System.Random(_seed);
        foreach (var pass in _traffic)
        {
            if (pass == null) continue;
            pass.engine = TitleAudio.Loop(gameObject, engine);
            if (pass.engine == null) continue;
            // Not all the same engine at the same point in the loop, or ten cars sound like one car, louder.
            pass.basePitch = 0.92f + (float)rng.NextDouble() * 0.16f;
            if (engine != null) pass.engine.timeSamples = rng.Next(0, Mathf.Max(1, engine.samples));
        }
        _crashEngine = TitleAudio.Loop(gameObject, engine);
        // On its own object: a filter acts on every source on its GameObject, and the engines must stay bright.
        var crowdHost = new GameObject("TitleCrowd");
        crowdHost.transform.SetParent(transform, false);
        _crowd = TitleAudio.Loop(crowdHost, Resources.Load<AudioClip>(CrowdClip));
        if (_crowd != null)
        {
            _crowdFilter = crowdHost.AddComponent<AudioLowPassFilter>();
            _crowdFilter.cutoffFrequency = crowdOpenCutoffHz;
        }
        TitleAudio.EnsureListener();
        return true;
    }

    bool ResolveLayout()
    {
        if (layoutCanvas == null)
        {
            var menu = FindFirstObjectByType<TitleScreenUI>();
            if (menu != null) layoutCanvas = menu.GetComponent<Canvas>();
        }

        if (layoutCanvas != null)
        {
            var rt = layoutCanvas.transform as RectTransform;
            if (rt != null && rt.rect.height > 1f)
            {
                // Off the height, like the canvas scaler: off the width, a portrait screen shrank every car.
                // A zoomed-out camera (TitleCameraZoom) grows the canvas in the world; divided back out, the
                // cars stay their size and the camera sees more around them.
                _zoom = TitleCameraZoom.Factor(layoutCanvas.rootCanvas.worldCamera);
                _panPx = TitleCameraZoom.PanPx(layoutCanvas.rootCanvas.worldCamera);
                _panYPx = TitleCameraZoom.PanYPx(layoutCanvas.rootCanvas.worldCamera);
                float unit = (rt.rect.height / (TitleCrash.CanvasHeight * _zoom)) * rt.lossyScale.y;
                if (unit > 0f) { _canvasRt = rt; _unit = unit; return true; }
            }

            // The canvas is there but hasn't laid out yet. Wait for it rather than framing off the camera,
            // which would put the tableau on screen without lining it up with the copy column.
            if (_tries < 10) return false;
        }

        // No canvas at all: fall back to framing the orthographic camera directly, which gets the tableau on
        // screen even in a scene that has no Iron Oval layout in it.
        _canvasRt = null;
        _camera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
        if (_camera == null || !_camera.orthographic) return false;
        _zoom = TitleCameraZoom.Factor(_camera);
        _panPx = TitleCameraZoom.PanPx(_camera);
        _panYPx = TitleCameraZoom.PanYPx(_camera);
        _unit =(_camera.orthographicSize * 2f) / (TitleCrash.CanvasHeight * _zoom);
        return _unit > 0f;
    }

    // Reference-canvas pixel (origin bottom-left) -> world point on the tableau's plane. One scale both ways,
    // set by the height, and the reference frame hung off the RIGHT edge: the crash lives right of the copy
    // column, so a narrower screen loses column off the left rather than squashing the cars into each other.
    // At 16:9 this is exactly the reference frame. Zoomed out, the frame is centred top to bottom.
    Vector3 PxToWorld(Vector2 px)
    {
        float midY = TitleCrash.CanvasHeight * 0.5f;
        if (_canvasRt != null)
        {
            var r = _canvasRt.rect;
            float perPx = r.height / (TitleCrash.CanvasHeight * _zoom);
            var local = new Vector3(r.xMax - (TitleCrash.CanvasWidth - px.x + _panPx) * perPx,
                                    r.center.y + (px.y - midY - _panYPx) * perPx, 0f);
            var world = _canvasRt.TransformPoint(local) - _shakeApplied;
            return new Vector3(world.x, world.y, depthZ);
        }

        var centre = _camera != null ? _camera.transform.position - _shakeApplied : Vector3.zero;
        float halfW = _camera != null ? _camera.orthographicSize * _camera.aspect : TitleCrash.CanvasWidth * _unit * 0.5f;
        float halfH = _camera != null ? _camera.orthographicSize : TitleCrash.CanvasHeight * _unit * 0.5f;
        float perPxW = halfH * 2f / (TitleCrash.CanvasHeight * _zoom);
        return new Vector3(centre.x + halfW - (TitleCrash.CanvasWidth - px.x + _panPx) * perPxW,
                           centre.y + (px.y - midY - _panYPx) * perPxW, depthZ);
    }

    // The paint. The hero wears the player's number once there's a career behind it — same number the
    // garage and the timing tower resolve a driver from — and the rest of the field is dealt off a SHUFFLE
    // of everything else the carset has, so the cars in the shot are different every time rather than the
    // same four numbers in the same order. Shuffled off the shot's seed, so a pinned seed is a pinned cast.
    Sprite[] PickLiveries(int count, int seed)
    {
        var chosen = new Sprite[count];
        int heroIndex = Mathf.Clamp(_shot.heroIndex, 0, count - 1);
        int heroNumber = HeroCarNumber();

        var hero = Livery(heroNumber);
        if (hero == null) { heroNumber = fallbackHeroNumber; hero = Livery(heroNumber); }
        chosen[heroIndex] = hero;

        var pool = LiveryPool(heroNumber);
        var rng = new System.Random(seed);
        for (int i = pool.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }

        int at = 0;
        for (int i = 0; i < count; i++)
        {
            if (chosen[i] != null) continue;
            if (at < pool.Count) chosen[i] = pool[at++];
        }

        // Nothing resolved for the hero slot either: let it borrow one rather than leave a hole in the
        // middle of the shot.
        if (chosen[heroIndex] == null)
            for (int i = 0; i < count; i++)
                if (chosen[i] != null) { chosen[heroIndex] = chosen[i]; break; }

        return chosen;
    }

    // Every livery the carset actually has, minus the one the hero is wearing so no number turns up twice.
    // `fillerCarNumbers` is tried first and in order, then the carset is swept for anything else — a carset
    // with thirty cars in it should be able to put thirty different cars on the title screen.
    List<Sprite> LiveryPool(int heroNumber)
    {
        var pool = new List<Sprite>();
        var seen = new HashSet<int>();

        void Take(int number)
        {
            if (number == heroNumber || !seen.Add(number)) return;
            var sprite = Livery(number);
            if (sprite != null) pool.Add(sprite);
        }

        if (fillerCarNumbers != null) foreach (int number in fillerCarNumbers) Take(number);
        for (int number = 0; number <= 99; number++) Take(number);
        return pool;
    }

    Sprite Livery(int number)
    {
        if (number < 0 || string.IsNullOrEmpty(carsetPrefix)) return null;
        return Resources.Load<Sprite>($"{carsetPrefix}livery{number}");
    }

    // Has the player got a team yet? A career is a saved number or a saved name — either one means there is
    // a car of theirs to put in the shot, and PlayerDriver already knows how to turn that into a number.
    int HeroCarNumber()
    {
        bool hasCareer = PlayerPrefs.GetInt(PlayerDriver.NumberKey, 0) > 0
                         || PlayerDriver.CareerName.Length > 0;
        return hasCareer ? PlayerDriver.CarNumber : fallbackHeroNumber;
    }

    Car BuildCar(int index, TitleCrash.CarPlan plan, Sprite livery)
    {
        var car = BuildBody($"CrashCar_{index}_{livery.name}", livery, baseSortingOrder + plan.depth * 2);
        car.plan = plan;
        return car;
    }

    // The body itself. Shared by the pile and by the field going past, so a car that is only passing through
    // is the same machine as the ones that end up in the wreck — same bodywork mesh, same material, same
    // size on the screen — rather than a cheaper sprite that reads as a different game for a second and a
    // half. Nothing built here is dented unless an impact names it.
    Car BuildBody(string name, Sprite livery, int sortingOrder)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);

        var damage = go.AddComponent<VehicleDamage>();
        damage.sourceSprite = livery;
        damage.gridX = Mathf.Clamp(gridX, 2, 32);
        damage.gridY = Mathf.Clamp(gridY, 2, 32);
        damage.dentRadius = dentRadius;
        damage.maxDent = maxDent;

        // No virtual press, and this is load-bearing rather than a way of turning damage off.
        //
        // dentStrength drives the striker's body a further `dentStrength * severity` into the panel on top of
        // wherever it already is. That exists for a race, where the collision solver ejects the two cars every
        // step and there is no real overlap left to read, so closing speed has to buy the fold instead. Here
        // the opposite is true: Settle holds these two buried in each other by MaxBitePx on purpose, so there
        // is a real intrusion to fold out of the way and each car takes its half of it.
        //
        // Adding a press on top of that would open a void between the two cars exactly as wide as the press
        // — both panels retreat past each other by half of it — which is precisely the hole this shot used to
        // have down the middle of it. See BodyDeform.Share.
        damage.dentStrength = 0f;
        damage.crumpleSpread = crumpleSpread;
        damage.crumplePasses = crumplePasses;
        // The crush is spent a slice at a time across the slow-motion beat, so the early slices are far
        // below the threshold that keeps race scrapes from squashing cars. Nothing here is a scrape.
        damage.minSeverity = 0f;
        damage.sortingOrder = sortingOrder;
        damage.Build();

        // The plans are drawn in reference pixels; the sprite is 5 world units of car. Scale bridges the two
        // so the tableau keeps its proportions whatever the screen is.
        float spriteLength = Mathf.Max(0.001f, livery.bounds.size.x);
        float scale = (TitleCrash.CarLengthPx * _unit) / spriteLength;
        go.transform.localScale = new Vector3(scale, scale, 1f);

        return new Car { t = go.transform, damage = damage };
    }

    // ------------------------------------------------------------------ playback

    // Every car posed from the choreography, then the whole field settled against itself so no two bodies
    // are inside each other, then painted. The settle is what turns the pile from an overlap into a crash.
    void PoseCars()
    {
        if (_poses.Length != _plans.Length) _poses = new TitleCrash.CarPose[_plans.Length];

        for (int i = 0; i < _plans.Length; i++) _poses[i] = TitleCrash.Evaluate(_plans[i], _u);
        TitleCrash.Settle(_shot, _poses, _u, _contacts);

        for (int i = 0; i < _cars.Length && i < _poses.Length; i++)
        {
            if (_cars[i] == null) continue;
            _cars[i].t.position = PxToWorld(_poses[i].position);
            _cars[i].t.rotation = Quaternion.Euler(0f, 0f, _poses[i].rotation);
        }
    }

    // The field going past, on the lead-in beat's own clock.
    //
    // This is the half of the screen the crash is measured against. Nothing here is settled, dented or
    // frozen: a passing car crosses the frame at a constant rate, leaves the bottom of it, and switches
    // itself off for the rest of the sequence — so by the time the accident is due there is nothing left of
    // this beat but the memory of how fast it was going.
    void PoseTraffic()
    {
        float lead = LeadTime;
        float rumble = 0f;

        for (int i = 0; i < _traffic.Length; i++)
        {
            var pass = _traffic[i];
            if (pass == null) continue;

            var pose = TitleCrash.PassAt(pass.plan, lead);
            if (pass.go.activeSelf != pose.inFlight) pass.go.SetActive(pose.inFlight);
            if (!pose.inFlight) { Fly(pass, null); continue; }

            // Loudest as a car crosses the middle of the frame, nothing as it enters or leaves.
            float half = TitleCrash.CanvasHeight * 0.5f;
            rumble = Mathf.Max(rumble, 1f - Mathf.Clamp01(Mathf.Abs(pose.position.y - half) / half));
            Fly(pass, pose.position);

            pass.t.position = PxToWorld(pose.position);
            pass.t.rotation = Quaternion.Euler(0f, 0f, pose.rotation);
        }
        _rumble = rumble;
    }

    // One car's fly-by. Loudness rises to the middle of the frame and falls away; pitch sweeps from high to low
    // across a narrow band either side of the middle, in the direction the car is travelling — the classic
    // broadcast pass-by, exaggerated on purpose. Pan follows the car across the screen.
    void Fly(Pass pass, Vector2? at)
    {
        var a = pass.engine;
        if (a == null) return;
        float dt = Mathf.Min(Time.unscaledDeltaTime, MaxFrameSeconds);
        if (at == null)
        {
            a.volume = Mathf.MoveTowards(a.volume, 0f, dt * 6f);
            pass.lastY = float.NaN;
            return;
        }

        Vector2 p = at.Value;
        float half = TitleCrash.CanvasHeight * 0.5f;
        if (!float.IsNaN(pass.lastY) && Mathf.Abs(p.y - pass.lastY) > 0.01f) pass.travel = Mathf.Sign(p.y - pass.lastY);
        pass.lastY = p.y;
        float dir = pass.travel != 0f ? pass.travel : 1f;

        // -1 well before the middle, +1 well past it, along the way the car is going.
        float along = Mathf.Clamp((p.y - half) * dir / Mathf.Max(1f, flybySweepPx), -1f, 1f);
        float sweep = Mathf.SmoothStep(0f, 1f, along * 0.5f + 0.5f);
        a.pitch = pass.basePitch * Mathf.Lerp(flybyPitchApproach, flybyPitchAway, sweep);

        float near = 1f - Mathf.Clamp01(Mathf.Abs(p.y - half) / half);
        a.volume = flybyVolume * Mathf.Pow(near, 1.4f) * SoundVolumes.Engines;
        a.panStereo = Mathf.Clamp((p.x - TitleCrash.CanvasWidth * 0.5f) / (TitleCrash.CanvasWidth * 0.5f), -1f, 1f) * flybyPan;
    }

    // The accident's cars: heard only while one of them is in shot, at a pitch that falls with the slowing
    // clock, so they go down to a growl and then silence as time stops. (The field going past is Fly, per car.)
    void DriveEngines(TitleCrash.Tempo tempo)
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, MaxFrameSeconds);

        // The bed: fades up as the title opens and stays there, under everything.
        if (_crowd != null)
        {
            float crowd = crowdVolume * SoundVolumes.Crowd;
            _crowd.volume = Mathf.MoveTowards(_crowd.volume, crowd,
                                              dt * crowdVolume / Mathf.Max(0.05f, crowdFadeSeconds));
        }

        // ...and goes dull as time stops: its cutoff falls with the clock's rate, so the mids and treble roll
        // away through the slam and are gone once everything stands still. Open before the accident starts.
        if (_crowdFilter != null)
        {
            float rel = 1f;
            if (_elapsed >= 0f)
            {
                float entry = Mathf.Max(0.0001f, tempo.Rate(0f));
                rel = Mathf.Clamp01(tempo.Rate(_elapsed) / entry);
            }
            float lo = Mathf.Log(Mathf.Max(20f, crowdStoppedCutoffHz), 2f);
            float hi = Mathf.Log(Mathf.Max(crowdStoppedCutoffHz, crowdOpenCutoffHz), 2f);
            float target = Mathf.Lerp(lo, hi, Mathf.Sqrt(rel));
            float now = Mathf.Log(Mathf.Max(20f, _crowdFilter.cutoffFrequency), 2f);
            now = Mathf.MoveTowards(now, target, dt * Mathf.Max(0.1f, crowdCutoffOctavesPerSecond));
            _crowdFilter.cutoffFrequency = Mathf.Pow(2f, now);
        }

        if (_crashEngine != null)
        {
            bool inShot = false;
            const float Margin = 40f;
            for (int i = 0; i < _poses.Length && !inShot; i++)
            {
                var p = _poses[i].position;
                inShot = p.x > -Margin && p.x < TitleCrash.CanvasWidth + Margin &&
                         p.y > -Margin && p.y < TitleCrash.CanvasHeight + Margin;
            }
            float entry = Mathf.Max(0.0001f, tempo.Rate(0f));
            float rel = Mathf.Clamp01(tempo.Rate(_elapsed) / entry);
            _crashEngine.pitch = Mathf.Lerp(0.3f, 1.1f, rel);
            float vol = inShot && _elapsed >= 0f ? crashEngineVolume * Mathf.Clamp01(rel * 2f) * SoundVolumes.Engines : 0f;
            _crashEngine.volume = Mathf.MoveTowards(_crashEngine.volume, vol, dt * 8f);
        }
    }

    void LateUpdate()
    {
        if (!_built) return;
        if (_shakeCam == null)
        {
            var canvas = _canvasRt != null ? _canvasRt.GetComponentInParent<Canvas>() : null;
            _shakeCam = canvas != null && canvas.rootCanvas.worldCamera != null ? canvas.rootCanvas.worldCamera : _camera;
            if (_shakeCam == null) return;
            _shakeBase = _shakeCam.transform.position;
        }

        _shakeClock += Time.unscaledDeltaTime * packShakeHz;
        Vector3 offset = Vector3.zero;
        if (_rumble > 0f && packShakePx > 0f)
        {
            float amp = packShakePx * _unit * _rumble;
            offset = new Vector3((Mathf.PerlinNoise(_shakeClock, 0.37f) * 2f - 1f) * amp,
                                 (Mathf.PerlinNoise(0.71f, _shakeClock) * 2f - 1f) * amp, 0f);
        }

        _shakeCam.transform.position = _shakeBase + offset;
        _shakeApplied = offset;
    }

    void OnDisable()
    {
        if (_shakeCam != null) _shakeCam.transform.position = _shakeBase;
        _shakeApplied = Vector3.zero;
    }

    // The lead-in's own clock: 0 as the first car goes past, 1 once the last one has cleared the frame. The
    // choreography's zero is still the moment its own first car is due; the follow says where that falls
    // against the pack, and it is normally negative — the accident is already dropping in on the pack's tail.
    float LeadTime => TitleCrash.LeadAt(_elapsed, Follow, leadInSeconds);

    // Seconds from the pack leaving the frame to the accident's zero. Never earlier than the lead-in itself
    // starts, so the clock never opens partway into the crash.
    float Follow
    {
        get
        {
            float lead = Mathf.Max(0f, leadInSeconds);
            if (lead <= 0f) return Mathf.Max(0f, extraFollowSeconds);
            return Mathf.Max(-lead, _shot.followSeconds + Mathf.Max(0f, extraFollowSeconds));
        }
    }

    // The T-bone, folded in over the whole slow-motion beat rather than stamped on in a frame.
    //
    // This used to fire off whatever TitleCrash.Settle reported, which meant the shot's damage was decided by
    // a solver: it dented both cars at the midpoint between their centres, so which panel got hit was
    // whatever the geometry happened to hand over, and any frame where the resolver failed to fully separate
    // four bodies banged again. Then it became one authored impact on one frame, which fixed the panel but
    // left the dent simply APPEARING, fully formed, between two frames — a decal with a spark shower over it.
    //
    // Now the striker is driven in progressively: every frame from atU onwards it presses a little deeper
    // than the frame before, and because the bodywork model pushes vertices out of the striker's body rather
    // than blasting a hole at a point, a deeper press means a deeper fold in the same shape. So the door
    // caves in while you watch it, over the half-second the clock has slowed down to show you. The sparks
    // still go off once, on contact, because sparks are an event even when the crush is not.
    void Collide()
    {
        for (int i = 0; i < _impacts.Length; i++)
        {
            var hit = _impacts[i];
            if (_u < hit.atU) continue;

            // How far into the fold the clock is. VehicleDamage accumulates and self-limits — pressing twice
            // at the same depth moves nothing the second time — so it is the RAMP that deepens the dent, and
            // a frame that repeats its predecessor's depth simply does nothing.
            float crush = TitleCrash.Crush(hit, _u);
            if (crush > _impactCrush[i])
            {
                _impactCrush[i] = crush;

                // Both bodies pressed into each other at the depth the ramp has reached. Each car's dent is
                // the shape of the OTHER car, which is the whole point of staging a T-bone: the hero's narrow
                // nose gouges the flank, and that flank's long flat side creases the hero's nose right
                // across. One contact, two completely different dents.
                PressTogether(hit.striker, hit.struck, hit.normal, hit.severity * crush, hit.severity);
            }

            if (_impactsFired[i]) continue;
            _impactsFired[i] = true;

            // Sparks fly off the line the two cars are pushing along, which is the way a real scrape throws
            // them; the smoke just puffs up out of the same point. Both are emitted AT the contact — the
            // origin, in its own space — so they ride with it rather than marking where it used to be.
            Vector2 spray = hit.normal.sqrMagnitude > 1e-6f ? hit.normal.normalized : Vector2.up;
            Burst(_flashes[i].sparks, Vector3.zero, spray, 150f, Mathf.RoundToInt(sparksPerImpact * hit.severity),
                  120f, 430f, sparkColorA, sparkColorB, 2.5f, 4.5f, 0.55f);
            Burst(_flashes[i].smoke, Vector3.zero, spray, 180f, Mathf.RoundToInt(smokePerImpact * hit.severity),
                  14f, 60f, smokeColorA, smokeColorB, 26f, 62f, 4f);

            if (_plumeFrom < 0f) _plumeFrom = _u;
        }
    }

    // Two cars deforming each other. Each one is handed the other's actual body — where it is, which way it
    // is pointing, how big it is — and presses it into its own panels, which is the same call VehicleCollision
    // makes when two cars touch during a race.
    //
    // This used to cave in one END of each car with a spread of point-dents authored in TitleCrash.Panel,
    // because the damage model could only be told where a hit landed, not what landed. It could not tell a
    // nose from a flank, so every dent came out the same round crater and the shot read as a small explosion
    // between the two cars. Now the geometry decides: the hero is nose-on, so its dent is narrow and deep;
    // the car it turned is caught across its rear quarter, so its dent is a long crease.
    void PressTogether(int strikerIndex, int struckIndex, Vector2 normalPx, float severity, float hardness)
    {
        var striker = CarAt(strikerIndex);
        var struck = CarAt(struckIndex);
        if (striker == null || struck == null) return;

        // Half each, because it is one contact and not two. The two bodies are buried MaxBitePx into each
        // other and both of them fold out of that same overlap — so a full share on each retreats both panels
        // by the whole burial, in opposite directions, and opens a hole between two cars that are meant to be
        // welded together. Half each puts both surfaces on the same plane. Both cars here are the same
        // machine, so the split is even. See BodyDeform.Share.
        // Same machine, so the split is by how soft each is where they meet: the hero's nose is a crumple
        // zone and gives way before the flank it hits. The two shares still sum to 1, so the surfaces meet.
        // Read at the impact's own severity, not the ramp's: a split that drifted as the crush deepened would
        // leave the early, even-split folds behind and the pair would come out folded past each other.
        Vector2 push = normalPx.sqrMagnitude > 1e-6f ? normalPx.normalized : Vector2.up;
        float struckC = struck.damage.ComplianceAt(striker.t.position, hardness);
        float strikerC = striker.damage.ComplianceAt(struck.t.position, hardness);
        float struckShare = BodyDeform.Share(1f, struckC, 1f, strikerC);

        struck.damage.OnImpact(BodyOf(striker), severity, struckShare);
        striker.damage.OnImpact(BodyOf(struck), severity, 1f - struckShare);

        // Local functions so the two calls above read as the one mutual event they are.
        BodyDeform.Striker BodyOf(Car car)
        {
            // Toward the car being dented, so `push` for the struck one and back the other way for the striker.
            Vector2 inward = car == striker ? push : -push;
            return BodyDeform.Striker.Box(car.t.position, car.t.right, HalfBody(), inward);
        }
    }

    // Half-extents of a car body in world units. Every car in the shot is the same machine, and the liveries
    // are drawn nose-left, so the length runs along the transform's local +x.
    Vector2 HalfBody()
    {
        return new Vector2(TitleCrash.CarLengthPx * 0.5f * _unit, TitleCrash.CarWidthPx * 0.5f * _unit);
    }

    Car CarAt(int index)
    {
        if (index < 0 || index >= _cars.Length) return null;
        var car = _cars[index];
        return car != null && car.damage != null && car.damage.sourceSprite != null ? car : null;
    }

    // Put the effects where the two cars are meeting on THIS frame.
    //
    // The pair are still closing through the whole slow-motion beat — the hero drives another thirty-odd
    // pixels into the car it hit between contact and the freeze — so a flash fired once at the point they
    // first touched ends up hanging in clear air behind them. Because the particle systems simulate in this
    // transform's space, moving it carries the sparks already in flight along too, and the frozen tableau
    // keeps its shower centred on the crash that threw it.
    void TrackContact()
    {
        for (int i = 0; i < _flashes.Length && i < _impacts.Length; i++)
            _flashes[i].at.position = PxToWorld(TitleCrash.ContactPointPx(_shot, _impacts[i], _poses, _u));
    }

    // The pile keeps smoking after the first proper contact, so there's a plume hanging over the cars by the
    // time everything stops. Puffs are spent against choreography time, not wall clock, so the smoke thins
    // out and stops as the clock does.
    void Smoulder()
    {
        if (_plumeFrom < 0f || _flashes.Length == 0) return;

        // Puffs are spent against choreography time, so the whole `plumePuffs` budget is issued across the
        // plume's window however many frames that takes — and issues none once the clock has stopped.
        float span = Mathf.Max(0.01f, 1f - _plumeFrom);
        float want = plumePuffs * Mathf.Clamp01((_u - _plumeFrom) / span);
        _plumeCarry += Mathf.Max(0f, want - _plumeSpent);
        _plumeSpent = want;

        while (_plumeCarry >= 1f)
        {
            _plumeCarry -= 1f;
            // Round-robin across the impacts, so a three-car pile smokes from all three places it was hit
            // rather than three times as hard from one of them.
            var from = _flashes[_plumeNext++ % _flashes.Length];
            Vector3 jitter = (Vector3)(Random.insideUnitCircle * 34f) * _unit;
            Burst(from.smoke, jitter, Vector2.up, 60f, 1, 8f, 34f, smokeColorA, smokeColorB, 30f, 74f, 5f);
        }
    }

    // ------------------------------------------------------------------ particles

    ParticleSystem BuildSparks(Transform parent, int index)
    {
        var ps = MakeSystem(index == 0 ? "CrashSparks" : $"CrashSparks_{index}", baseSortingOrder + 8, parent);
        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.03f;
        renderer.lengthScale = 2.5f;

        var limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.dampen = 0.14f;
        limit.limit = new ParticleSystem.MinMaxCurve(0.5f);

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.1f));

        Fade(ps, 0.35f);
        return ps;
    }

    ParticleSystem BuildSmoke(Transform parent, int index)
    {
        var ps = MakeSystem(index == 0 ? "CrashSmoke" : $"CrashSmoke_{index}", baseSortingOrder + 7, parent);
        var main = ps.main;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        var limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.dampen = 0.05f;
        limit.limit = new ParticleSystem.MinMaxCurve(0.4f);

        var rotation = ps.rotationOverLifetime;
        rotation.enabled = true;
        rotation.z = new ParticleSystem.MinMaxCurve(-1.2f, 1.2f);

        // Smoke swells as it rises; the frozen frame wants a bloom over the pile, not a scatter of dots.
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.45f, 1f, 1.6f));

        Fade(ps, 0.15f);
        return ps;
    }

    ParticleSystem MakeSystem(string name, int sortingOrder, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent != null ? parent : transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        // Local, not World: the parent is the contact point, so moving it carries every particle already in
        // flight along with it. In world space the shower stayed exactly where it was fired while the cars
        // slid another thirty pixels on, and the frozen tableau ended up with its sparks behind the crash.
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.startSpeed = 0f;          // every particle's velocity is supplied per-emit
        main.gravityModifier = 0f;     // top-down view
        main.maxParticles = 600;
        main.playOnAwake = false;
        // The whole screen runs on its own clock: unscaled so a stray Time.timeScale can't touch it, and
        // simulationSpeed is what actually brings the effects to a halt with the cars.
        main.useUnscaledTime = true;

        var emission = ps.emission;
        emission.enabled = false;      // emission is entirely manual, via Emit(EmitParams)

        var shape = ps.shape;
        shape.enabled = false;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.material = ParticleFX.DefaultMaterial();
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortingLayerName = "Default";
        renderer.sortingOrder = sortingOrder;

        ps.Play();
        return ps;
    }

    static void Fade(ParticleSystem ps, float holdFraction)
    {
        var colour = ps.colorOverLifetime;
        colour.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, holdFraction), new GradientAlphaKey(0f, 1f) });
        colour.color = new ParticleSystem.MinMaxGradient(gradient);
    }

    static void SetSimulationSpeed(ParticleSystem ps, float speed)
    {
        if (ps == null) return;
        var main = ps.main;
        main.simulationSpeed = Mathf.Max(0f, speed);
    }

    // Speeds and sizes come in as reference pixels (per second, and across) so a burst reads the same on any
    // screen; `_unit` is the only place they turn into world units.
    //
    // `at` is an OFFSET from the contact point, not a world position: these systems simulate in the contact's
    // own space so that everything they throw travels with the crash. Vector3.zero is the contact itself.
    void Burst(ParticleSystem ps, Vector3 at, Vector2 direction, float spreadDeg, int count,
               float speedMinPx, float speedMaxPx, Color colorA, Color colorB,
               float sizeMinPx, float sizeMaxPx, float lifetime)
    {
        if (ps == null || count <= 0) return;

        var emit = new ParticleSystem.EmitParams { applyShapeToPosition = false };
        float baseAngle = Mathf.Atan2(direction.y, direction.x);

        for (int i = 0; i < count; i++)
        {
            float angle = baseAngle + Random.Range(-spreadDeg, spreadDeg) * Mathf.Deg2Rad;
            float speed = Random.Range(speedMinPx, speedMaxPx) * _unit;

            emit.position = at;
            emit.velocity = new Vector3(Mathf.Cos(angle) * speed, Mathf.Sin(angle) * speed, 0f);
            emit.startColor = Color.Lerp(colorA, colorB, Random.value);
            emit.startSize = Random.Range(sizeMinPx, sizeMaxPx) * _unit;
            emit.startLifetime = lifetime * Random.Range(0.75f, 1.2f);
            ps.Emit(emit, 1);
        }
    }
}
