using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Draftmaster.Controls;

// Top-down Hotline-Miami-style walking player. Gamepad + keyboard. Interact with nearby NPCs.
[RequireComponent(typeof(Rigidbody2D))]
public class OnFootController : MonoBehaviour
{
    // Every walking body currently in the scene, kept the same way NPCInteractable.All and
    // CrowdActor.All are.
    //
    // "Is the player on foot, and where are they" is asked several times a frame — the objective
    // marker alone asked it around a dozen times, once per IMGUI event, on top of the phone, the
    // crowd director and the fan spawner polling for it. Each of those was a full-scene
    // FindFirstObjectByType, which walks every object in a paddock of hundreds of NPCs. Registering
    // here turns all of it into a list read.
    public static readonly List<OnFootController> All = new();

    // THIS player's walking body, or null while they are in the car / in a menu. First one still alive,
    // matching the scene order FindFirstObjectByType used to hand back.
    //
    // Skips remote puppets. In co-op the other player's body is a walking OnFootController too, and every
    // caller of Current means "me" — the objective marker, the phone, the crowd director, the fan spawner.
    // Handing any of them the other player's body would point this player's HUD at somebody else.
    public static OnFootController Current
    {
        get
        {
            for (int i = 0; i < All.Count; i++)
                if (All[i] != null && !All[i].RemotePuppet) return All[i];   // Unity null: destroyed this frame, OnDisable pending
            return null;
        }
    }

    // The other player's body in a co-op session: present in All so anything scanning for people finds it,
    // but never Current, never reading input, and never interacting. Its pose is written by CoopBodies from
    // the network. Not serialized — runtime only.
    [System.NonSerialized] public bool RemotePuppet;

    // The thing they are sat in, or null when they are on their own legs. While set, the stick is throttle,
    // brake and steering rather than a direction to walk in, and the velocity for the step comes from the
    // vehicle — everything after that (the boundary clamp, the shove out of people, the co-op puppet) is
    // the same code that moves a walker, which is the whole reason driving is bolted on here rather than
    // being its own controller. Runtime only; EScooter sets and clears it.
    [System.NonSerialized] public IRiddenVehicle Ridden;

    [Tooltip("Walk speed in units/sec.")]
    public float moveSpeed = 3.5f;
    [Tooltip("Speed multiplier while the run modifier is held (Left Shift / L1). Walk animation plays faster by the same factor.")]
    public float runMultiplier = 2f;
    [Tooltip("How fast the body rotates to face movement direction (deg/sec).")]
    public float turnRate = 720f;
    [Tooltip("Rotate sprite to face walking direction. Off for fixed-facing sprites. Auto-disabled when the Animator has Horizontal/Vertical params (directional anims own the facing).")]
    public bool faceMoveDirection = true;
    [Tooltip("Rotation added to the movement angle so the sprite's drawn facing lines up. TaylorEmerson faces -Y, so +90.")]
    public float spriteFacingOffsetDeg = 90f;
    [Tooltip("Stick input below this magnitude is ignored — kills drift-induced sliding.")]
    [Range(0f, 0.4f)] public float stickDeadzone = 0.15f;
    [Tooltip("Crisp stop: once the stick falls to this fraction of its peak tilt, movement snaps to 0. Masks a stick whose axis returns to centre slowly (it can plateau then crawl). Lower = snaps sooner / crisper, but less room to ease off mid-walk.")]
    [Range(0.3f, 0.95f)] public float releaseFraction = 0.7f;
    [Tooltip("After a snap, the stick must be pushed back above this magnitude to move again. A slow-returning axis only decreases, so it can't re-trigger.")]
    [Range(0.1f, 0.95f)] public float reEngageThreshold = 0.3f;
    [Tooltip("Input actions asset (PlayerControl). Movement is read from the OnFoot/Movement action each frame. A private runtime copy is used so it can't clash with the car's InputManager.")]
    public InputActionAsset controlsAsset;

