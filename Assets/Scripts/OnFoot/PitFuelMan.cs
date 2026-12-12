using UnityEngine;
using UnityEngine.InputSystem;
using System.Collections.Generic;
using Draftmaster.Controls;
using Draftmaster.Sim;

// The player as the fuel man at their own pit box (CrewChiefController's fuel-can role, F). Lives on the on-foot
// avatar while the player has the can.
//
// The car is on Auto, driven by the AI, and its stops are run by the Auto pit brain (PitStopController). When it
// stops in its box a marker comes up at its left rear - where the filler is, and where the crew's own fueller
// works (PitCrewBox.FuelStation). The player runs over to it; stood on the marker, the can goes in and fuel pours
// at litresPerSecond, which they watch on the HUD's fuel bar (IronOvalRaceHUD stays on their car while they have
// the can). E / Space / the pad's interact button (or the prompt, on a touch screen) pulls it: how long it was in
// is how much the car gets. The rules of it are Draftmaster.Sim.FuelHose.
//
// The car waits for the can to come out (PitStopController asks FuelDone) as well as for its tyres. If the fuel man
// never connects within connectWaitSeconds the car goes without fuel. While the can is in he stands still at the
// car. The crew's own fueller stands aside (PitCrewBox.SetPlayerFueller) for as long as the player has his job.
public class PitFuelMan : MonoBehaviour
{
    [Tooltip("Fuel flow while the can is in (litres/second). The tank holds FuelTank.TankLitres (76 L).")]
    public float litresPerSecond = 7f;
    [Tooltip("How close (m) to the marker the fuel man has to be for the can to go in.")]
    public float connectRadius = 0.7f;
    [Tooltip("How long (s) from the car stopping it waits for the can to go in before leaving without fuel.")]
    public float connectWaitSeconds = 20f;
    [Tooltip("How far (m) from the pit box the fuel man can walk. Never less than the run from the wall plus a margin.")]
    public float leashRadius = 9f;
    [Tooltip("Side (m) of the glowing fuel marker on the ground.")]
    public float markerSize = 1.3f;
    public Color markerColour = new Color(1f, 0.82f, 0.2f);

    // The player's fuel-man job running right now, or null.
    public static PitFuelMan Current { get; private set; }

    // The car being fuelled. The HUD binds to it while the player has the can.
    public PlayerVehicleController CarController { get; private set; }

    // Is the player the fuel man for this car right now?
    public static bool FuelsCar(Transform car) =>
        Current != null && Current.isActiveAndEnabled && Current._car != null && Current._car.transform == car;

    // As far as the fuel goes, may this car leave its box? Always, unless the player is fuelling it: then once the
    // can is out (or never went in, past the wait).
    public static bool FuelDone(Transform car)
    {
        if (!FuelsCar(car)) return true;
        var hose = Current._hose;
        return hose != null && hose.CarMayGo(Current.connectWaitSeconds);
    }

    // The player's can has been in this car during the current stop.
    public static bool HoseConnectedFor(Transform car) =>
        FuelsCar(car) && Current._hose != null && Current._hose.EverConnected;

    GameObject _car;
    FuelTank _tank;
    OnFootController _body;
    PitCrewBox _crew;
    FuelHose _hose;
    bool _locked;            // this component froze the body (can in)
    bool _touchPull;         // the prompt was tapped this frame
    bool _keyHeld;
    float _doneMsg;          // seconds left on the "fuel in" callout
    float _lastLitres;
    Transform _marker;
    SpriteRenderer _markerSr;
    bool _guiding;
    readonly List<Sprite> _icons = new();

    // The player has taken the can for this car.
    public void Begin(GameObject car)
    {
        _car = car;
        CarController = car != null ? car.GetComponent<PlayerVehicleController>() : null;
        _tank = car != null ? car.GetComponent<FuelTank>() : null;
        if (_car != null && _tank == null) _tank = _car.AddComponent<FuelTank>();
        _body = GetComponent<OnFootController>();
        _hose = null;
        _doneMsg = 0f;
        enabled = true;
        Current = this;
        _keyHeld = true;   // a key already down as the can is picked up is not a pull
        UpdateCrew();
    }

    // The player has given the can back (back to the chief, back in the car, the session over). Idempotent.
    public void End()
    {
        if (Current == this) Current = null;
        if (_crew != null) _crew.SetPlayerFueller(false);
        _crew = null;
        _hose = null;
        Unlock();
        if (_body != null) _body.Leashed = false;
        ShowMarker(false);
        enabled = false;
    }

