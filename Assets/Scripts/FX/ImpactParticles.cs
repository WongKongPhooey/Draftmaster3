using UnityEngine;
using Draftmaster.Sim;

// Contact FX. Listens to VehicleCollision.Contacted and throws three kinds of particle at the contact point:
//
//   Sparks  — bright, short-lived, fast. Fire on any real contact AND while scraping along a barrier
//             (grinding down the wall has almost no closing speed but should still light up).
//   Crash   — a real hit (CrashSparks.Strength) adds a big burst on top: fast streaks fanned wide off the
//             contact and slower embers that hang about after them. For a moment afterwards the ordinary
//             sparks run thicker too, so the car pours them out as it grinds to a stop.
//   Debris  — bodywork shed by the car: darker, bigger, tumbling, slower. Only on genuine impacts, so a
//             gentle nudge doesn't shower the track with panels.
//
// All burst OUT of the obstacle (along -normal) in a cone, and carry a share of the car's own motion so
// the shower trails the way the car was going. Self-installed by PlayerVehicleController (`impactDebris`)
// on player and AI cars alike. Emitters live at the scene root so a scaled car can't distort them.
public class ImpactParticles : MonoBehaviour
{
    [Header("Trigger Thresholds")]
    [Tooltip("Closing speed (m/s) below which a contact makes no sparks. Stops parked-car jostling from sparking.")]
    public float sparkMinClosingSpeed = 1.5f;
    [Tooltip("Scrape speed (m/s) along a wall needed to strike sparks with no real impact behind it.")]
    public float scrapeMinSpeed = 5f;
    [Tooltip("Severity (0..1) needed before the car sheds bodywork debris.")]
    [Range(0f, 1f)] public float debrisMinSeverity = 0.12f;
    [Tooltip("Seconds between spark bursts. Low = a near-continuous stream while scraping.")]
    public float sparkInterval = 0.04f;
    [Tooltip("Seconds between debris bursts, so a sustained crunch sheds panels in bursts rather than a fire hose.")]
    public float debrisInterval = 0.2f;
    [Tooltip("Spark output from car-vs-car contact, relative to hitting a barrier.")]
    [Range(0f, 1f)] public float carContactSparkScale = 0.6f;

    [Header("Sparks")]
    public int sparkCountMax = 14;
    public Color sparkColorA = new Color(1f, 0.95f, 0.65f);
    public Color sparkColorB = new Color(1f, 0.55f, 0.12f);
    public float sparkSpeedMin = 6f;
    public float sparkSpeedMax = 20f;
    public float sparkLifetime = 0.28f;
    public float sparkSize = 0.10f;
    [Tooltip("Spark cone half-angle (deg) around the rebound direction.")]
    public float sparkSpreadDeg = 45f;

    [Header("Crash Sparks")]
    [Tooltip("Closing speed (m/s) above which a contact is a crash and throws the big burst. Racing contact stays under it.")]
    public float crashMinClosingSpeed = 5f;
    [Tooltip("Closing speed (m/s) at which the burst is as big as it gets.")]
    public float crashFullClosingSpeed = 18f;
    [Tooltip("How much speed ALONG the contact adds to the size of a crash (m/s of closing speed per m/s of scrape).")]
    [Range(0f, 0.5f)] public float crashScrapeWeight = 0.1f;
    [Tooltip("Fast streaks thrown by the hardest crash.")]
    public int crashStreakMax = 70;
    [Tooltip("Slower embers thrown by the hardest crash, which burn on after the streaks have gone.")]
    public int crashEmberMax = 45;
    public float crashStreakSpeedMin = 10f;
    public float crashStreakSpeedMax = 38f;
    public float crashStreakLifetime = 0.6f;
    public float crashEmberSpeedMin = 2f;
    public float crashEmberSpeedMax = 13f;
    public float crashEmberLifetime = 1.2f;
    public float crashSizeMin = 0.08f;
    public float crashSizeMax = 0.17f;
    public Color crashEmberColor = new Color(1f, 0.35f, 0.08f);
    [Tooltip("Crash fan half-angle (deg) around the rebound direction. Under 90, so none go into the wall.")]
    [Range(0f, 90f)] public float crashSpreadDeg = 80f;
    [Tooltip("Seconds between bursts while a crush goes on. A clearly harder hit gets through sooner.")]
    public float crashInterval = 0.3f;
    [Tooltip("How many times thicker the ordinary contact sparks run straight after the hardest crash.")]
    [Range(1f, 5f)] public float hotStreamBoost = 2.5f;
    [Tooltip("Seconds for that to die away by half.")]
    public float hotHalfLife = 0.8f;

