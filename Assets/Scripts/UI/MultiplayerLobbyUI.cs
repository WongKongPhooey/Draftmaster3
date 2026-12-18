using Unity.Netcode;
using UnityEngine;

// Pre-race multiplayer lobby. Lists every connected player with a ready tick and a Ready button for yourself.
// The race is held on the grid (RaceStart.PreGrid) until the server's gate in NetworkedCarBindings sees 2+
// players all ready, then flips to Green. This panel only shows in multiplayer before the green flag; it
// self-bootstraps so no scene wiring is needed and stays invisible in single-player and the menus.
public class MultiplayerLobbyUI : MonoBehaviour
{
    // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
    void Awake() => useGUILayout = false;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (FindFirstObjectByType<MultiplayerLobbyUI>() != null) return;
        var go = new GameObject("MultiplayerLobbyUI");
        go.AddComponent<MultiplayerLobbyUI>();
        DontDestroyOnLoad(go);
    }

    const int MinPlayers = 2;

    GUIStyle _title;

    void OnGUI()
    {
        if (!GameSession.IsMultiplayer) return;
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening) return;
        if (RaceStart.IsGreen) return; // race underway — hide the lobby

        _title ??= new GUIStyle(PixelGUI.Heading) { alignment = TextAnchor.MiddleCenter };
        _title.fontSize = PixelGUI.Heading.fontSize;

        var players = NetworkedCarBindings.Players;
        int count = players.Count;
        int ready = NetworkedCarBindings.ReadyCount;

        // On the kit's grid, with the game's one red button (PixelGUI.Button) for Ready.
        float line = PixelGUI.DataLineH + PixelGUI.Px(4f);
        float rowH = PixelGUI.MenuButtonH + PixelGUI.Px(2f);
        float btnW = PixelGUI.SnapUp(PixelGUI.ButtonStyle.CalcSize(PixelGUI.TempContent("Unready")).x);
        float w = PixelGUI.Px(280f), pad = PixelGUI.Px(10f);
        float h = line * 3f + Mathf.Max(count, 1) * rowH + PixelGUI.Px(4f);
        float x = (Screen.width - w) * 0.5f;
        float y = Screen.height * 0.18f;

        PixelGUI.Panel(new Rect(x - pad, y - pad, w + pad * 2f, h + pad * 2f));
        GUI.Label(new Rect(x, y, w, line), "Multiplayer Lobby", _title);
        y += line;
        GUI.Label(new Rect(x, y, w, line), $"Waiting for players — {ready}/{count} ready", PixelGUI.Data);
        y += line;

        for (int i = 0; i < count; i++)
        {
            var p = players[i];
            if (p == null) continue;

            string num = p.Number > 0 ? $"#{p.Number}" : "";
            string label = string.IsNullOrEmpty(p.DisplayLabel) ? "Player" : p.DisplayLabel;
            string status = p.IsReadyFlag ? "Ready" : "Waiting";
            var prevCol = GUI.color;
            GUI.color = p.IsReadyFlag ? new Color(0.4f, 1f, 0.4f) : new Color(1f, 1f, 1f, 0.7f);
            GUI.Label(new Rect(x, y, w - btnW, rowH), $"{num,-4} {label}", PixelGUI.Data);
            GUI.color = prevCol;

            if (p.IsLocalPlayer)
            {
                if (PixelGUI.Button(new Rect(x + w - btnW, y, btnW, PixelGUI.MenuButtonH), p.IsReadyFlag ? "Unready" : "Ready"))
                    p.ToggleReadyLocal();
            }
            else
            {
                GUI.Label(new Rect(x + w - btnW, y, btnW, rowH), status, PixelGUI.Data);
            }
            y += rowH;
        }

        y += PixelGUI.Px(4f);
        string footer = count < MinPlayers
            ? $"Need at least {MinPlayers} players to start"
            : (ready == count ? "All ready — starting…" : "Waiting for everyone to ready up…");
        GUI.Label(new Rect(x, y, w, line), footer, _title);
    }
}
