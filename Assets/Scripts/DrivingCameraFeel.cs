using UnityEngine;
using UnityEngine.Rendering;
using Draftmaster.Sim;

// Gives the race camera some weight. Bolted onto the camera alongside CameraFollow, which ticks it and adds
// the results on top of its own follow position — so this never fights the follow, the pit-lane zoom, or
// whatever else is pointing the camera that frame.
//
// Two effects:
//   Lean  — the camera drops back under heavy braking and, far more faintly, pushes ahead under power and
//           slides toward the inside of a corner. Everything is smoothed and everything sits behind a dead
//           band, so a car merely driving round moves the view not at all: constant answering of every load
//           is what makes a chase camera sickening. Driven by the car's real accelerations
//           (PlayerVehicleController telemetry, while that controller is running the car), or — when the car is
//           kinematic (Auto behind the safety car, a kinematic AI, a net puppet) — from its SplineDriver's speed
//           and heading, or by differentiating the followed transform.
//   Shake — contacts add to a 0..1 trauma budget that decays on its own; the camera rattles by trauma² and
//           takes a directional kick away from whatever it hit. A wall scrape trickles trauma in, so grinding
//           down the barrier rumbles without ever reaching full-shunt violence.
//   Swing — only when the player has asked for the swing camera (CameraViewMode): the view rolls round until
//           the car's nose points up the screen, on a spring that lags the heading and swings a little past
//           it, so a corner feels like the camera being dragged round behind the car rather than a turntable.
//           On a desktop the swing also opens the view out (CameraSwing.ViewAheadZoom), so the road ahead —
//           now up the short side of the screen — reaches as far as the fixed camera's does across the long one.
//
// Only cars get the treatment: an on-foot target (the pit walk, the paddock) has none of these components and
// is followed dead straight, as before.
[DisallowMultipleComponent]
public class DrivingCameraFeel : MonoBehaviour
{
    [Header("Lean")]
    [Tooltip("Master switch for the braking / steering / throttle lean.")]
    public bool enableLean = true;
    [Tooltip("Metres the camera pushes ahead of the nose at full acceleration. Keep this small — power is a "
           + "long, steady load and the view chasing it all lap is what turns stomachs.")]
    public float throttleLean = 0.5f;
    [Tooltip("Metres the camera drops back behind the nose under full braking. The one lean allowed to be felt.")]
    public float brakingLean = 2.5f;
    [Tooltip("Metres the camera slides toward the inside of a corner at full lateral load.")]
    public float lateralLean = 0.6f;
    [Tooltip("Degrees of camera roll at full lateral load. Negative rolls the other way.")]
    public float maxRollDeg = 0.5f;
    [Tooltip("Acceleration (in g) that counts as 'full'. Higher = the lean saves itself for the big moments.")]
    public float referenceG = 1.1f;
    [Tooltip("Longitudinal load (in g) the camera ignores entirely. Above coasting drag and full throttle, so "
           + "only real braking moves the view.")]
    public float longitudinalThresholdG = 0.35f;
    [Tooltip("Lateral load (in g) the camera ignores entirely, so an ordinary corner is taken dead square.")]
    public float lateralThresholdG = 0.5f;
    [Tooltip("How fast the lean chases the car, in e-folds per second. Low = languid, high = twitchy.")]
    public float leanResponse = 4f;
    [Tooltip("Speed (mph) below which the lean fades out, so a parked or pitting car sits square.")]
    public float leanFadeInMph = 12f;
    [Tooltip("Metres the lean is allowed to reach in total. Stops a big slide walking the car off screen.")]
    public float maxLeanMetres = 3f;