    [Header("Bumping into people")]
    [Tooltip("How firmly the player is eased back out of somebody they are standing in, in units/sec. " +
             "Only the part of the walk pushing INTO them is removed, so walking at an NPC slides you " +
             "around them instead of pinning you against them; this is the gentle shove that separates a " +
             "pair who are already overlapping.")]
    public float bumpSeparateSpeed = 0.6f;

    // Scripted sequences (cutscenes) set this to freeze the player in place: movement zeroes, the
    // walk animation idles, prompts hide, and interact presses are swallowed. Facing is left alone
    // so the sequence can orient the player itself. Not serialized — runtime control only.
    [System.NonSerialized] public bool MovementLocked;

    // Rooted to a spot that does not have to be walkable ground: the crew chief's headset body at the pit box
    // (CrewChiefController), which stands in the pit lane, outside every PaddockBoundary. No stick, no scripted
    // walk, no shove out of people and — the point of it — no boundary clamp, which otherwise dragged the chief
    // off the pit box to the nearest edge of the paddock. Nothing else unsets it, so a cutscene releasing its
    // own MovementLocked cannot set him walking. Not serialized — runtime control only.
    [System.NonSerialized] public bool Planted;

    // Free to walk, but only within LeashRadius metres of LeashCentre, and with no PaddockBoundary clamp: the fuel
    // man (PitFuelMan) working his own pit box, which is outside every paddock boundary, and running round the car
    // to its left rear. Runtime control only.
    [System.NonSerialized] public bool Leashed;
    [System.NonSerialized] public Vector2 LeashCentre;
    [System.NonSerialized] public float LeashRadius;

    // Stood still: a cutscene's lock, or the travel map open over the player (the RV satnav, or F9).
    bool Held => MovementLocked || TravelMapScreen.IsOpen;

    // A scripted walk: something else is steering the body to a point — the signing session taking the
    // driver along the queue at the fence. Walks at the ordinary pace with the ordinary animation, over the
    // top of MovementLocked and of an open conversation (both of which exist to stop the STICK moving the
    // body, not to stop a sequence moving it). Clears itself on arrival.
    Vector2? _walkTarget;
    const float WalkArriveDistance = 0.05f;

    public bool ScriptedWalking => _walkTarget.HasValue;

    public void WalkTo(Vector2 point) => _walkTarget = point;

    public void StopWalking() => _walkTarget = null;

    Rigidbody2D _rb;
    Animator _animator;
    NPCInteractable _activeNpc;
    bool _interactHeldPrev;
    bool _hasHorizontal, _hasVertical, _hasSpeed;
    bool _wasTalking;              // last step's conversation state, to catch the step one starts
    // The way the body is facing when it is not being driven by the stick. Set by every walk step and by
    // anything that turns the player deliberately — a conversation, a cutscene, sitting down in a stand —
    // and held while they stand still, because a directional rig asked to face (0,0) faces nothing and
    // snaps to whatever its blend tree calls the middle. That snap was undoing every deliberate turn on
    // the frame after it was made.
    Vector2 _heldFacing = Vector2.down;
    InputActionAsset _controls;   // private clone of controlsAsset
    InputAction _moveAction;       // OnFoot/Movement on the clone
    bool _warnedNoAsset;
    float _prevMoveMag;            // last frame's input magnitude, for re-engage detection
    float _peakMag;                // highest magnitude since the current push began
    bool _stickReleased;           // latched true while the stick springs back

    // People we are standing in this step, as unit vectors pointing from them to us. Collected by the
    // collision callbacks (which run after the physics step) and spent by the next FixedUpdate.
    readonly List<Vector2> _bumpAway = new();

    void Awake()
    {
        _rb = GetComponent<Rigidbody2D>();
        _rb.gravityScale = 0f;
        _rb.freezeRotation = true;
        _animator = GetComponent<Animator>();
        if (GetComponent<Footsteps>() == null) gameObject.AddComponent<Footsteps>();
        if (_animator != null)
        {
            foreach (var p in _animator.parameters)
            {
                if (p.name == "Horizontal") _hasHorizontal = true;
                else if (p.name == "Vertical") _hasVertical = true;
                else if (p.name == "Speed") _hasSpeed = true;
            }
        }

        // NOTE: the action is built lazily (see EnsureMoveAction), not here.
        // This component is usually added via AddComponent at runtime, so controlsAsset
        // is assigned by the spawner *after* Awake has already run.
    }

