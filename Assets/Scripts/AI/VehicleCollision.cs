using System.Collections.Generic;
using UnityEngine;

// Kinematic collider + post-move overlap resolution. Mobile-friendly: no dynamic rigidbody solver,
// just per-frame depenetration against barriers (EdgeCollider2D) and other vehicles.
// Runs after car controllers (execution order 300) so it corrects the final position each step.
[DefaultExecutionOrder(300)]
[RequireComponent(typeof(Rigidbody2D))]
public class VehicleCollision : MonoBehaviour
{
    [Tooltip("Half-extents (m) of the car's box collider. x = half-width, y = half-length. Overridden by the " +
             "bodywork's own size when fitToBodywork is on and the car has one.")]
    public Vector2 halfExtents = new Vector2(1.25f, 2.5f);
    [Tooltip("Size the box to the car's bodywork (VehicleDamage's sprite), so cars touch where the paint does. " +
             "The old fixed 4.8 x 2.0 m box sat 0.25 m inside each side of the 5 x 2.5 m art, so two cars side by " +
             "side were half a metre into each other before they made contact.")]
    public bool fitToBodywork = true;
    [Tooltip("Layers treated as collidable (barriers + other vehicles).")]
    public LayerMask collisionMask = ~0;
    [Tooltip("Max colliders considered per step.")]
    public int maxContacts = 8;

    [Header("Damage")]
    [Tooltip("No bodywork damage before the green flag. The field jostles on the way to the line and the AI are not clean enough about it yet, so a race could begin with half the grid already bent. Contact still pushes cars around — this is the metal, not the physics.")]
    public bool noDamageBeforeGreen = true;
    [Tooltip("Closing speed (m/s) below which a contact does NO bodywork damage. Stops slow nudges from squashing a car.")]
    public float damageMinSpeed = 3f;
    [Tooltip("Closing speed (m/s) that produces a full-severity dent. Lower = harder-hitting damage at speed.")]
    public float damageSpeedFull = 18f;
    [Tooltip("Bounciness of car-vs-car impacts. 0 = cars shove/stick (max inertia transfer), 0.3 = lively rebound.")]
    [Range(0f, 0.6f)] public float vehicleRestitution = 0.1f;
    [Tooltip("Fraction of penetration corrected per step. 1 = fully ejected each step (no pass-through). Below ~0.9 a fast car can sink through a thin barrier before the push balances. Bounce/flex feel lives in the responder's restitution instead.")]
    [Range(0.1f, 1f)] public float positionalSoftness = 1f;
    [Tooltip("Shorten the collider as the nose and tail fold back, so the car is touched where its crushed " +
             "metal is rather than where the undamaged bodywork used to be. Off leaves a gap in front of a " +
             "crumpled bonnet on every contact it makes afterwards.")]
    public bool colliderFollowsCrush = true;
    [Tooltip("The shortest the collider can get, as a fraction of its undamaged length — the safety cell.")]
    [Range(0.3f, 1f)] public float minCrushedLengthFrac = 0.6f;
    [Tooltip("Log overlap diagnostics each second.")]
    public bool debugLog = false;

    BoxCollider2D _box;
    Rigidbody2D _rb;
    ICollisionResponder _responder;
    IDamageable _damage;
    VehicleDamage _bodywork;
    Vector2 _baseOffset;
    // The box's offset before any crush shifted it. DuctTapePatches keeps tape inside the undamaged box.
    public Vector2 BaseOffset => _baseOffset;
    readonly Collider2D[] _hits = new Collider2D[16];

    // Car pairs whose momentum exchange has been dealt with this physics step. Both cars of a pair run the contact
    // against each other; the impulse is given to both of them once, by whichever runs first. Before (to 2026-12-21)
    // each pass handed the other car's share to the first ICollisionResponder on it - on an AI car the SplineDriver,
    // which threw the velocity change away - so a car run into from behind was never shoved forward: on its own pass
    // it got its share only if it was still overlapping, and a kinematic car (the whole field behind the safety car)
    // never got one at all. The car behind took the whole hit and the car in front carried on as if nothing touched it.
    static readonly HashSet<ulong> _impulsePairs = new HashSet<ulong>();
    static float _impulsePairsStep = -1f;

    static bool FirstImpulseThisStep(Object a, Object b)
    {
        if (_impulsePairsStep != Time.fixedTime) { _impulsePairs.Clear(); _impulsePairsStep = Time.fixedTime; }
        uint ia = (uint)a.GetInstanceID(), ib = (uint)b.GetInstanceID();
        ulong key = ia < ib ? ((ulong)ia << 32) | ib : ((ulong)ib << 32) | ia;
        return _impulsePairs.Add(key);
    }

    Vector2 _prevPos;
    // Contact pushes moved this car since its velocity was last measured (depenetration, by this car or the other in a
    // pair). Positional correction, not motion: taken back out of the position delta. Counted as speed, two cars handed
    // back to their dynamic models overlapping at a restart read the 1.5 m shove apart as 75 m/s, the next contact's
    // impulse was built on it and one car left the track at 130 m/s (Texas soak race, 2026-12-21).
    Vector2 _pushedSinceMeasure;
    [Tooltip("Measured speed (m/s) above which a step's position delta is a placement (a re-seed, a pile of pushes), not motion: the last believable velocity is kept.")]
    public float maxMeasuredSpeedMps = 120f;