    [Header("Impact shake")]
    [Tooltip("Master switch for impact shake.")]
    public bool enableShake = true;
    [Tooltip("Contact severity (0..1) below which nothing shakes. Keeps grid jostling and door rubbing quiet.")]
    [Range(0f, 1f)] public float impactMinSeverity = 0.1f;
    [Tooltip("Trauma added by a full-severity impact. Over 1 means the biggest hits saturate instantly.")]
    public float impactTrauma = 1.3f;
    [Tooltip("Shake from car-vs-car contact, relative to hitting a barrier.")]
    [Range(0f, 1f)] public float carContactScale = 0.7f;
    [Tooltip("Trauma per second while scraping a barrier at full scrape speed.")]
    public float scrapeTraumaPerSecond = 1.3f;
    [Tooltip("Scrape speed (m/s) at which the rumble is at full strength.")]
    public float scrapeFullSpeed = 20f;
    [Tooltip("Trauma bled off per second. Higher = shorter, snappier shakes.")]
    public float traumaDecay = 2.1f;
    [Tooltip("Metres of rattle at full trauma.")]
    public float shakeMetres = 1.4f;
    [Tooltip("Degrees of roll rattle at full trauma.")]
    public float shakeRollDeg = 1.6f;
    [Tooltip("Rattle frequency, Hz-ish. Higher = buzzier.")]
    public float shakeFrequency = 26f;
    [Tooltip("Metres the camera is punched away from a full-severity impact before springing back.")]
    public float kickMetres = 1.9f;
    [Tooltip("How fast the directional punch springs back, in e-folds per second.")]
    public float kickDecay = 7f;

    [Header("Swing camera")]
    [Tooltip("How eagerly the swing chases the car's heading, in Hz. Higher = the view snaps round the moment "
           + "the car turns; lower = it trails further behind through a corner.")]
    public float swingResponseHz = 1f;
    [Tooltip("Damping ratio of the swing. 1 arrives without overshoot, and below 1 it swings past the heading "
           + "and settles back — which is what stops it feeling bolted to the car. Keep it under 1.")]
    public float swingDamping = 0.6f;
    [Tooltip("Fastest the view is ever allowed to turn, degrees per second. Caps a spin, where the heading "
           + "goes round faster than anyone wants to watch. 0 = uncapped.")]
    public float swingMaxDegPerSecond = 220f;
    [Tooltip("Speed (mph) below which the swing holds the angle it already has. A crawling or parked car's "
           + "heading is noise, and the view chasing it would spin on the spot.")]
    public float swingHoldBelowMph = 8f;
    [Tooltip("How fast the desktop swing camera opens out to see the road ahead, and closes back in when the "
           + "swing goes off or the player gets out, in e-folds per second.")]
    public float swingZoomResponse = 2f;

    // What CameraFollow adds on top of its follow position / rotation this frame.
    public Vector3 PositionOffset { get; private set; }
    public float RollDegrees { get; private set; }
    // Degrees the whole view is rolled to sit behind the car. Zero in fixed-camera mode, and eased rather
    // than snapped back to zero when the player switches the swing off mid-race.
    public float SwingDegrees { get; private set; }
    // What the swing has the camera's orthographic size multiplied by while it renders: 1 with no swing, and
    // CameraSwing.ViewAheadZoom on a desktop swinging behind a car, eased between the two.
    public float ViewZoom => _zoom;
    // 0..1 shake budget, exposed for debug readouts.
    public float Trauma => _trauma;

    Transform _target;
    PlayerVehicleController _pvc;
    SplineDriver _spline;
    VehicleCollision _collision;
    bool _isCar;

    Vector2 _lean;      // body-frame lean, metres (x = along the nose, y = body-left)
    float _roll;        // smoothed lean roll, degrees
    float _trauma;
    Vector2 _kick;      // decaying directional punch, world space
    float _pendingImpact, _pendingScrape;
    int _seed;

    float _swingAngle;      // where the hinge is, degrees
    float _swingVelocity;   // and how fast it is turning, degrees per second
    float _swingTarget;     // last heading worth chasing, held while the car crawls
    bool _hasSwingTarget;
    float _viewTurn;        // the screen's turn last frame (DriveOrientationController.ViewTurnDegrees)
    bool _hasViewTurn;
    bool _swingWasOn;       // whether last frame swung, so a screen turn is only carried across a live swing
    float _zoom = 1f;       // eased view zoom (ViewZoom)