    void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
        _moveAction?.Enable();
    }

    void OnDisable()
    {
        All.Remove(this);
        _moveAction?.Disable();
        // The body is being put away (into the car, a cutscene swap, a scene change) with a conversation still
        // open: nobody is left to press through it, and an open conversation holds PadInput.ModalOpen — the
        // letterbox stays down and the race HUD's AUTO button stays hidden for the rest of the session. End it.
        if (_activeNpc != null)
        {
            if (_activeNpc.IsTalking) _activeNpc.EndConversation();
            _activeNpc = null;
        }
    }

    // Builds a private clone of controlsAsset and grabs OnFoot/Movement. Cloning keeps our
    // enable/disable from clashing with the car's InputManager, which shares PlayerControl.
    void EnsureMoveAction()
    {
        if (_moveAction != null) return;
        if (controlsAsset == null)
        {
            if (!_warnedNoAsset)
            {
                Debug.LogError("OnFootController: controlsAsset not assigned — no movement input.", this);
                _warnedNoAsset = true;
            }
            return;
        }
        _controls = Instantiate(controlsAsset);
        _moveAction = _controls.FindActionMap("OnFoot")?.FindAction("Movement");
        if (_moveAction == null)
        {
            Debug.LogError("OnFootController: OnFoot/Movement action not found in controlsAsset.", this);
            return;
        }
        if (isActiveAndEnabled) _moveAction.Enable();
    }

    void FixedUpdate()
    {
        // A remote puppet is driven entirely by CoopBodies writing its transform — it must not read this
        // machine's input, or the other player's body would walk around under our own controls.
        if (RemotePuppet) return;

        if (Planted)
        {
            _walkTarget = null;
            _bumpAway.Clear();
            _rb.linearVelocity = Vector2.zero;
            if (faceMoveDirection)
            {
                float held = Mathf.Atan2(_heldFacing.y, _heldFacing.x) * Mathf.Rad2Deg + spriteFacingOffsetDeg;
                _rb.SetRotation(Mathf.MoveTowardsAngle(_rb.rotation, held, turnRate * Time.fixedDeltaTime));
            }
            // Facing nothing is the middle of the rig's blend tree: the idle pose, rather than a stride held still.
            if (_animator != null)
            {
                if (_hasHorizontal) _animator.SetFloat("Horizontal", 0f);
                if (_hasVertical) _animator.SetFloat("Vertical", 0f);
                if (_hasSpeed) _animator.SetFloat("Speed", 0f);
                _animator.speed = 0f;
            }
            return;
        }

        EnsureMoveAction();
        Vector2 move = ReadMove();

        // Lock movement while mid-conversation, while a cutscene holds the player, or while a full-screen
        // panel is up over them (the satnav's travel map reads the same keys to pan, and the body walked
        // about behind it).
        if (Held || (_activeNpc != null && _activeNpc.IsTalking)) move = Vector2.zero;

        bool scripted = false;
        if (_walkTarget.HasValue)
        {
            Vector2 to = _walkTarget.Value - _rb.position;
            float dist = to.magnitude;
            float step = moveSpeed * Time.fixedDeltaTime;
            if (dist <= WalkArriveDistance) { _walkTarget = null; move = Vector2.zero; }
            else
            {
                // Full pace until the last step, which is shortened so the body lands on the point.
                move = to / dist * (dist < step ? dist / step : 1f);
                scripted = true;
            }
        }

        // Sat in something: the stick is pedals and lock, and where the body goes is the vehicle's business.
        // There is no running on a scooter.
        bool riding = Ridden != null;
        bool running = !riding && !scripted && move != Vector2.zero && ReadRunHeld();
        _rb.linearVelocity = riding
            ? Ridden.Steer(move, Time.fixedDeltaTime)
            : move * moveSpeed * (running ? runMultiplier : 1f);

        // Keep the walker inside any authored PaddockBoundary: clamp the predicted next position
        // and re-derive velocity from it, which naturally slides along the polygon edge.
        // Not while a race winner has the circuit (WinnerVictoryLap): they climbed out on the racing surface, which
        // no boundary is drawn round, and would be pulled straight back into the paddock.
        if (Leashed)
        {
            Vector2 next = _rb.position + _rb.linearVelocity * Time.fixedDeltaTime;
            Vector2 off = next - LeashCentre;
            float r = Mathf.Max(0.5f, LeashRadius);
            if (off.sqrMagnitude > r * r)
                _rb.linearVelocity = (LeashCentre + off.normalized * r - _rb.position) / Time.fixedDeltaTime;
        }
        else if (PaddockBoundary.AnyActive && !WinnerVictoryLap.Active)
        {
            if (!PaddockBoundary.IsInside(_rb.position))
                _rb.position = PaddockBoundary.Constrain(_rb.position); // spawned/pushed outside — pull back in
            Vector2 next = _rb.position + _rb.linearVelocity * Time.fixedDeltaTime;
            Vector2 clamped = PaddockBoundary.Constrain(next);
            if (clamped != next)
                _rb.linearVelocity = (clamped - _rb.position) / Time.fixedDeltaTime;
        }

        // Walking into somebody should take you around them, not wedge you against them.
        //
        // The player is a dynamic body and the paddock walkers are kinematic ones, which is a one-way
        // relationship: they push us and we can never push them. Pressing the stick toward a walker used to
        // just hold both of them in place, grinding, until one of them wandered off. So the part of the walk
        // that points INTO them is thrown away and only the part along them is kept — the same trick the
        // paddock boundary above uses to slide along a wall — and a small shove along the contact eases a
        // pair who are already overlapping back apart. The walker meanwhile stops and looks at us
        // (PaddockWalker.Bumped), which is what actually hands the ground back.
        for (int i = 0; i < _bumpAway.Count; i++)
        {
            Vector2 away = _bumpAway[i];
            float into = Vector2.Dot(_rb.linearVelocity, -away);
            if (into > 0f) _rb.linearVelocity += away * into;   // keep only what runs along them
            _rb.linearVelocity += away * bumpSeparateSpeed;
        }
        _bumpAway.Clear();

        // Driving into a fence or into somebody: tell the vehicle what it actually managed, so its speed
        // dies against the obstruction instead of being stored up behind it.
        if (riding) Ridden.Moved(_rb.linearVelocity);

        // Sat in something, the body faces the way the NOSE points, not the way the stick is pushed —
        // holding left on a scooter is steering it, not turning round on the spot.
        Vector2 facing = riding ? Ridden.Facing : move;

        if (faceMoveDirection && facing.sqrMagnitude > 0.01f)
        {
            float ang = Mathf.Atan2(facing.y, facing.x) * Mathf.Rad2Deg + spriteFacingOffsetDeg;
            float z = Mathf.MoveTowardsAngle(_rb.rotation, ang, turnRate * Time.fixedDeltaTime);
            _rb.MoveRotation(z);
        }

        // Walking is itself a facing: remember it, so letting go of the stick leaves the body pointing the
        // way it was going rather than resetting it.
        if (facing.sqrMagnitude > 0.0001f) _heldFacing = facing.normalized;

        if (_animator != null)
        {
            // Standing still (talking, held by a cutscene, or simply not moving) keeps the last facing.
            Vector2 face = facing.sqrMagnitude > 0.0001f ? facing : _heldFacing;
            if (_hasHorizontal) _animator.SetFloat("Horizontal", face.x);
            if (_hasVertical) _animator.SetFloat("Vertical", face.y);
            // Riding is standing on the deck: the legs hold still and only the facing moves, or the player
            // walks the scooter along like Fred Flintstone.
            float legs = riding ? 0f : move.sqrMagnitude;
            if (_hasSpeed) _animator.SetFloat("Speed", legs);
            // Belt and braces: pause the rig while standing so the walk cycle can't treadmill in place.
            // Same walk clip while running, just played faster.
            _animator.speed = legs > 0.0001f ? (running ? runMultiplier : 1f) : 0f;

            // That pause freezes the walk wherever it was, which is fine for a moment's stop but leaves the
            // player stood mid-stride for a whole conversation. Going into one puts them back on the first
            // frame of the walk.
            bool talking = _activeNpc != null && _activeNpc.IsTalking;
            if (talking && !_wasTalking) RewindWalk();
            _wasTalking = talking;
        }
    }

    // Back to the first frame of whatever the rig is playing. The animator is paused (speed 0) while the
    // player stands, so the pose is evaluated here rather than left to a next tick that never advances.
    void RewindWalk()
    {
        if (!_animator.isActiveAndEnabled || _animator.runtimeAnimatorController == null) return;
        _animator.Play(_animator.GetCurrentAnimatorStateInfo(0).fullPathHash, 0, 0f);
        _animator.Update(0f);
    }

    void Update()
    {
        // No prompts and no interactions on somebody else's body: the interact key belongs to the player
        // stood in front of the NPC, not to whoever their puppet happens to be near on this screen.
        if (RemotePuppet) { HidePrompt(); return; }

        // Co-op guest: you walk, the host talks. Conversations, the schedule sheet and everything they
        // settle belong to the player whose career it is — two peers each opening their own dialogue with
        // the same NPC is a conversation that disagrees with itself.
        //
        // A guest starts no conversations, but it MUST still be able to end one it was put into. A cutscene
        // that calls BeginConversation plants the player until the talk finishes (FixedUpdate zeroes
        // movement while _activeNpc is talking), and advancing the lines is the only way out — so a blanket
        // early return here locks the guest in place permanently the first time anything talks to them.
        if (Coop.IsGuest)
        {
            HidePrompt();
            bool pressed = ReadInteractPressed();
            // A guest on a phone has no key to press either, and is planted until the line is finished.
            if (TouchWalkControls.TookTap(out _)) pressed = true;
            if (pressed && _activeNpc != null && _activeNpc.IsTalking && !_activeNpc.Interact())
                _activeNpc = null;
            return;
        }

        // Mid-fight: the fight owns the action keys (DriverFight reads them directly) and nobody is
        // talkable while it's going on — but walking still works, so the player can circle and back off.
        if (DriverFight.IsActive)
        {
            HidePrompt();
            ReadInteractPressed();
            return;
        }

        // Frozen by a cutscene or a panel: no prompts, no interactions. Interact state still ticks so a
        // held key doesn't fire the moment the lock lifts.
        if (Held)
        {
            HidePrompt();
            ReadInteractPressed();
            return;
        }

        UpdateNearestPrompt();

        bool interact = ReadInteractPressed();

        // On a phone there is no interact key, so a tap does the job — but not the same job in both places.
        // Mid-conversation a tap anywhere advances the line, the way tapping through dialogue works in every
        // other phone game. Otherwise it has to land ON somebody: a tap is where the player is pointing, and
        // "nearest NPC" would have a finger put down on an empty bit of paddock start a conversation with
        // whoever happened to be behind the player.
        NPCInteractable tapped = null;
        if (!interact && TouchWalkControls.TookTap(out Vector2 tapPoint))
        {
            if (_activeNpc != null && _activeNpc.IsTalking) interact = true;
            else
            {
                tapped = NpcUnderTap(tapPoint);
                interact = tapped != null;
                if (tapped == null) { _unclaimedTapAt = tapPoint; _unclaimedTapFrame = Time.frameCount; }
            }
        }

        if (interact)
        {
            if (_activeNpc != null && _activeNpc.IsTalking)
            {
                if (!_activeNpc.Interact()) _activeNpc = null; // conversation ended
            }
            else
            {
                // The weekend sheet or a result card is up over the paddock and owns the confirm button (the
                // pad's A books a session there); the press is theirs, not the nearest NPC's.
                // Likewise the car's own "get in" prompt: E stood at the car is getting in, not talking to a
                // fan who has wandered up beside it. A tap still picks out whoever it lands on.
                var npc = WeekendModal.AnyOpen ? null
                        : tapped ?? (PitLaneStart.CarPromptUp ? null : NearestInRange());
                if (npc != null)
                {
                    npc.SetInteractor(transform);
                    FaceEachOther(npc);
                    _activeNpc = npc;
                    npc.Interact();
                }
            }
        }
    }

    // Cutscene entry point: start a conversation with the given NPC exactly as if the player had
    // pressed interact next to them — face each other, open the first line, and keep the player
    // planted until the conversation ends. Interact then advances the lines as normal.
    public void BeginConversation(NPCInteractable npc)
    {
        if (npc == null) return;
        npc.SetInteractor(transform);
        FaceEachOther(npc);
        _activeNpc = npc;
        npc.Interact();
    }

    // Standing in somebody. Collision callbacks run after the physics step, so what these record is spent
    // by the next FixedUpdate — one step of lag, which at walking pace is invisible.
    void OnCollisionStay2D(Collision2D collision) => NoteBump(collision);
    void OnCollisionEnter2D(Collision2D collision) => NoteBump(collision);

    void NoteBump(Collision2D collision)
    {
        if (collision == null || collision.transform == null) return;

        // Only people. Walls, cars and scenery are the physics engine's business and already behave.
        var them = collision.transform;
        var walker = them.GetComponentInParent<PaddockWalker>();
        var talker = them.GetComponentInParent<NPCInteractable>();
        if (walker == null && talker == null && them.GetComponentInParent<NPCLayeredAppearance>() == null) return;

        Vector2 away = (Vector2)(transform.position - them.position);
        if (away.sqrMagnitude < 1e-6f) away = Vector2.up;       // exactly co-located: pick a way out
        _bumpAway.Add(away.normalized);

        // Stop them and turn them to look at us. A walker has somewhere to be and its own way of pausing;
        // anything else that is willing to be turned just gets turned.
        if (walker != null) walker.Bumped(transform);
        else if (talker != null && talker.turnsToFace && !talker.IsTalking)
            ApplyFacing(them, them.GetComponent<Rigidbody2D>(), -away, spriteFacingOffsetDeg);
    }

    // Turn the player to look at a world point and hold that facing while locked/talking.
    // Cutscenes use this to orient the player before anything else happens.
    public void FaceToward(Vector3 worldPoint)
    {
        Vector2 dir = (Vector2)(worldPoint - transform.position);
        if (dir.sqrMagnitude < 0.0001f) return;
        _heldFacing = dir.normalized;
        ApplyFacing(transform, _rb, dir, spriteFacingOffsetDeg);
    }

    // Which way a planted body looks: it turns round to it.
    public void HoldFacing(Vector2 dir)
    {
        if (dir.sqrMagnitude > 0.0001f) _heldFacing = dir.normalized;
    }

    // Turn the player and the NPC to look at each other as the conversation opens. Speakers whose
    // transform carries meaning (a driver sat in a parked car) opt out of being turned.
    void FaceEachOther(NPCInteractable npc)
    {
        Transform other = npc.transform;
        Vector2 toNpc = (Vector2)(other.position - transform.position);
        _heldFacing = toNpc.sqrMagnitude > 0.0001f ? toNpc.normalized : Vector2.down;
        ApplyFacing(transform, _rb, toNpc, spriteFacingOffsetDeg);
        if (npc.turnsToFace)
            ApplyFacing(other, other.GetComponent<Rigidbody2D>(), -toNpc, spriteFacingOffsetDeg);
    }

    // Shared facing snap: rotates the body (respecting rb constraints) and orients directional idle
    // rigs through their Horizontal/Vertical params. Static so cutscenes can face NPCs with it too.
    public static void ApplyFacing(Transform who, Rigidbody2D body, Vector2 dir, float facingOffsetDeg)
    {
        if (dir.sqrMagnitude < 0.0001f) return;
        float ang = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg + facingOffsetDeg;
        if (body != null) body.MoveRotation(ang);          // respects rb constraints (freezeRotation/kinematic)
        else who.rotation = Quaternion.Euler(0f, 0f, ang);

        // Orient directional idle rigs too, if the animator exposes Horizontal/Vertical.
        var anim = who.GetComponent<Animator>();
        if (anim != null)
        {
            Vector2 n = dir.normalized;
            foreach (var p in anim.parameters)
            {
                if (p.name == "Horizontal") anim.SetFloat("Horizontal", n.x);
                else if (p.name == "Vertical") anim.SetFloat("Vertical", n.y);
            }
        }
    }

    // The NPC currently wearing the E prompt, so only a body whose state actually changes is touched.
    // The paddock carries a couple of hundred talkable NPCs and every one of them used to be told to hide
    // its prompt on every frame of every walk — a managed-to-native call each, all of them for nothing.
    // The only prompt that ever needs hiding is the one that was up last frame.
    NPCInteractable _prompted;

    void UpdateNearestPrompt()
    {
        // The car's prompt owns E while it is up, so no second keycap over a nearby NPC offers it too.
        var nearest = PitLaneStart.CarPromptUp ? null : NearestInRange();
        var wanted = nearest != null && !nearest.IsTalking ? nearest : null;

        if (_prompted != wanted)
        {
            if (_prompted != null) _prompted.BuildFloatingPrompt(false);
            _prompted = wanted;
        }
        // Re-shown every frame even when it has not changed: the prompt is pinned above the head in world
        // space, so it has to follow an NPC that is walking away from us.
        if (wanted != null) wanted.BuildFloatingPrompt(true);
    }

    // Put away whatever prompt is up. Used by the paths that suppress prompts wholesale — a fight, a
    // cutscene lock — which return before the walk's own prompt pass runs.
    void HidePrompt()
    {
        if (_prompted == null) return;
        _prompted.BuildFloatingPrompt(false);
        _prompted = null;
    }

    NPCInteractable NearestInRange()
    {
        Vector2 pos = transform.position;
        NPCInteractable best = null;
        float bestD = float.MaxValue;
        // Indoors, only what is in the room with you: the walls stop the body, and range alone would offer
        // the scooter parked outside the RV door through them.
        var room = RVInterior.Occupied;
        for (int i = 0; i < NPCInteractable.All.Count; i++)
        {
            var npc = NPCInteractable.All[i];
            if (!npc.InRange(pos)) continue;
            if (room != null && !room.Contains(npc.transform.position)) continue;
            float d = Vector2.Distance(pos, npc.transform.position);
            if (d < bestD) { bestD = d; best = npc; }
        }
        return best;
    }

    // Who a finger landed on: the talkable NPC nearest the tap on screen, within a thumb's width of it and
    // close enough in the world to talk to anyway. The screen test is generous because a fingertip is, and
    // the range test is the same one the E key obeys — tapping somebody across the paddock is a request to
    // walk over, which is a bigger thing than this and not what a tap should quietly do.
    // A tap that landed on nobody, passed on for anything else in the world that answers a finger — the
    // player's car, tapped to get in. Screen space, y up. Good for this frame and the next (Update order
    // between the body and whoever asks is not fixed), and taking it spends it.
    static Vector2 _unclaimedTapAt;
    static int _unclaimedTapFrame = -10;

    public static bool TakeUnclaimedTap(out Vector2 screenPoint)
    {
        screenPoint = _unclaimedTapAt;
        if (Time.frameCount - _unclaimedTapFrame > 1) return false;
        _unclaimedTapFrame = -10;
        return true;
    }

    NPCInteractable NpcUnderTap(Vector2 screenPoint)
    {
        var cam = Camera.main;
        if (cam == null) return null;

        // A thumb is about 9 mm; on the 640x360 design grid that is roughly 28 px, scaled to the screen.
        float reach = 28f * TouchLayout.UnitFor(UnityEngine.Device.Screen.width, UnityEngine.Device.Screen.height, PixelGUI.HandheldDpi);
        float reachSq = reach * reach;

        Vector2 pos = transform.position;
        NPCInteractable best = null;
        float bestD = float.MaxValue;
        var room = RVInterior.Occupied;   // indoors: only what is in the room (see NearestInRange)
        for (int i = 0; i < NPCInteractable.All.Count; i++)
        {
            var npc = NPCInteractable.All[i];
            if (npc == null || npc.IsTalking || !npc.InRange(pos)) continue;
            if (room != null && !room.Contains(npc.transform.position)) continue;

            Vector3 at = cam.WorldToScreenPoint(npc.transform.position);
            if (at.z < 0f) continue;                       // behind the camera
            float d = ((Vector2)at - screenPoint).sqrMagnitude;
            if (d > reachSq || d >= bestD) continue;
            bestD = d;
            best = npc;
        }
        return best;
    }

    Vector2 ReadMove()
    {
        // A thumb on the on-screen stick wins outright, and skips the crisp-stop machinery below: that
        // exists for a physical stick whose axis crawls back to centre, and a virtual one is exactly zero
        // the instant the thumb lifts. Running it through anyway would read the lift as a slow return and
        // keep walking for a few frames. The tracking state is reset so picking a real pad back up starts
        // clean rather than mid-release.
        if (TouchWalkControls.Active)
        {
            Vector2 touch = TouchWalkControls.Move;
            if (touch.sqrMagnitude > 0f)
            {
                _stickReleased = false;
                _peakMag = 0f;
                _prevMoveMag = 0f;
                return Vector2.ClampMagnitude(touch, 1f);
            }
        }

        if (_moveAction == null) return Vector2.zero;
        Vector2 m = _moveAction.ReadValue<Vector2>();
        if (m.magnitude < stickDeadzone) m = Vector2.zero; // drift guard (stick already deadzoned; keyboard is digital)
        m = Vector2.ClampMagnitude(m, 1f);

        // Crisp stop. A stick whose axis returns to centre slowly produces a coast: on release the
        // value drops then plateaus and crawls toward 0 (sometimes too slowly to read as "falling"
        // frame-to-frame). Compare against the peak tilt instead: once the stick has fallen to a
        // fraction of its peak, treat it as released and zero movement. Re-engage only when the
        // stick is actively pushed back up — a slow return only decreases, so it can't re-trigger.
        float mag = m.magnitude;
        const float eps = 0.03f;
        if (_stickReleased)
        {
            if (mag > _prevMoveMag + eps && mag >= reEngageThreshold) { _stickReleased = false; _peakMag = mag; }
        }
        else
        {
            if (mag > _peakMag) _peakMag = mag;
            if (_peakMag > stickDeadzone && mag < _peakMag * releaseFraction) _stickReleased = true;
        }
        _prevMoveMag = mag;
        return _stickReleased ? Vector2.zero : m;
    }

    // Run: the on-screen stick's double-tap toggle, or the held modifier — Left Shift on keyboard, L1/left
    // shoulder on gamepad. Direct device read, matching ReadInteractPressed — no action-map entry needed.
    // Nothing runs on the opening walk until running has been taught (PitLaneStart.RunLocked).
    bool ReadRunHeld()
    {
        if (PitLaneStart.RunLocked) return false;
        if (TouchWalkControls.Active && TouchWalkControls.Running) return true;
        var gp = Gamepad.current;
        if (gp != null && PadInput.Control(gp, PadBindings.Run).isPressed) return true;
        var kb = Keyboard.current;
        if (kb != null && kb.leftShiftKey.isPressed) return true;
        return false;
    }

    bool ReadInteractPressed()
    {
        bool held = false;
        var gp = Gamepad.current;
        if (gp != null) held |= PadInput.Control(gp, PadBindings.Interact).isPressed;
        var kb = Keyboard.current;
        if (kb != null) held |= kb.eKey.isPressed || kb.spaceKey.isPressed;

        bool pressed = held && !_interactHeldPrev;
        _interactHeldPrev = held;
        return pressed;
    }
}