    void OnDisable()
    {
        if (Current == this) End();
        else ShowMarker(false);
    }

    void OnDestroy()
    {
        if (_marker != null) Destroy(_marker.gameObject);
    }

    void Update()
    {
        if (Current != this) return;
        if (_car == null) { End(); return; }
        UpdateCrew();

        var pit = _car.GetComponent<PitStopController>();
        bool inStop = pit != null && pit.InServiceStop;

        if (inStop && _hose == null) _hose = new FuelHose();
        else if (!inStop && _hose != null)
        {
            // The car has gone: the stop is over whatever state the can was in.
            if (_hose.EverConnected) { _lastLitres = _hose.Litres; _doneMsg = 3f; }
            _hose = null;
            Unlock();
        }

        bool pull = ReadPull();
        if (_hose != null)
        {
            Vector3 station = FuelStation();
            bool at = _body != null && FuelHose.AtMarker(_body.transform.position, station, connectRadius);
            bool wasConnected = _hose.Connected;
            float room = _tank != null ? Mathf.Max(0f, _tank.capacityLitres - _tank.fuelLitres) : 0f;
            float pour = _hose.Step(Time.deltaTime, at, pull, room, litresPerSecond);
            if (pour > 0f && _tank != null) _tank.Refuel(pour);

            if (_hose.Connected && !wasConnected) Lock();
            if (!_hose.Connected && wasConnected)
            {
                Unlock();
                _lastLitres = _hose.Litres;
                _doneMsg = 3f;
            }

            bool waiting = _hose.State == FuelHose.Phase.Waiting;
            PlaceMarker(station);
            ShowMarker(waiting);
        }
        else ShowMarker(false);

        if (_doneMsg > 0f) _doneMsg -= Time.deltaTime;
        UpdateMarkerPulse();
    }

    // The crew of the player's box: theirs stands aside, and the body is kept to the box. The crews are rebuilt
    // when pit road changes hands, so asked again every frame.
    void UpdateCrew()
    {
        var crew = PitLane.Configured && PitLane.PlayerBox >= 0 ? PitCrewRegistry.ForBox(PitLane.PlayerBox) : null;
        if (crew != _crew)
        {
            if (_crew != null) _crew.SetPlayerFueller(false);
            _crew = crew;
        }
        if (_crew != null && !_crew.PlayerFuels) _crew.SetPlayerFueller(true);

        if (_body == null) return;
        Vector3 centre = _crew != null ? _crew.transform.position : (_car != null ? _car.transform.position : transform.position);
        float reach = _crew != null ? ((Vector2)(_crew.FuellerStandby - centre)).magnitude + 1.5f : 0f;
        _body.LeashCentre = centre;
        _body.LeashRadius = Mathf.Max(leashRadius, reach);
        _body.Leashed = true;
    }

    // Where the can goes in: the crew's fuel station on the stopped car, or worked out from the car's own pose with
    // the crew's default measurements when there is no crew to ask.
    Vector3 FuelStation()
    {
        if (_crew != null && _crew.HasFuelStation) return _crew.FuelStation;
        return LeftRear(_car.transform, 1.8f, 1.2f, 1.0f);
    }

    // The fuel station on a car: behind its rear wheel and out to its left side, as PitCrewBox.BeginService places
    // the fueller. Pure, so the rule is testable without a box.
    public static Vector3 LeftRear(Transform car, float wheelLongitudinal, float wheelLateral, float fuellerBehind)
    {
        PitCrewBox.CarAxes(car, out Vector3 fwd, out Vector3 right);
        return car.position - fwd * (wheelLongitudinal + fuellerBehind) - right * wheelLateral;
    }

    // E / Space, the pad's interact button, or the prompt tapped. A press, not a hold.
    bool ReadPull()
    {
        var kb = Keyboard.current;
        bool held = kb != null && (kb.eKey.isPressed || kb.spaceKey.isPressed);
        bool pressed = held && !_keyHeld;
        _keyHeld = held;
        if (PadInput.Pressed(PadBindings.Interact)) pressed = true;
        if (_touchPull) { pressed = true; _touchPull = false; }
        return pressed && !RacePauseMenu.IsPaused;
    }

    // Can in: he stands at the car holding it. Only ever undoes its own lock.
    void Lock()
    {
        if (_body == null || _locked) return;
        _locked = true;
        _body.MovementLocked = true;
    }

    void Unlock()
    {
        if (!_locked) return;
        _locked = false;
        if (_body != null) _body.MovementLocked = false;
    }