    [Header("Debris")]
    public int debrisCountMax = 12;
    [Tooltip("Bodywork shards — leave grey for generic panels, or tint toward the car's livery.")]
    public Color debrisColorA = new Color(0.72f, 0.72f, 0.74f);
    public Color debrisColorB = new Color(0.28f, 0.28f, 0.30f);
    public float debrisSpeedMin = 2.5f;
    public float debrisSpeedMax = 9f;
    public float debrisLifetime = 1.1f;
    public float debrisSizeMin = 0.12f;
    public float debrisSizeMax = 0.34f;
    [Tooltip("Debris cone half-angle (deg) around the rebound direction.")]
    public float debrisSpreadDeg = 70f;
    [Tooltip("Fraction of the car's own velocity the shower inherits, so debris trails behind the car.")]
    [Range(0f, 1f)] public float inheritVelocity = 0.35f;

    // The tuned Spark/Debris numbers above describe the HARDEST contact (intensity/severity 1). Everything
    // below that is scaled down by these three, so a slow nudge coughs out a few short-lived flecks instead
    // of the same metre-wide shower a 60 m/s shunt produces. Leave all three at 1 for the old flat response.
    [Header("Speed Response")]
    [Tooltip("Ejection-speed multiplier at the weakest contact that still shows anything. Scales how FAR particles are thrown.")]
    [Range(0.05f, 1f)] public float weakSpeedScale = 0.25f;
    [Tooltip("Lifetime multiplier at the weakest contact. Combines with the speed scale, so reach falls off faster than speed alone.")]
    [Range(0.1f, 1f)] public float weakLifetimeScale = 0.45f;
    [Tooltip("Particle-size multiplier at the weakest contact, so a light scuff throws smaller flecks.")]
    [Range(0.1f, 1f)] public float weakSizeScale = 0.6f;
    [Tooltip("Shapes the ramp from weakest to hardest contact. >1 keeps low-speed contacts subdued for longer.")]
    [Range(0.25f, 4f)] public float responseExponent = 1.35f;

    [Header("Render")]
    [Tooltip("Sorting order. Sparks and debris sit above the car body (5) — they're in front of it.")]
    public int sortingOrder = 7;
    public Material particleMaterial;

    VehicleCollision _collision;
    ParticleSystem _sparks, _debris;
    ParticleSystem _crash;   // built on the first real hit, so a clean car never pays for one
    float _nextSpark, _nextDebris, _nextCrash;
    float _lastCrash;        // strength of the last burst
    float _heat, _heatTime;  // how hot the car is from a crash (0..1) and when that was true

    void Start()
    {
        _collision = GetComponent<VehicleCollision>();
        if (_collision == null)
        {
            // No collider on this car — nothing will ever report a contact.
            enabled = false;
            return;
        }

        _sparks = MakeSystem("ImpactSparks", sparkLifetime, sparkSize, sparkSize, false);
        _debris = MakeSystem("ImpactDebris", debrisLifetime, debrisSizeMin, debrisSizeMax, true);
        _collision.Contacted += OnContact;
    }

    void OnDisable()
    {
        if (_collision != null) _collision.Contacted -= OnContact;
    }

    void OnEnable()
    {
        // Re-subscribe after a disable (Start already subscribed on first enable).
        if (_collision != null) { _collision.Contacted -= OnContact; _collision.Contacted += OnContact; }
    }