    Camera _camera;         // the camera this sits on, opened out by _zoom while it renders
    float _zoomedFrom;      // its size before the render in progress widened it
    bool _zoomed;           // and whether it did

    // Kinematic-target fallback: differentiate the transform when there is no controller to ask.
    Vector2 _prevPos;
    float _prevSpeed, _prevHeadingDeg, _fallbackAx, _fallbackAy, _fallbackSpeed, _fallbackHeadingDeg;
    bool _hasPrev;

    void Awake() => _seed = Random.Range(1, 9973);

    void OnEnable()
    {
        if (_collision != null) { _collision.Contacted -= OnContact; _collision.Contacted += OnContact; }
        RenderPipelineManager.beginCameraRendering += BeginCamera;
        RenderPipelineManager.endCameraRendering += EndCamera;
    }

    void OnDisable()
    {
        if (_collision != null) _collision.Contacted -= OnContact;
        RenderPipelineManager.beginCameraRendering -= BeginCamera;
        RenderPipelineManager.endCameraRendering -= EndCamera;
        if (_zoomed && _camera != null) _camera.orthographicSize = _zoomedFrom;
        _zoomed = false;
        PositionOffset = Vector3.zero;
        RollDegrees = 0f;
        SwingDegrees = 0f;
        _zoom = 1f;
        ResetState();
    }

    void OnDestroy()
    {
        if (_collision != null) _collision.Contacted -= OnContact;
    }

    // Driven by CameraFollow so the ordering is deterministic (a second LateUpdate would race it).
    public void Tick(Transform target, float dt)
    {
        if (target != _target) Bind(target);
        if (!_isCar || dt <= 0f)
        {
            PositionOffset = Vector3.zero;
            RollDegrees = 0f;
            // Nothing on foot ever swings, but a swing left over from the car it was following unwinds back
            // to square rather than snapping there the frame the player gets out.
            TickSwing(false, 0f, 0f, dt);
            TickZoom(false, dt);
            return;
        }

        ReadMotion(dt, out float speedMph, out float headingDeg, out float ax, out float ay);

        Vector2 forward = new Vector2(Mathf.Cos(headingDeg * Mathf.Deg2Rad), Mathf.Sin(headingDeg * Mathf.Deg2Rad));
        Vector2 left = new Vector2(-forward.y, forward.x);

        // --- Lean.
        Vector2 leanTarget = Vector2.zero;
        float rollTarget = 0f;
        if (enableLean)
        {
            float fade = CameraFeel.LeanFade(speedMph, leanFadeInMph);
            leanTarget = CameraFeel.LeanOffset(ax, ay, referenceG, throttleLean, brakingLean, lateralLean,
                                               longitudinalThresholdG, lateralThresholdG) * fade;
            rollTarget = CameraFeel.RollDegrees(ay, referenceG, maxRollDeg, lateralThresholdG) * fade;
        }
        _lean.x = CameraFeel.Approach(_lean.x, leanTarget.x, leanResponse, dt);
        _lean.y = CameraFeel.Approach(_lean.y, leanTarget.y, leanResponse, dt);
        _roll = CameraFeel.Approach(_roll, rollTarget, leanResponse, dt);
        _lean = Vector2.ClampMagnitude(_lean, Mathf.Max(0f, maxLeanMetres));

        Vector2 world = forward * _lean.x + left * _lean.y;

        // --- Shake.
        float shakeRoll = 0f;
        if (enableShake)
        {
            _trauma = CameraFeel.DecayTrauma(_trauma, traumaDecay, dt);
            if (_pendingImpact >= impactMinSeverity) _trauma = CameraFeel.AddTrauma(_trauma, _pendingImpact * impactTrauma);
            if (_pendingScrape > 0f) _trauma = CameraFeel.AddTrauma(_trauma, _pendingScrape * scrapeTraumaPerSecond * dt);

            world += CameraFeel.ShakeOffset(_trauma, shakeMetres, Time.time, shakeFrequency, _seed);
            shakeRoll = CameraFeel.ShakeRoll(_trauma, shakeRollDeg, Time.time, shakeFrequency, _seed);

            _kick = Vector2.Lerp(_kick, Vector2.zero, 1f - Mathf.Exp(-Mathf.Max(0.01f, kickDecay) * dt));
            world += _kick;
        }
        else
        {
            _trauma = 0f;
            _kick = Vector2.zero;
        }
        _pendingImpact = 0f;
        _pendingScrape = 0f;

        PositionOffset = new Vector3(world.x, world.y, 0f);
        RollDegrees = _roll + shakeRoll;

        // --- Swing.
        // Sat in the car but not handed it yet — the chief's briefing, then the setup panel — the view stays as
        // it was on foot: it turns when the car is drivable, not when the door shuts. The one exception is the
        // setup panel on a phone that is about to turn upright: there the nose is put at the top of the phone
        // (pointing left on a LandscapeLeft screen; see DriveOrientation.ViewTurnDegrees), so the turn to
        // portrait that follows leaves the picture where it is.
        bool swinging = CameraViewMode.Swinging;
        if (swinging && PitLaneStart.SeatedBeforeDriving)
            swinging = PitLaneStart.InSetup && PixelGUI.Handheld;
        TickSwing(swinging, speedMph, headingDeg, dt);
        TickZoom(swinging, dt);
    }