    // ---- The marker ----

    void EnsureMarker()
    {
        if (_marker != null) return;
        var go = new GameObject("FuelManMarker");
        _marker = go.transform;
        _markerSr = go.AddComponent<SpriteRenderer>();
        _markerSr.sprite = RingSprite();
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        _markerSr.sharedMaterial = new Material(sh);
        _markerSr.sortingLayerName = "Vehicles";
        _markerSr.sortingOrder = 3;   // as the pit box glow: under the cars and the crew
        _markerSr.enabled = false;
    }

    void PlaceMarker(Vector3 at)
    {
        EnsureMarker();
        _marker.position = new Vector3(at.x, at.y, -0.05f);
        _marker.localScale = Vector3.one * markerSize;
    }

    void ShowMarker(bool on)
    {
        if (_markerSr != null && _markerSr.enabled != on) _markerSr.enabled = on;
        // An objective pip on it too, counting down from the fuel man, so it can be found from the wall.
        bool guide = on && _marker != null && _body != null;
        if (guide)
            SpawnIntroUI.Ensure().AddMarker(_marker, _markerSr.sprite, 1f, "Fuel", 25, measureFrom: _body.transform);
        else if (_guiding && SpawnIntroUI.Instance != null && _marker != null)
            SpawnIntroUI.Instance.RemoveMarker(_marker);
        _guiding = guide;
    }

    void UpdateMarkerPulse()
    {
        if (_markerSr == null || !_markerSr.enabled) return;
        float pulse = Mathf.Lerp(0.4f, 1f, 0.5f + 0.5f * Mathf.Sin(Time.time * 2.4f * Mathf.PI));
        var c = markerColour;
        c.a *= pulse;
        _markerSr.color = c;
    }

    static Sprite _ring;

    // A unit glowing ring with a faint fill: a spot on the ground to stand on.
    static Sprite RingSprite()
    {
        if (_ring != null) return _ring;
        const int size = 48;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * size];
        float c = (size - 1) * 0.5f, outer = size * 0.5f, inner = outer - 5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                float a = d > outer ? 0f : d >= inner ? 1f : 0.2f;
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        tex.SetPixels32(px);
        tex.Apply();
        _ring = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        return _ring;
    }

    // ---- What the fuel man is told ----

    void OnGUI()
    {
        if (Current != this || RacePauseMenu.IsPaused || PhoneUI.IsOpen) return;
        using var big = PixelGUI.MustRead();   // a size up on a phone or tablet, as every prompt is

        if (_hose != null && _hose.Connected)
        {
            bool full = _tank != null && _tank.Fraction >= 0.999f;
            string text = (full ? "Tank full" : "Fuelling") + $" +{_hose.Litres:0} L · pull the can";
            _icons.Clear();
            string key = "E";
            if (InputGlyphs.UsingGamepad)
            {
                var icon = InputGlyphs.Icon(PadBindings.Interact);
                if (icon != null) _icons.Add(icon);
                else key = InputGlyphs.PadName(PadBindings.Interact);
            }
            if (PixelGUI.PromptButton(key, text, _icons, PixelGUI.ActionIcon.Cross)) _touchPull = true;
            return;
        }

        if (_hose != null && _hose.State == FuelHose.Phase.Waiting)
            Callout("Fuel man · run to the marker at the left rear", PixelGUI.Gold, 1f);
        else if (_doneMsg > 0f)
            Callout($"Fuel in: {_lastLitres:0} L", PixelGUI.Confirm, Mathf.Clamp01(_doneMsg));
        else
            Callout("Fuel man · waiting for the car", PixelGUI.TextDim, 1f);
    }

    // A framed strip over the middle of the screen, as PlayerPitService's pit-stop callouts.
    static void Callout(string text, Color colour, float alpha)
    {
        float w = PixelGUI.Px(260f), h = PixelGUI.Px(26f);
        float x = Mathf.Round((Screen.width - w) * 0.5f);
        float y = Mathf.Round(Screen.height * 0.28f);

        var prevGui = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        PixelGUI.Panel(new Rect(x, y, w, h));

        var style = PixelGUI.Heading;
        var prevAlign = style.alignment;
        var prevColour = style.normal.textColor;
        style.alignment = TextAnchor.MiddleCenter;
        style.normal.textColor = new Color(colour.r, colour.g, colour.b, alpha);
        GUI.Label(new Rect(x, y, w, h), text, style);
        style.alignment = prevAlign;
        style.normal.textColor = prevColour;
        GUI.color = prevGui;
    }
}