    // A contact push moved this car's transform: not motion (see _pushedSinceMeasure).
    public void NotePushed(Vector2 worldDelta) => _pushedSinceMeasure += worldDelta;

    // A free-driven car's responder moves its transform by the push there and then; a SplineDriver only nudges its offset
    // and the spline moves the car later, as motion.
    static bool MovesOnPush(ICollisionResponder r) => r != null && !(r is SplineDriver);
    Vector2 _vel;                 // world velocity from position delta (kinematic body)
    public Vector2 Velocity => _vel;
    // _vel with this step's impulses on top: what the next hit is worked out from. The bodywork and the effects go by _vel,
    // the speed the cars came together at.
    Vector2 _liveVel;
    float _measuredStep = -1f;
    bool _measuredEarly;          // by the car that ran into this one, before our own pass
    Vector2 _lastPlaced;          // where the car was when it was measured the step before

    // How fast this car is really going, once a step. By the time any car's contacts run every car has moved, so whoever
    // asks first measures it. Each car used to measure itself in its own pass, and one of any two was then a step behind:
    // the car it had just shoved still read as slow as before the hit. Two cars alone are apart again by the next step and it
    // did not matter; with the front one jammed against a third they are not, and the same hit was paid out twice. 60 m/s
    // into the back of a queue at 30 left the striker at 36 and the car it hit at 54, not 45 each: the striker shot backwards
    // into the field (Herbst and Bell, phone, 2026-12-28; CarHitMomentumSimTests).
    void Measure()
    {
        float dt = Time.fixedDeltaTime;
        Vector2 pos = transform.position;
        Vector2 measured = dt > 0f ? (pos - _prevPos - _pushedSinceMeasure) / dt : Vector2.zero;
        _pushedSinceMeasure = Vector2.zero;
        if (measured.sqrMagnitude <= maxMeasuredSpeedMps * maxMeasuredSpeedMps) _vel = measured;
        _liveVel = _vel;
        _believed = false;
        _lastPlaced = _prevPos;
        _prevPos = pos;
        _measuredStep = Time.fixedTime;
    }

    bool _believed;   // _vel checked against the car's own speed (only for a car in contact: it costs a GetComponents)

    void CheckAgainstOwnSpeed(ICollisionResponder driver)
    {
        if (_believed) return;
        _believed = true;
        if (driver is IVehicleSpeedReadout own) _vel = _liveVel = Draftmaster.Sim.CarContact.Believable(_vel, own.SpeedMps);
    }

    // Asked by a car in contact with this one.
    void MeasureEarly()
    {
        if (!enabled || _measuredStep == Time.fixedTime) return;
        Measure();
        _measuredEarly = true;
    }

    // Fired when this car contacts a static barrier, with the closing speed (m/s). Lap timing
    // listens to invalidate the current lap on a wall hit.
    public event System.Action<float> BarrierHit;
    // The same, for every car at once: (car, closing speed m/s). CautionWatch listens to put a yellow out the
    // moment a car up the road finds the wall, without having to subscribe car by car.
    public static event System.Action<Transform, float> AnyBarrierHit;
    // Car-to-car contact, for every car at once: (this car, the car it touched, closing speed m/s). Fired every step
    // the pair overlap, from both cars. Broadcast mode (BroadcastController) listens to cut the camera to a big hit.
    public static event System.Action<Transform, Transform, float> AnyCarHit;

    // One resolved contact, in world space. Fired for barriers AND cars every step the overlap persists,
    // so listeners that shouldn't repeat (bursts, sounds) must rate-limit themselves. ImpactParticles reads this.
    public struct ContactEvent
    {
        public Vector2 point;       // contact point on OUR body
        public Vector2 normal;      // points from us toward the obstacle
        public float closingSpeed;  // m/s along the normal — how hard we drove into it
        public float scrapeSpeed;   // m/s tangent to the contact — how fast we're sliding along it
        public float severity;      // 0..1, closingSpeed normalised by damageSpeedFull
        public float crashSpeed;    // m/s, closingSpeed as the bodywork feels it (less a car on rails easing back to its path)
        public bool otherIsCar;     // false = static barrier
    }
    public event System.Action<ContactEvent> Contacted;

    // Everything before the green flag: parked on the grid, and the lap behind the pace car. Bodywork does
    // not fold and nobody takes it personally — an AI field that shuffles into itself on the way round would
    // otherwise start the race dented and already feuding. A caution is the race, not before it: damage counts.
    bool DamageSuppressed => noDamageBeforeGreen && !RaceStart.IsRunning;

    void Awake()
    {
        _rb = GetComponent<Rigidbody2D>();
        _rb.bodyType = RigidbodyType2D.Kinematic;
        _rb.useFullKinematicContacts = true;

        _box = GetComponent<BoxCollider2D>();
        if (_box == null) _box = gameObject.AddComponent<BoxCollider2D>();
        _baseOffset = _box.offset;

        _responder = PickResponder();
        _damage = GetComponentInChildren<IDamageable>();
        _bodywork = _damage as VehicleDamage;

        FitToBodywork();
        // Car forward = local +X. halfExtents.x = half-width, halfExtents.y = half-length → length maps to X.
        _box.size = new Vector2(halfExtents.y * 2f, halfExtents.x * 2f);
        _prevPos = transform.position;
    }