    // Ease the view's zoom toward what the swing wants. Eased rather than switched, because it changes the
    // moment the player is handed the car, gets out, or flips the camera from the pause menu, and a 1.8x jump
    // in the size of everything on screen at any of those would be jarring.
    void TickZoom(bool swinging, float dt)
    {
        float target = swinging ? CameraSwing.ViewAheadZoom(PixelGUI.Handheld) : 1f;
        _zoom = CameraFeel.Approach(_zoom, target, swingZoomResponse, dt);
        if (Mathf.Abs(_zoom - target) < 0.001f) _zoom = target;
    }

    // ------------------------------------------------------------------ zoom at render time
    //
    // The zoom is put on the camera only while it renders and taken straight back off, the way
    // DriveOrientationController opens out a portrait phone: half a dozen scripts own the orthographic size
    // (the pit-lane zoom, the grandstand, co-op) and would fight a change to it, and this way none of them
    // ever sees it.

    void BeginCamera(ScriptableRenderContext context, Camera cam)
    {
        _zoomed = false;
        // An upright phone is opened out by DriveOrientationController; never stack the two.
        if (_zoom <= 1.0001f || DriveOrientationController.Portrait) return;
        if (_camera == null) _camera = GetComponent<Camera>();
        if (cam == null || cam != _camera || !cam.orthographic) return;

        _zoomedFrom = cam.orthographicSize;
        cam.orthographicSize = _zoomedFrom * _zoom;
        _zoomed = true;
    }

    void EndCamera(ScriptableRenderContext context, Camera cam)
    {
        if (!_zoomed || cam != _camera) return;
        _camera.orthographicSize = _zoomedFrom;
        _zoomed = false;
    }