    ParticleSystem MakeSystem(string name, float lifetime, float sizeMin, float sizeMax, bool tumble,
                              float sparkDrag = 0.14f, int maxParticles = 400)
    {
        var go = new GameObject(name);
        RuntimeHierarchy.Adopt(go, HierarchyGroup.Particles); // stays off the car, but out of the scene root
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World; // the shower stays at the impact, not on the car
        main.startLifetime = lifetime;
        main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
        main.startSpeed = 0f;      // every particle's velocity is supplied per-emit
        main.gravityModifier = 0f; // top-down view
        main.maxParticles = maxParticles;
        main.playOnAwake = false;

        var em = ps.emission;
        em.enabled = false;        // emission is entirely manual, via Emit(EmitParams)

        var shape = ps.shape;
        shape.enabled = false;     // position is supplied per-emit too

        // Air drag: sparks die back almost instantly, debris skitters a bit further.
        var limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.dampen = tumble ? 0.06f : sparkDrag;
        limit.limit = new ParticleSystem.MinMaxCurve(tumble ? 1.5f : 0.5f);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, tumble ? 0.6f : 0.3f), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(grad);

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        // Sparks shrink to nothing (they burn out); debris keeps most of its size (it's a solid lump).
        size.size = new ParticleSystem.MinMaxCurve(1f,
            AnimationCurve.EaseInOut(0f, 1f, 1f, tumble ? 0.75f : 0.1f));

