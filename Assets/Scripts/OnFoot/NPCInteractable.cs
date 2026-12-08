using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// Proximity-triggered conversational NPC. Holds inline dialogue lines. Walk up, interact to talk.
public class NPCInteractable : MonoBehaviour
{
    public static readonly List<NPCInteractable> All = new();

    [Tooltip("Display name shown in the dialogue panel.")]
    public string speakerName = "Crew Member";
    [TextArea]
    [Tooltip("One conversation line per entry. Cycles through on each interact.")]
    public string[] lines = { "Hey, good to see you in the pits." };
    [Tooltip("Player must be within this distance to start/continue talking.")]
    public float interactRange = 2.2f;
    [Tooltip("Loop back to first line when the conversation ends, or stay finished.")]
    public bool repeatable = true;
    [Tooltip("World height (m) this speaker's bubble floats above them. Raise it for a talker the size of a car, or the box sits inside the bodywork. 0 = SpeechBubble's own default.")]
    public float bubbleHeadHeight = 0f;
    [Tooltip("Turn to face the player when the conversation opens. Off for a speaker whose transform means something — a driver sat in a parked car can't swivel the car round, and its heading is read back when someone drives it.")]
    public bool turnsToFace = true;
    [Tooltip("World height (m) of the floating keycap prompt. Roughly half a head — the old text glyph read as a giant letter because nothing tied it to a real size.")]
    public float promptIconHeight = 0.3f;

    int _index;
    bool _talking;
    Transform _interactor;                              // the player currently talking to this NPC
    SpeechBubble _npcBubble, _playerBubble, _activeBubble;

    // Somebody else speaking lines of this NPC's conversation: the fan at the front of the queue the fence
    // host is running. Lines ending "#voice" come out of a bubble over `voice`, labelled `voiceName`; with no
    // voice set they fall back to this NPC's own bubble.
    protected Transform voice;
    protected string voiceName;
    SpeechBubble _voiceBubble;
    Transform _voiceBubbleOn;

    void OnEnable() { All.Add(this); }
    void OnDisable() { All.Remove(this); BuildFloatingPrompt(false); CleanupBubbles(); }

    public bool InRange(Vector2 playerPos) => Vector2.Distance(playerPos, transform.position) <= interactRange;

    // True while ANY speaker in the scene has a conversation open. Ambient chatter checks this so a
    // background NPC never mutters over a line the player is actually reading.
    public static bool AnyConversationActive
    {
        get
        {
            for (int i = 0; i < All.Count; i++)
                if (All[i] != null && All[i].IsTalking) return true;
            return false;
        }
    }

    // Called by the interacting controller right before Interact() so #player lines can target the player's bubble.
    public void SetInteractor(Transform interactor) => _interactor = interactor;

    // Who this NPC is currently talking to (null when nobody has engaged). PaddockWalker reads it to
    // stand still and turn toward whoever stopped it.
    public Transform Interactor => _interactor;

    // Name shown over the driver's own bubble on "#player" lines: the player's FULL name ("Kyle Busch"),
    // from the same resolver the {player} tokens use. Not the position tracker's name — that is the
    // timing tower's short label ("Busch"), and reads "You" until the car has been labelled. The neutral
    // label is only for a save and scene where nothing names the player at all.
    public static string PlayerSpeakerName
    {
        get
        {
            string name = DialogueNames.PlayerName;
            return string.IsNullOrEmpty(name) ? TeamSwitchController.kPlaceholderName : name;
        }
    }

    // Returns true while a conversation is ongoing (caller should keep focus).
    public virtual bool Interact()
    {
        if (lines == null || lines.Length == 0) return false;

        if (!_talking)
        {
            _talking = true;
            _index = 0;
            SpeakCurrent();
            return true;
        }

        // Mid-type: first press finishes the current line instantly instead of advancing.
        if (_activeBubble != null && _activeBubble.IsRevealing)
        {
            _activeBubble.CompleteInstantly();
            return true;
        }

        _index++;
        if (_index >= lines.Length)
        {
            EndConversation();
            return false;
        }
        SpeakCurrent();
        return true;
    }