    // Drag the hinge toward the car's heading, or back to square when the swing is off. Separate from the
    // lean because it is a different kind of answer to the car: the lean is a small offset that dies in a
    // dead band, while this one is the whole view being turned and has to survive the car being swapped,
    // parked, or left behind entirely.
    void TickSwing(bool swinging, float speedMph, float headingDeg, float dt)
    {
        // The phone's screen turned since last frame (upright for the drive, or back): turn the view the same
        // amount the other way, at once and outside the spring, so the car and the road stay put in the hand
        // instead of spinning round with the screen and then being swung back.
        float viewTurn = DriveOrientationController.ViewTurnDegrees;
        if (_hasViewTurn && swinging && _swingWasOn)
            _swingAngle = CameraSwing.Normalise(_swingAngle + Mathf.DeltaAngle(_viewTurn, viewTurn));
        _viewTurn = viewTurn;
        _hasViewTurn = true;
        _swingWasOn = swinging;

        // The heading is worth chasing once the car is actually going somewhere — and always on the first
        // frame behind a new car, so a swing camera picked up at a standstill lines itself up straight away
        // instead of sitting square until the car reaches walking pace.
        if (swinging && (speedMph >= swingHoldBelowMph || !_hasSwingTarget))
        {
            _swingTarget = CameraSwing.TargetAngle(headingDeg);
            _hasSwingTarget = true;
        }

        float target = swinging && _hasSwingTarget ? CameraSwing.Normalise(_swingTarget + _viewTurn) : 0f;
        if (!swinging && CameraSwing.Settled(_swingAngle, _swingVelocity, 0f))
        {
            // Fully unwound: put it exactly on zero so a fixed camera is left where its author placed it,
            // down to the last fraction of a degree.
            _swingAngle = 0f;
            _swingVelocity = 0f;
            _hasSwingTarget = false;
            SwingDegrees = 0f;
            return;
        }

        CameraSwing.Step(ref _swingAngle, ref _swingVelocity, target,
                         swingResponseHz, swingDamping, swingMaxDegPerSecond, dt);
        SwingDegrees = _swingAngle;
    }

    // Hit something: worldNormal points from the car toward whatever it hit, severity is 0..1.
    public void AddImpact(float severity, Vector2 worldNormal)
    {
        severity = Mathf.Clamp01(severity);
        if (severity < impactMinSeverity) return;
        _pendingImpact = Mathf.Max(_pendingImpact, severity);
        // Punch away from the obstacle, the way the car itself is thrown, then spring back.
        if (worldNormal.sqrMagnitude > 1e-6f)
        {
            _kick -= worldNormal.normalized * (severity * kickMetres);
            _kick = Vector2.ClampMagnitude(_kick, Mathf.Max(0f, kickMetres));
        }
    }

    void OnContact(VehicleCollision.ContactEvent c)
    {
        if (!enableShake) return;
        AddImpact(Mathf.Clamp01(c.severity) * (c.otherIsCar ? carContactScale : 1f), c.normal);
        if (scrapeFullSpeed > 0f)
            _pendingScrape = Mathf.Max(_pendingScrape, Mathf.Clamp01(c.scrapeSpeed / scrapeFullSpeed));
    }

    void Bind(Transform target)
    {
        if (_collision != null) _collision.Contacted -= OnContact;
        _target = target;
        _pvc = null;
        _spline = null;
        _collision = null;
        _isCar = false;
        ResetState();
        if (target == null) return;

        _pvc = target.GetComponent<PlayerVehicleController>();
        _spline = target.GetComponent<SplineDriver>();
        _collision = target.GetComponent<VehicleCollision>();
        // A SplineDriver-only car is kinematic, but it is still a car — ask the spline, or differentiate its transform.
        _isCar = _pvc != null || _collision != null || _spline != null;
        if (_collision != null && isActiveAndEnabled) _collision.Contacted += OnContact;
    }

    void ResetState()
    {
        _lean = Vector2.zero;
        _roll = 0f;
        _trauma = 0f;
        _kick = Vector2.zero;
        _pendingImpact = 0f;
        _pendingScrape = 0f;
        _hasPrev = false;
        _fallbackAx = _fallbackAy = _fallbackSpeed = 0f;
        // The hinge deliberately keeps the angle it is sat at: swapping car (broadcast, a team switch, a net
        // puppet) should swing across to the new car's heading, not snap the world upright and back again.
        // Its momentum and the heading it was chasing do go, since neither belongs to the new car.
        _swingVelocity = 0f;
        _hasSwingTarget = false;
    }