        if (tumble)
        {
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-8f, 8f);
        }

        var rend = ps.GetComponent<ParticleSystemRenderer>();
        rend.renderMode = tumble ? ParticleSystemRenderMode.Billboard : ParticleSystemRenderMode.Stretch;
        if (!tumble)
        {
            // Sparks stretch along their own velocity — reads as a streak rather than a dot.
            rend.velocityScale = 0.04f;
            rend.lengthScale = 2.5f;
        }
        rend.material = particleMaterial != null ? particleMaterial : ParticleFX.DefaultMaterial();
        rend.sortingOrder = sortingOrder;
        rend.alignment = ParticleSystemRenderSpace.View;

        ps.Play();
        return ps;
    }

    void OnContact(VehicleCollision.ContactEvent c)
    {
        if (_sparks == null) return;
        float now = Time.time;

        // Rebound direction: out of whatever we hit, i.e. back toward us.
        Vector2 outward = c.normal.sqrMagnitude > 1e-6f ? -c.normal.normalized : Vector2.up;
        float z = transform.position.z;
        Vector2 carVel = _collision != null ? _collision.Velocity : Vector2.zero;

        float crash = CrashSparks.Strength(c.crashSpeed, c.scrapeSpeed, crashMinClosingSpeed, crashFullClosingSpeed,
                                           crashScrapeWeight);
        if (crash > 0f && (now >= _nextCrash || crash > _lastCrash + 0.25f))
            CrashBurst(c, crash, outward, carVel, z, now);

        // Intensity blends a head-on hit with a wall scrape, so both a heavy shunt and a long grind spark.
        float hit = Mathf.Clamp01((c.closingSpeed - sparkMinClosingSpeed) / 8f);
        float scrape = Mathf.Clamp01((c.scrapeSpeed - scrapeMinSpeed) / 15f);
        float intensity = Mathf.Clamp01(Mathf.Max(hit, scrape * 0.8f));
        if (c.otherIsCar) intensity *= carContactSparkScale;

        if (intensity > 0.01f && now >= _nextSpark)
        {
            _nextSpark = now + sparkInterval;
            float heat = BodyworkDebris.Settle(_heat, now - _heatTime, hotHalfLife);
            int count = Mathf.Max(1, Mathf.RoundToInt(sparkCountMax * intensity
                                                      * CrashSparks.StreamBoost(heat, hotStreamBoost)));
            // Sparks fly out of the contact but are dragged along by the scrape — a car grinding the wall
            // leaves its sparks behind it, not in a neat fan.
            Vector2 bias = carVel * (inheritVelocity * 0.5f);
            Response(intensity, out float spd, out float life, out float sz);
            Burst(_sparks, c.point, z, outward, bias, count, sparkSpreadDeg,
                sparkSpeedMin * spd, sparkSpeedMax * spd, sparkLifetime * life,
                sparkColorA, sparkColorB, sparkSize * sz, sparkSize * sz);
        }

        if (c.severity >= debrisMinSeverity && now >= _nextDebris)
        {
            _nextDebris = now + debrisInterval;
            float sev = Mathf.Clamp01(c.severity);
            int count = Mathf.Max(1, Mathf.RoundToInt(debrisCountMax * sev));
            Response(sev, out float spd, out float life, out float sz);
            Burst(_debris, c.point, z, outward, carVel * inheritVelocity, count, debrisSpreadDeg,
                debrisSpeedMin * spd, debrisSpeedMax * spd, debrisLifetime * life,
                debrisColorA, debrisColorB, debrisSizeMin * sz, debrisSizeMax * sz);
        }
    }

    // The big one: streaks out of the contact, embers behind them, and the car left hot.
    void CrashBurst(VehicleCollision.ContactEvent c, float strength, Vector2 outward, Vector2 carVel, float z, float now)
    {
        _nextCrash = now + crashInterval;
        _lastCrash = strength;
        _heat = Mathf.Max(strength, BodyworkDebris.Settle(_heat, now - _heatTime, hotHalfLife));
        _heatTime = now;
        if (_crash == null) _crash = MakeSystem("CrashSparks", crashStreakLifetime, crashSizeMin, crashSizeMax, false, 0.06f, 600);

        // The shower goes along with the car, but not on into the thing it hit.
        Vector2 bias = carVel * inheritVelocity;
        float into = Vector2.Dot(bias, outward);
        if (!c.otherIsCar && into < 0f) bias -= outward * into;

        // Both cars in a contact throw their own burst, so each throws a share of it.
        float scale = c.otherIsCar ? carContactSparkScale : 1f;
        Response(strength, out float spd, out float life, out float sz);
        Burst(_crash, c.point, z, outward, bias, CrashSparks.Count(strength * scale, crashStreakMax), crashSpreadDeg,
            crashStreakSpeedMin * spd, crashStreakSpeedMax * spd, crashStreakLifetime * life,
            sparkColorA, sparkColorB, crashSizeMin * sz, crashSizeMax * sz);
        Burst(_crash, c.point, z, outward, bias, CrashSparks.Count(strength * scale, crashEmberMax), crashSpreadDeg,
            crashEmberSpeedMin * spd, crashEmberSpeedMax * spd, crashEmberLifetime * life,
            sparkColorB, crashEmberColor, crashSizeMin * sz, crashSizeMax * sz);
    }

    // Map a 0..1 contact strength onto the three multipliers that make the burst read as harder or softer.
    // Both ends of each speed range move together — scaling only the top end (what this used to do) left the
    // slowest particles as fast as they were in a full shunt, so every contact threw its shower the same
    // distance no matter how gently the car touched. Speed sets throw velocity and lifetime sets how long
    // they keep it, so reach scales roughly with the product of the two.
    void Response(float t, out float speedScale, out float lifetimeScale, out float sizeScale)
    {
        float k = Mathf.Pow(Mathf.Clamp01(t), Mathf.Max(0.01f, responseExponent));
        speedScale = Mathf.Lerp(weakSpeedScale, 1f, k);
        lifetimeScale = Mathf.Lerp(weakLifetimeScale, 1f, k);
        sizeScale = Mathf.Lerp(weakSizeScale, 1f, k);
    }

    // Emit `count` particles from `point`, fanned within `spreadDeg` of `dir`, plus an inherited velocity bias.
    // startLifetime is supplied per burst (not read from the system's main module) so a soft contact's
    // particles die back early instead of coasting out to the full-impact distance.
    static void Burst(ParticleSystem ps, Vector2 point, float z, Vector2 dir, Vector2 bias, int count,
                      float spreadDeg, float speedMin, float speedMax, float lifetime, Color colA, Color colB,
                      float sizeMin, float sizeMax)
    {
        var p = new ParticleSystem.EmitParams { applyShapeToPosition = false };
        float baseAngle = Mathf.Atan2(dir.y, dir.x);
        for (int i = 0; i < count; i++)
        {
            float ang = baseAngle + Random.Range(-spreadDeg, spreadDeg) * Mathf.Deg2Rad;
            float spd = Random.Range(speedMin, speedMax);
            Vector2 v = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * spd + bias;

            p.position = new Vector3(point.x, point.y, z);
            p.velocity = new Vector3(v.x, v.y, 0f);
            p.startColor = Color.Lerp(colA, colB, Random.value);
            p.startSize = Random.Range(sizeMin, sizeMax);
            p.startLifetime = Mathf.Max(0.02f, lifetime * Random.Range(0.8f, 1.15f));
            ReplayFx.Emit(ps, p, 1);
        }
    }

    void OnDestroy()
    {
        if (_sparks != null) Destroy(_sparks.gameObject);
        if (_debris != null) Destroy(_debris.gameObject);
        if (_crash != null) Destroy(_crash.gameObject);
    }
}