    // Lines ending with "#player" are spoken by the player (in their own bubble); the marker is stripped.
    // Lines ending with "#voice" are spoken by whoever `voice` is (see above).
    void SpeakCurrent()
    {
        string raw = lines[_index];
        bool playerLine = false, voiceLine = false;
        string trimmed = raw.TrimEnd();
        if (trimmed.EndsWith("#player"))
        {
            playerLine = true;
            raw = trimmed.Substring(0, trimmed.Length - "#player".Length).TrimEnd();
        }
        else if (trimmed.EndsWith("#voice"))
        {
            voiceLine = voice != null;
            raw = trimmed.Substring(0, trimmed.Length - "#voice".Length).TrimEnd();
        }

        if (playerLine && _interactor != null)
        {
            if (_playerBubble == null) _playerBubble = SpeechBubble.Attach(_interactor);
            Dismiss(ref _npcBubble);
            Dismiss(ref _voiceBubble);
            _activeBubble = _playerBubble;
        }
        else if (voiceLine)
        {
            // A new speaker gets a new bubble: the old one floats over somebody who has had their turn.
            if (_voiceBubble != null && _voiceBubbleOn != voice)
            {
                Destroy(_voiceBubble.gameObject);
                _voiceBubble = null;
            }
            if (_voiceBubble == null)
            {
                _voiceBubble = SpeechBubble.Attach(voice);
                _voiceBubbleOn = voice;
            }
            Dismiss(ref _npcBubble);
            Dismiss(ref _playerBubble);
            _activeBubble = _voiceBubble;
        }
        else
        {
            if (_npcBubble == null)
            {
                _npcBubble = SpeechBubble.Attach(transform);
                if (bubbleHeadHeight > 0f) _npcBubble.headHeight = bubbleHeadHeight;
            }
            Dismiss(ref _playerBubble);
            Dismiss(ref _voiceBubble);
            _activeBubble = _npcBubble;
        }
        // Both halves of the conversation are owned by this NPC, so the player's reply is never queued
        // behind the line it is answering.
        //
        // Filled on the way out rather than when the lines were authored: a line may name the driver or the
        // crew chief ({playerfirst}, {chieffirst}) and those are only known at runtime. Tokens this doesn't
        // own are left alone, so {team}/{num}/{path} still belong to whoever set them.
        _activeBubble.Speak(Draftmaster.Chatter.SpeakerIdentity.Fill(raw),
                            playerLine ? PlayerSpeakerName
                            : voiceLine ? voiceName
                                        : Draftmaster.Chatter.SpeakerIdentity.Fill(speakerName),
                            Draftmaster.Sim.SpeechPriority.Conversation, owner: this);
    }

    // Put a bubble away, and forget it when it has been destroyed under us.
    //
    // Unity's null is not C#'s. A destroyed object fails `== null` (the engine overloads it) but is still a
    // live C# reference, so `bubble?.Hide()` sails straight past the null-conditional and throws the moment
    // Hide touches its gameObject. These bubbles do get destroyed out from under this script: SpeechBubble
    // tears itself down when the actor it floats over goes away, and a driver fight swaps the player's body
    // for a fighter and back — so talking to the same driver again went through here holding a corpse.
    static void Dismiss(ref SpeechBubble bubble)
    {
        if (bubble == null) { bubble = null; return; }   // Unity's ==: a destroyed bubble counts as null
        bubble.Hide();
    }

    public void EndConversation()
    {
        _talking = false;
        if (!repeatable) _index = Mathf.Max(0, lines.Length - 1);
        Dismiss(ref _npcBubble);
        Dismiss(ref _playerBubble);
        Dismiss(ref _voiceBubble);
        _activeBubble = null;
    }

    void CleanupBubbles()
    {
        if (_npcBubble != null) Destroy(_npcBubble.gameObject);
        if (_playerBubble != null) Destroy(_playerBubble.gameObject);
        if (_voiceBubble != null) Destroy(_voiceBubble.gameObject);
    }

    public virtual bool IsTalking => _talking;

    GameObject _prompt;
    TextMesh _promptLabel;
    public void BuildFloatingPrompt(bool show)
    {
        if (show)
        {
            if (_prompt == null)
            {
                _prompt = new GameObject("Prompt");
                _prompt.transform.SetParent(transform, false);

                // The NPC may be scaled up (e.g. 8x on the pit-crew prefab). Cancel that scale so the
                // prompt sits a fixed world distance above the head at a fixed world size — otherwise it
                // renders huge and floats off-screen above a zoomed-in on-foot camera.
                float inv = transform.lossyScale.y != 0f ? 1f / transform.lossyScale.y : 1f;
                _prompt.transform.localPosition = new Vector3(0f, 0.7f * inv, -0.1f * inv); // -z nudges it in front of the road mesh
                _prompt.transform.localScale = Vector3.one * inv; // children below render at world scale

                // Kenney pixel keycap. It already draws its own dark bezel and lit keytop, so it needs
                // neither the disc that used to sit behind the letter nor a tint — the art IS the button.
                var icon = InputPromptIcon.Create(_prompt.transform, "Icon", promptIconHeight, "Vehicles", 60);

                if (icon == null)
                {
                    // Art missing: fall back to the old text glyph so a prompt still appears.
                    var labelGo = new GameObject("Label");
                    labelGo.transform.SetParent(_prompt.transform, false);
                    labelGo.transform.localPosition = new Vector3(0f, 0f, -0.05f);
                    _promptLabel = labelGo.AddComponent<TextMesh>();
                    _promptLabel.anchor = TextAnchor.MiddleCenter;
                    _promptLabel.alignment = TextAlignment.Center;
                    _promptLabel.characterSize = 0.18f;
                    _promptLabel.fontSize = 64;
                    _promptLabel.color = new Color(1f, 1f, 0.5f, 1f);
                    var mr = labelGo.GetComponent<MeshRenderer>();
                    mr.sortingLayerName = "Vehicles";
                    mr.sortingOrder = 61;
                }
            }
            // E, or the pad's interact button while the pad is the device in use. "In use" is the last device
            // touched, not the one plugged in — an idle pad used to flip every prompt to the face button while
            // the player was still on the keyboard. The icon swaps itself (InputPromptGlyph).
            if (_promptLabel != null)
                _promptLabel.text = InputGlyphs.Label("E", Draftmaster.Controls.PadBindings.Interact);
            // Pin above the head in world space — never inherit the NPC's facing rotation.
            _prompt.transform.position = transform.position + Vector3.up * 0.7f;
            _prompt.transform.rotation = Quaternion.identity;
            _prompt.SetActive(true);
        }
        else if (_prompt != null) _prompt.SetActive(false);
    }

}