    void ReadMotion(float dt, out float speedMph, out float headingDeg, out float ax, out float ay)
    {
        // The controller is only worth asking while it is actually running the car. On Auto behind the safety
        // car — the formation lap, a caution — FormationController switches it off and lets the SplineDriver
        // write the transform, and a switched-off controller's readouts stay frozen at the moment it stopped:
        // the swing sat on that stale heading (and, read as a crawl, held it) all the way round, so Auto looked
        // like the fixed camera until the green handed the car back to its dynamic model.
        var source = CameraFeel.PickMotionSource(
            _pvc != null && _pvc.isActiveAndEnabled,
            _spline != null && _spline.isActiveAndEnabled && !_spline.MovedByModel);
        if (source == CameraFeel.MotionSource.Controller)
        {
            speedMph = _pvc.SpeedMph;
            headingDeg = _pvc.HeadingDeg;
            ax = _pvc.LongitudinalAccel;
            ay = _pvc.LateralAccel;
            _hasPrev = false; // so a later fall back to differentiation cannot use a stale sample
            return;
        }

        // A kinematic SplineDriver owns the transform: it knows its own speed and heading exactly, so only the
        // accelerations need differentiating. Anything else (a net puppet, a car parked with its controller off)
        // is recovered from the transform. Raw differences are noisy at frame rate, so everything is low-passed
        // before it reaches the lean.
        bool splineDrives = source == CameraFeel.MotionSource.Spline;
        Vector2 pos = _target.position;
        if (!_hasPrev)
        {
            // Seeded from whatever last knew the car, so the hand-over from the controller to the spline (or to
            // nothing) carries straight on instead of reading as a standing start — a lurch in the lean, and the
            // swing held still for the moment the smoothed speed takes to climb back past swingHoldBelowMph.
            float seedSpeed = 0f;
            float seedHeading = _target.eulerAngles.z;
            if (splineDrives)
            {
                seedSpeed = _spline.CurrentMph / 2.237f;
                seedHeading = _spline.CommandedHeadingDeg;
            }
            else if (_pvc != null)
            {
                seedHeading = _pvc.HeadingDeg;   // still right for a car that has stopped moving
            }
            _prevPos = pos;
            _prevSpeed = _fallbackSpeed = seedSpeed;
            _prevHeadingDeg = _fallbackHeadingDeg = seedHeading;
            _hasPrev = true;
        }

        float speed;
        if (splineDrives)
        {
            speed = _spline.CurrentMph / 2.237f;
            _fallbackHeadingDeg = _spline.CommandedHeadingDeg;
        }
        else
        {
            Vector2 moved = pos - _prevPos;
            if (CameraFeel.IsTeleport(moved.magnitude, dt))
            {
                speed = _prevSpeed;   // put down somewhere else: keep the old speed and heading
            }
            else
            {
                Vector2 vel = moved / dt;
                speed = vel.magnitude;
                if (speed > 0.2f) _fallbackHeadingDeg = Mathf.Atan2(vel.y, vel.x) * Mathf.Rad2Deg;
            }
        }
        _prevPos = pos;

        float rawAx = (speed - _prevSpeed) / dt;
        float yawRate = Mathf.DeltaAngle(_prevHeadingDeg, _fallbackHeadingDeg) * Mathf.Deg2Rad / dt;
        _prevSpeed = speed;
        _prevHeadingDeg = _fallbackHeadingDeg;

        _fallbackSpeed = CameraFeel.Approach(_fallbackSpeed, speed, 10f, dt);
        _fallbackAx = CameraFeel.Approach(_fallbackAx, rawAx, 6f, dt);
        _fallbackAy = CameraFeel.Approach(_fallbackAy, speed * yawRate, 6f, dt);

        speedMph = _fallbackSpeed * 2.237f;
        headingDeg = _fallbackHeadingDeg;
        ax = _fallbackAx;
        ay = _fallbackAy;
    }
}