    void OnEnable()  { if (_bodywork != null) _bodywork.BodyChanged += ApplyBoxShape; PerfLog.CarsActive++; _hasSafePos = false; }
    void OnDisable() { if (_bodywork != null) _bodywork.BodyChanged -= ApplyBoxShape; PerfLog.CarsActive--; }

    // The box is the undamaged car less however far each end has been folded back. See BodyDeform.CrushedSpan.
    void ApplyBoxShape()
    {
        if (_box == null) return;
        FitToBodywork();
        float length = halfExtents.y * 2f;
        float front = 0f, rear = 0f;
        if (colliderFollowsCrush && _bodywork != null)
        {
            _bodywork.EndCrush(transform.right, out front, out rear);
            // EndCrush answers in world metres; the box is sized in this transform's local units.
            float toLocal = 1f / Mathf.Max(1e-4f, Mathf.Abs(transform.lossyScale.x));
            front *= toLocal;
            rear *= toLocal;
        }
        float span = Draftmaster.Sim.BodyDeform.CrushedSpan(length, front, rear, minCrushedLengthFrac, out float shift);
        _box.size = new Vector2(span, halfExtents.x * 2f);
        _box.offset = _baseOffset + new Vector2(shift, 0f);
    }

    static readonly List<MonoBehaviour> _behaviours = new List<MonoBehaviour>();   // PickResponder's scratch

    ICollisionResponder PickResponder()
    {
        var all = _behaviours;
        GetComponents(all);
        ICollisionResponder enabledNonSpline = null; // a free controller that actually owns the transform (e.g. PlayerVehicleController)
        ICollisionResponder enabledAny = null;       // any enabled responder (SplineDriver on AI cars)
        ICollisionResponder fallback = null;          // disabled responder, last resort
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] is ICollisionResponder r)
            {
                if (all[i].enabled)
                {
                    enabledAny ??= r;
                    // SplineDriver's ApplyContact only nudges a spline-relative offset — useless for a free-driven
                    // car. When a non-spline controller is present and enabled, it owns depenetration.
                    if (!(all[i] is SplineDriver)) enabledNonSpline ??= r;
                }
                else fallback ??= r;
            }
        }
        return enabledNonSpline ?? enabledAny ?? fallback;
    }

    // The box is the bodywork's own footprint: the sprite the dents are folded into, in this transform's frame
    // (the livery lies along the car, so sprite x is the length). Everything that reads halfExtents - grid
    // spacing, pit boxes, retirement parking - then sees the car's real size too.
    void FitToBodywork()
    {
        if (!fitToBodywork) return;
        if (_bodywork == null) _bodywork = GetComponentInChildren<VehicleDamage>();
        if (_bodywork == null || _bodywork.sourceSprite == null) return;
        Vector2 size = _bodywork.sourceSprite.bounds.size;
        Vector3 bodyScale = _bodywork.transform.lossyScale, ownScale = transform.lossyScale;
        float sx = Mathf.Abs(bodyScale.x) / Mathf.Max(1e-4f, Mathf.Abs(ownScale.x));
        float sy = Mathf.Abs(bodyScale.y) / Mathf.Max(1e-4f, Mathf.Abs(ownScale.y));
        halfExtents = new Vector2(size.y * sy * 0.5f, size.x * sx * 0.5f);
    }

    // Call after setting halfExtents at runtime (e.g. from GridSpawner) so the collider resizes.
    public void ApplyExtents()
    {
        if (_box == null) _box = GetComponent<BoxCollider2D>();
        if (_box == null) _box = gameObject.AddComponent<BoxCollider2D>();
        ApplyBoxShape();
    }

    void FixedUpdate()
    {
        if (_box == null) return;

        // Track world velocity from the kinematic body's position delta (used for impact-speed damage).
        if (!_measuredEarly || _measuredStep != Time.fixedTime) Measure();
        _measuredEarly = false;
        Vector2 nowPos = transform.position;
        Vector2 lastPlaced = _lastPlaced;

        var filter = new ContactFilter2D { useLayerMask = true, layerMask = collisionMask, useTriggers = false };
        _filter = filter;
        _jumped = Jumped(nowPos, lastPlaced);
        int count = _box.Overlap(filter, _hits);
        // A car touching nothing has not crossed a wall and is not inside one, so long as where it was last step is
        // still under its box: neither question is asked then (a line cast and a point query, every car, every step).
        bool clear = count <= 0 && MovedWithinBox(nowPos);
        if (!clear)
        {
            StopCrossing(filter);
            count = _box.Overlap(filter, _hits);
        }

        if (debugLog && Time.frameCount % 50 == 0)
        {
            var sb = new System.Text.StringBuilder($"[VehicleCollision] {name}: overlaps={count} ");
            for (int j = 0; j < count; j++)
            {
                var o = _hits[j];
                if (o == null) continue;
                var dd = _box.Distance(o);
                sb.Append($"| {o.name} carPos={(Vector2)transform.position} ptOnCar={dd.pointA} ptOnBarrier={dd.pointB} dist={dd.distance:F2} n={dd.normal} ");
            }
            Debug.Log(sb.ToString(), this);
        }

        if (clear) { _safePos = nowPos; _hasSafePos = true; return; }
        if (count <= 0) { NoteSafePosition(); return; }

        // Re-resolve each contact frame: the active controller (PlayerVehicleController) may be enabled AFTER our Awake,
        // so a responder cached at Awake goes stale (was picking the dormant SplineDriver, which can't move a free car).
        _responder = PickResponder();
        CheckAgainstOwnSpeed(_responder);

        int processed = 0;
        for (int i = 0; i < count && processed < maxContacts; i++)
        {
            var other = _hits[i];
            if (other == null || other.attachedRigidbody == _rb) continue;

            ColliderDistance2D d = _box.Distance(other);
            if (!d.isOverlapped) continue;

            var otherResponder = other.GetComponent<ICollisionResponder>();

            // The end face of one wall piece pressed flush against the next is not a surface a car can hit: its normal
            // runs along the track, so a car sliding along the wall into the join at 30 degrees met it head on and was
            // stopped dead and thrown back at the field (Daytona's lap seam, 2026-12-09). The piece it is flush with
            // answers for that part of the car.
            if (otherResponder == null && TouchingBuriedWallEnd(other, d.pointB)) continue;

            // People are not walls. Anything carrying its own rigidbody but no vehicle responder — the
            // on-foot player, paddock NPCs, pit crew — would otherwise fall through to the barrier branch
            // below and shove 1.5 tonnes of parked car aside at walking pace. Skipping it leaves the pair
            // to Unity's own solver, which pushes the person out of this kinematic body and never the
            // other way round: a parked car is immovable on foot, and a moving one runs you over.
            // Barriers and scenery (static colliders, no rigidbody) still push the car as before.
            if (otherResponder == null && other.attachedRigidbody != null &&
                other.attachedRigidbody.bodyType != RigidbodyType2D.Static) continue;

            // Soft push: only correct a fraction per step so the car flexes into the barrier then eases out.
            // (Depenetration stays penetration-based — that's positional correctness, not damage.)
            Vector2 pushWorld = -d.normal * Mathf.Abs(d.distance) * positionalSoftness;

            // Damage scales with CLOSING SPEED, not penetration depth, so a slow sustained nudge does nothing
            // while a real impact dents hard. d.normal points along the contact; relVel·normal = approach rate.
            var otherVC = other.GetComponent<VehicleCollision>();
            if (otherVC != null)
            {
                otherVC.MeasureEarly();
                if (!otherVC._believed) otherVC.CheckAgainstOwnSpeed(otherVC.PickResponder());
            }
            Vector2 otherVel = otherVC != null ? otherVC.Velocity : Vector2.zero;
            float closingSpeed = Mathf.Max(0f, Vector2.Dot(_vel - otherVel, d.normal));
            float severity = Mathf.Clamp01(closingSpeed / Mathf.Max(damageSpeedFull, 0.1f));
            // For the bodywork: less the speed a car on rails is drawn back onto its path at.
            float bodySpeed = Draftmaster.Sim.BodyDamage.ClosingMps(closingSpeed, _responder is SplineDriver,
                                                                    otherVC != null && otherVC._responder is SplineDriver,
                                                                    SplineDriver.ContactEaseMps);
            float bodySeverity = Mathf.Clamp01(bodySpeed / Mathf.Max(damageSpeedFull, 0.1f));

            // Fold the bodywork around whatever hit it — only for genuine impacts above the threshold.
            // The striker is handed over as a BODY, not as a point: a car presses its own oriented box into
            // our panels and leaves a dent shaped like its nose or its flank, and a wall presses a flat face
            // and leaves the panel flat against it. See BodyDeform for why a point and a radius was wrong.
            //
            // And only OUR share of it. Both cars in a contact run this same line against each other, so
            // handing each of them the full severity folds one impact's worth of metal twice — both panels
            // retreat from the contact and leave a void between two cars that are supposed to be touching.
            // A barrier is not a body and gives nothing, so a car that hits one takes the whole thing.
            if (bodySpeed >= damageMinSpeed && _damage != null && !DamageSuppressed)
            {
                // Split by mass AND by how soft each car is where they meet, so a nose buried in a door
                // takes more of the overlap than the door does while the pair still fold only what is there.
                float share = Draftmaster.Sim.BodyDeform.RigidPartner;
                if (otherResponder != null)
                {
                    var otherBody = other.GetComponentInChildren<VehicleDamage>();
                    float myC = _bodywork != null ? _bodywork.ComplianceAt(d.pointA, bodySeverity) : 1f;
                    float theirC = otherBody != null ? otherBody.ComplianceAt(d.pointB, bodySeverity) : 1f;
                    share = Draftmaster.Sim.BodyDeform.Share(_responder != null ? _responder.Mass : 1500f, myC,
                                                             otherResponder.Mass, theirC);
                }
                PerfLog.Impacts++;
                if (PerfLog.Enabled)
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    _damage.OnImpact(StrikerFor(other, d.pointB, -d.normal), bodySeverity, share);
                    PerfLog.AddDamageTicks(System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                }
                else _damage.OnImpact(StrikerFor(other, d.pointB, -d.normal), bodySeverity, share);
            }

            if (otherResponder != null)
            {
                // Vehicle-vehicle. Positional depenetration is split by inverse mass (heavier car barely moves),
                // and a proper 2-body impulse along the contact normal transfers momentum: a fast car shunts a
                // stationary one forward and sheds its own speed, instead of both bouncing off like walls.
                float mA = _responder != null ? _responder.Mass : 1500f;
                float mB = otherResponder.Mass;
                float total = Mathf.Max(mA + mB, 1f);

                Vector2 n = d.normal; // points from this car (A) toward the other (B)
                float vn = Vector2.Dot(_liveVel - (otherVC != null ? otherVC._liveVel : otherVel), n); // >0 = closing along the normal
                Vector2 dvA = Vector2.zero, dvB = Vector2.zero;
                if (otherVC != null && vn > Draftmaster.Sim.CrashTurn.KnockLooseMps)
                {
                    KnockLoose();
                    otherVC.KnockLoose();
                }
                // The other car's own controller for its share of the impulse - the one its VehicleCollision picked, not
                // whichever responder GetComponent finds first (the SplineDriver on an AI car, dormant or on rails).
                var impulseB = otherVC != null ? otherVC.PickResponder() : otherResponder;
                if (impulseB == null) impulseB = otherResponder;
                if (vn > 0f && (otherVC == null || FirstImpulseThisStep(this, otherVC)))
                {
                    // With each car's turning in the denominator: an off-centre hit spends itself partly on
                    // spinning the cars and shoves them apart less (see CarContact). Head-on bumps are unchanged.
                    // The other car's inertia from the controller its VehicleCollision picked: GetComponent can
                    // answer with the dormant SplineDriver on a dynamic AI car, which can't be spun.
                    float iA = _responder != null ? _responder.YawInertia : float.PositiveInfinity;
                    var spunB = otherVC != null && otherVC._responder != null ? otherVC._responder : otherResponder;
                    float j = Draftmaster.Sim.CarContact.NormalImpulse(
                        vn, vehicleRestitution, n,
                        mA, iA, d.pointA - (Vector2)transform.position,
                        mB, spunB.YawInertia, d.pointB - (Vector2)other.transform.position);
                    dvA = -(j / mA) * n; // A slows / rebounds
                    dvB = (j / mB) * n;  // B is shunted forward
                    _liveVel += dvA;
                    if (otherVC != null) otherVC._liveVel += dvB;
                }

                // The positional push goes where it always has (each car's own pass separates the pair); the impulse
                // to the car's own controller, once per pair (FirstImpulseThisStep).
                _responder?.ApplyCarImpact(pushWorld * (mB / total), d.pointA, dvA, severity);
                if (impulseB == otherResponder)
                    otherResponder.ApplyCarImpact(-pushWorld * (mA / total), d.pointB, dvB, severity);
                else
                {
                    otherResponder.ApplyCarImpact(-pushWorld * (mA / total), d.pointB, Vector2.zero, severity);
                    if (dvB != Vector2.zero) impulseB.ApplyCarImpact(Vector2.zero, d.pointB, dvB, severity);
                }
                if (dvB != Vector2.zero && otherVC != null) TurnInCrash(otherVC, vn);
                if (MovesOnPush(_responder)) NotePushed(pushWorld * (mB / total));
                if (otherVC != null && MovesOnPush(otherResponder)) otherVC.NotePushed(-pushWorld * (mA / total));
                AnyCarHit?.Invoke(transform, other.transform, closingSpeed);

                // Feed the rivalry system: genuine impacts (above the damage threshold) sour the two
                // drivers' relationship. frontHit = the contact point lies ahead of us along our direction
                // of travel, i.e. we drove into them — used to attribute blame. Both cars report the same
                // impact; DriverRelationships dedupes per pair.
                if (bodySpeed >= damageMinSpeed && otherVC != null && !DamageSuppressed)
                {
                    bool frontHit = _vel.sqrMagnitude > 1f
                        && Vector2.Dot(d.pointA - (Vector2)transform.position, _vel.normalized) > 0f;
                    DriverRelationships.ReportContact(gameObject, otherVC.gameObject, bodySeverity, frontHit);
                }
            }
            else
            {
                // Barrier (static): full correction on us. d.pointA is the contact on our body → lever arm for spin.
                pushWorld = SameSidePush(other, pushWorld, d.pointB);
                _responder?.ApplyContact(pushWorld, d.pointA, severity);
                if (MovesOnPush(_responder)) NotePushed(pushWorld);
                // Tyres fold back to the bodywork as it stands against them, so after the push.
                if (other.TryGetComponent(out TyreWall tyres))
                    tyres.Press(transform.TransformPoint(_box.offset), transform.right,
                                Vector2.Scale(_box.size * 0.5f, Abs(transform.lossyScale)), d.normal, severity);
                BarrierHit?.Invoke(closingSpeed);
                AnyBarrierHit?.Invoke(transform, closingSpeed);
            }

            // Broadcast the resolved contact for FX (sparks, bodywork debris). Scrape speed is the
            // relative motion ALONG the contact — a car grinding down the wall has almost no closing
            // speed but plenty of scrape, and that's what should be throwing sparks.
            if (Contacted != null)
            {
                Vector2 rel = _vel - otherVel;
                Vector2 scrape = rel - Vector2.Dot(rel, d.normal) * d.normal;
                Contacted.Invoke(new ContactEvent
                {
                    point = d.pointA,
                    normal = d.normal,
                    closingSpeed = closingSpeed,
                    scrapeSpeed = scrape.magnitude,
                    severity = severity,
                    crashSpeed = bodySpeed,
                    otherIsCar = otherResponder != null,
                });
            }
            processed++;
        }
        NoteSafePosition();
    }

    static Vector2 Abs(Vector3 v) => new Vector2(Mathf.Abs(v.x), Mathf.Abs(v.y));

    float _turnedAt = -99f;

    // A hard hit from behind turns both cars (Draftmaster.Sim.CrashTurn): the square boxes alone left a wreck in a straight
    // line, nose to tail. AI cars under their own physics only - never a human's car, nor one still on rails.
    void TurnInCrash(VehicleCollision other, float closingMps)
    {
        if (DamageSuppressed) return;
        bool wrecking = Wrecking(other);
        if (!Draftmaster.Sim.CrashTurn.Turns(closingMps, wrecking)) return;
        Vector2 fwd = transform.right, otherFwd = other.transform.right, to = other.transform.position - transform.position;
        if (!Draftmaster.Sim.CrashTurn.EndOn(fwd, otherFwd, to)) return;
        var ahead = Vector2.Dot(fwd, to) >= 0f ? other : this;
        var behind = ahead == this ? other : this;
        Vector2 left = new Vector2(-ahead.transform.right.y, ahead.transform.right.x);
        float off = Vector2.Dot(behind.transform.position - ahead.transform.position, left);
        float yaw = Draftmaster.Sim.CrashTurn.YawDeg(closingMps, wrecking, off, Random.value, Random.value);
        ahead.Turn(yaw);
        behind.Turn(yaw * Draftmaster.Sim.CrashTurn.StrikerShare * Random.Range(0.6f, 1.4f));
    }

    // Either car of the two is in the wreck already.
    bool Wrecking(VehicleCollision other)
    {
        var watch = CautionWatch.Instance;
        return watch != null && (watch.IsWrecking(transform) || watch.IsWrecking(other.transform));
    }

    FormationController _formation;
    FormationController Formation => _formation != null ? _formation : _formation = GetComponent<FormationController>();

    // A car on its path behind the safety car goes back on its own model for a hard hit (FormationController.KnockLoose).
    void KnockLoose()
    {
        if (RaceStart.IsCaution && Formation != null && Formation.KnockLoose()) _responder = PickResponder();
    }

    void Turn(float yawDeg)
    {
        if (Time.time - _turnedAt < Draftmaster.Sim.CrashTurn.AgainSeconds) return;
        if (!(PickResponder() is PlayerVehicleController car) || !car.enabled || !car.externalInput
            || car == PlayerVehicleController.Local) return;
        _turnedAt = Time.time;
        car.ApplyHook(yawDeg * Draftmaster.Sim.CrashTurn.SpeedScale(car.SpeedMps));
    }

    // Where this car sat at the end of its last collision pass: resolved, so on the side of every wall it was
    // meant to be on. A wall is pushed out of back toward it.
    Vector2 _safePos;
    bool _hasSafePos;
    [Tooltip("A car further than this (m) from where it was last step was moved there (a re-seed, a tow), not " +
             "driven, so where it was says nothing about which side of a wall it belongs on.")]
    public float wallSideJumpLimit = 8f;

    ContactFilter2D _filter;
    bool _jumped;
    readonly Collider2D[] _pointHits = new Collider2D[8];

    // A car's centre still inside a wall (an overlap the push couldn't clear this step) is not somewhere it is safe
    // to measure from: a line from inside a collider doesn't hit it on the way out (queriesStartInColliders is off),
    // so the next step's crossing test would miss the car carrying on out of the back. Keep the last clear spot.
    void NoteSafePosition()
    {
        Vector2 pos = transform.position;
        if (_hasSafePos && !_jumped && CentreInScenery(pos)) return;
        _safePos = pos;
        _hasSafePos = true;
    }

    bool CentreInScenery(Vector2 p)
    {
        int n = Physics2D.OverlapPoint(p, _filter, _pointHits);
        for (int i = 0; i < n; i++)
            if (IsScenery(_pointHits[i])) return true;
        return false;
    }

    // Both ends of the step just driven are inside the box as the physics has it, so the whole of the step is: anything
    // solid on the way would be overlapping the box. (The box is where the body was last synced, not the transform.)
    bool MovedWithinBox(Vector2 pos)
    {
        if (!_hasSafePos || _jumped || _rb == null) return false;
        float rad = _rb.rotation * Mathf.Deg2Rad;
        float c = Mathf.Cos(rad), s = Mathf.Sin(rad);
        Vector3 scale = transform.lossyScale;
        float hx = _box.size.x * 0.5f * Mathf.Abs(scale.x) - 0.05f, hy = _box.size.y * 0.5f * Mathf.Abs(scale.y) - 0.05f;
        Vector2 off = _box.offset;
        return Within(pos) && Within(_safePos);

        bool Within(Vector2 p)
        {
            Vector2 d = p - _rb.position;
            float x = d.x * c + d.y * s - off.x * scale.x, y = -d.x * s + d.y * c - off.y * scale.y;
            return x > -hx && x < hx && y > -hy && y < hy;
        }
    }

    // Moved there, not driven there: a re-seed, a tow, a car parked in its box. Then where it was says nothing about
    // which side of a wall it belongs on. Judged against BOTH where this pass left the car (a free car drives on
    // from there) and where its controller put it last step (a car placed on the spline is put on its path again
    // whatever we did to it, so a placed car held at a wall its path runs behind is a long way from the wall face
    // but only a step from where it was placed last). Only a car far from both was moved.
    bool Jumped(Vector2 pos, Vector2 lastPlaced)
    {
        if (!_hasSafePos) return true;
        float limit2 = wallSideJumpLimit * wallSideJumpLimit;
        return (pos - _safePos).sqrMagnitude > limit2 && (pos - lastPlaced).sqrMagnitude > limit2;
    }

    // Walls are thin (TrackEnvironmentBuilder: 1 m), and Unity's overlap answer pushes a car out by the shortest
    // way. A car shoved deep into one in a step (pinned in a pile-up with cars hammering it from the inside) got
    // its centre past the middle of the wall, and the shortest way out was then the back: out into the crowd. And
    // a long curved wall is hundreds of convex slivers, whose seams can answer with a push ALONG the wall that
    // lets the car keep sinking. A car only ever reaches a wall from one side, so it leaves by that side: out of
    // the face nearest where it was last step, far enough for every corner of the box to clear it.
    Vector2 SameSidePush(Collider2D wall, Vector2 push, Vector2 contact)
    {
        if (!_hasSafePos || _jumped) return push;
        Vector2 surface = wall.ClosestPoint(_safePos);
        Vector2 side = _safePos - surface;
        if (side.sqrMagnitude < 1e-6f) return push;  // it was inside the wall last step: no side to go back to
        side.Normalize();
        // Where last step's spot is level with the end of this wall piece, its nearest point is the piece's corner and
        // `side` points back along the track as much as off the wall: pushed that way the car loses its speed along the
        // wall. Pushed off the face it is touching, it keeps it. (Only when it was in front of that face.)
        if (NearestWallEdge(wall, contact, out Vector2 faceN, out _)
            && Vector2.Dot(side, faceN) < 0.95f && Vector2.Dot(_safePos - contact, faceN) > 0f)
        {
            side = faceN;
            surface = contact;
        }
        Vector2 facePush = side * Mathf.Max(0f, -Clearance(surface, side));
        if (facePush.sqrMagnitude > 1e-8f) return facePush;
        // Touching it somewhere the face through that point doesn't see (an end cap): the overlap's own answer,
        // as long as it doesn't take the car through.
        return Vector2.Dot(push, side) >= 0f ? push : Vector2.zero;
    }

    readonly List<Vector2> _wallPath = new List<Vector2>();
    readonly Collider2D[] _edgeHits = new Collider2D[8];

    // The edge of a polygon wall nearest `contact`: its unit normal facing out of the wall, and whether other solid
    // scenery lies hard against it (a flush join between two pieces of the same wall). False for any other collider.
    // A tyre wall is drawn anywhere, often in front of a barrier, and covers only part of the edge behind it: then the
    // edge is buried only where the car is touching it, not because the tyres reach its middle.
    bool NearestWallEdge(Collider2D wall, Vector2 contact, out Vector2 outward, out bool buried)
    {
        outward = Vector2.zero;
        buried = false;
        var poly = wall as PolygonCollider2D;
        if (poly == null) return false;
        var t = poly.transform;
        float best = float.MaxValue;
        Vector2 bestA = Vector2.zero, bestB = Vector2.zero;
        for (int p = 0; p < poly.pathCount; p++)
        {
            poly.GetPath(p, _wallPath);
            int n = _wallPath.Count;
            if (n < 3) continue;
            Vector2 prev = t.TransformPoint(_wallPath[n - 1] + poly.offset);
            for (int i = 0; i < n; i++)
            {
                Vector2 cur = t.TransformPoint(_wallPath[i] + poly.offset);
                Vector2 e = cur - prev;
                float len2 = e.sqrMagnitude;
                float u = len2 > 1e-10f ? Mathf.Clamp01(Vector2.Dot(contact - prev, e) / len2) : 0f;
                float d2 = (prev + e * u - contact).sqrMagnitude;
                if (d2 < best) { best = d2; bestA = prev; bestB = cur; }
                prev = cur;
            }
        }
        Vector2 edge = bestB - bestA;
        if (best == float.MaxValue || edge.sqrMagnitude < 1e-10f) return false;
        Vector2 mid = (bestA + bestB) * 0.5f;
        Vector2 nrm = new Vector2(edge.y, -edge.x).normalized;
        const float probe = 0.1f;
        if (wall.OverlapPoint(mid + nrm * probe)) nrm = -nrm;   // the side that is not the inside of the wall
        outward = nrm;
        const float cornerInset = 0.2f;   // off the edge's corner, where the piece beside it may be a little thinner
        Vector2 touched = bestA + edge * Mathf.Clamp01(Vector2.Dot(contact - bestA, edge) / edge.sqrMagnitude);
        touched = Vector2.MoveTowards(touched, mid, cornerInset) + nrm * probe;
        bool tyres = wall.TryGetComponent(out TyreWall _);
        int hits = Physics2D.OverlapPoint(tyres ? touched : mid + nrm * probe, _filter, _edgeHits);
        for (int k = 0; k < hits; k++)
        {
            var beside = _edgeHits[k];
            if (beside == wall || !IsScenery(beside)) continue;
            if (!tyres && beside.TryGetComponent(out TyreWall _) && !beside.OverlapPoint(touched)) continue;
            buried = true;
            break;
        }
        return true;
    }

    bool TouchingBuriedWallEnd(Collider2D wall, Vector2 contact) =>
        NearestWallEdge(wall, contact, out _, out bool buried) && buried;

    // How far the box's deepest corner is in front of the face through `facePoint` facing `n` (negative = behind it).
    float Clearance(Vector2 facePoint, Vector2 n)
    {
        Vector2 c = _box.offset, h = _box.size * 0.5f;
        float least = float.MaxValue;
        for (int k = 0; k < 4; k++)
        {
            Vector2 local = c + new Vector2((k & 1) == 0 ? -h.x : h.x, (k & 2) == 0 ? -h.y : h.y);
            Vector2 world = transform.TransformPoint(local);
            least = Mathf.Min(least, Vector2.Dot(world - facePoint, n));
        }
        return least;
    }

    // Solid scenery: a wall, a building. Not a car (they carry a rigidbody and a responder), not a person.
    static bool IsScenery(Collider2D c)
    {
        if (c == null || c.isTrigger) return false;
        var rb = c.attachedRigidbody;
        if (rb != null && rb.bodyType != RigidbodyType2D.Static) return false;
        return c.GetComponent<ICollisionResponder>() == null;
    }

    readonly RaycastHit2D[] _crossHits = new RaycastHit2D[16];

    // The backstop. However a car got there in one step (shoved by a pile-up, a spike in a frame), its centre never
    // goes through a wall: if the path from where it was last step to where it is now crosses solid scenery, it is
    // put back in front of the face it crossed, every corner clear, and its speed into the wall taken away.
    void StopCrossing(ContactFilter2D filter)
    {
        if (!_hasSafePos || _jumped) return;
        Vector2 pos = transform.position;
        if ((pos - _safePos).sqrMagnitude < 1e-8f) return;
        int n = Physics2D.Linecast(_safePos, pos, filter, _crossHits);
        for (int i = 0; i < n; i++)
        {
            var hit = _crossHits[i];
            if (hit.fraction <= 0f || !IsScenery(hit.collider)) continue;  // started inside it: nothing crossed
            Vector2 mtv = hit.normal * (Mathf.Max(0f, -Clearance(hit.point, hit.normal)) + 0.02f);
            _responder = PickResponder();
            if (_responder != null) { _responder.ApplyContact(mtv, hit.point, 0f); if (MovesOnPush(_responder)) NotePushed(mtv); }
            else transform.position += new Vector3(mtv.x, mtv.y, 0f);
            return;
        }
    }

    // The body that hit us, in world space, for the deformation model to press into our panels.
    //
    // A car is a BoxCollider2D, so it goes over as the oriented rectangle it actually is: hit side-on by a
    // flank and the dent is a long shallow crease down the door; hit by a corner and it is a narrow gouge.
    // Anything else — barriers, scenery, an EdgeCollider2D wall — is an infinite face through the contact
    // point, which is what puts a car's nose flat against a wall instead of putting a hole in it.
    static Draftmaster.Sim.BodyDeform.Striker StrikerFor(Collider2D other, Vector2 contactPoint, Vector2 inward)
    {
        var box = other as BoxCollider2D;
        if (box == null) return Draftmaster.Sim.BodyDeform.Striker.Plane(contactPoint, inward);

        Transform t = other.transform;
        Vector3 scale = t.lossyScale;
        Vector2 centre = t.TransformPoint(box.offset);
        Vector2 half = new Vector2(box.size.x * 0.5f * Mathf.Abs(scale.x),
                                   box.size.y * 0.5f * Mathf.Abs(scale.y));
        return Draftmaster.Sim.BodyDeform.Striker.Box(centre, t.right, half, inward);
    }

    void OnValidate()
    {
        var box = GetComponent<BoxCollider2D>();
        if (box != null) box.size = new Vector2(halfExtents.y * 2f, halfExtents.x * 2f);
    }
}
