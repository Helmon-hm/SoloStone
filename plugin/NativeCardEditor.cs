using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using UnityEngine;
using EngineCard = SabberStoneCore.Model.Card;

// The card editor: the player's own numbers for a card, changed in game and played everywhere afterwards (CardOverrides).
//
// Opened with F2 outside a match. Keyboard only, on purpose: the panel sits over the native Collection, whose buttons read the
// mouse through the game's own input, so a clickable IMGUI panel would also click whatever is behind it. Keys while open:
//   F2 close and save            Tab / Shift+Tab next / previous field
//   Up / Down previous / next card      Left / Right change the field (Shift = by five)
//   PageUp / PageDown jump ten cards    R reset this field, Shift+R reset the whole card
//   C cycle the class filter            Enter save and close
//   In the Text field, Up / Down pick which number in the description Left / Right changes; the marks around it stay.
// The card shown is the one the Collection is showing when the editor opens (CraftingManager's shown card), else the list's
// current pick. Every value goes through CardEditorModel's clamps; nothing here can write an impossible card.
internal static class NativeCardEditor
{
    private static readonly string[] Filters = new[] { "All" }.Concat(Enum.GetNames(typeof(CardClass))).ToArray();
    private const string SpellDamageSuffix = " @spelldmg";

    private static ManualLogSource log;
    private static bool open, failed, loaded;
    private static List<EngineCard> cards = new List<EngineCard>();
    private static int index, field, token, filter;
    private static GUIStyle title, body, hint, chosen;
    private static int styleHeight;

    internal static bool Open => open;

    internal static void Initialize(ManualLogSource logger) { log = logger; }

    // Called from OfflineProbe.Update, once per frame.
    internal static void Tick()
    {
        if (log == null || failed) return;
        try
        {
            if (Input.GetKeyDown(KeyCode.F2)) Toggle();
            if (open) Step();
        }
        catch (Exception error)
        {
            failed = true;
            log?.LogWarning("CARD_EDITOR disabled for the session: " + error.GetType().Name + ": " + error.Message);
        }
    }

    private static void Toggle()
    {
        if (open) { Close(); return; }
        if (NativeProfileSelector.InMatch || LocalLadder.Profile == null) return;
        if (!loaded) { filter = 0; Rebuild(); loaded = true; }
        open = true;
        SelectShownCard();
    }

    private static void Close()
    {
        open = false;
        CardOverrideHost.Save();
    }

    // The Collection's current card, when the client can name it: the editor opens on what the player is looking at.
    private static void SelectShownCard()
    {
        try
        {
            string id = NativeClientApi.ShownCardId();
            if (id == null) return;
            int at = cards.FindIndex(card => card.Id == id);
            if (at >= 0) { index = at; return; }
            string conformed = NativeMatch.TransportCardId(id);
            at = cards.FindIndex(card => card.Id == conformed);
            if (at >= 0) index = at;
        }
        catch (Exception error) { log?.LogInfo("CARD_EDITOR shown card unavailable: " + error.Message); }
    }

    private static void Step()
    {
        var card = Current;
        if (card == null) return;
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (Input.GetKeyDown(KeyCode.Tab))
        {
            field = (field + (shift ? 3 : 1)) % 4;
            token = 0;
        }
        if (Input.GetKeyDown(KeyCode.C)) { filter = (filter + 1) % Filters.Length; Rebuild(); }
        // In the text field the arrows pick a number; everywhere else they pick a card.
        bool text = field == 3;
        if (Input.GetKeyDown(KeyCode.UpArrow)) { if (text) MoveToken(-1); else Move(shift ? -5 : -1); }
        if (Input.GetKeyDown(KeyCode.DownArrow)) { if (text) MoveToken(1); else Move(shift ? 5 : 1); }
        if (!text && Input.GetKeyDown(KeyCode.PageUp)) Move(-10);
        if (!text && Input.GetKeyDown(KeyCode.PageDown)) Move(10);
        int step = shift ? 5 : 1;
        if (Input.GetKeyDown(KeyCode.LeftArrow)) Change(-(text ? 1 : step));
        if (Input.GetKeyDown(KeyCode.RightArrow)) Change(text ? 1 : step);
        if (Input.GetKeyDown(KeyCode.R)) Reset();
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Close();
    }

    private static void Move(int delta)
    {
        if (cards.Count == 0) return;
        index = Mathf.Clamp(index + delta, 0, cards.Count - 1);
        token = 0;
    }

    private static void MoveToken(int delta)
    {
        int count = CardEditorModel.Numbers(Text(Current)).Count;
        if (count == 0) return;
        token = Mathf.Clamp(token + Math.Sign(delta), 0, count - 1);
    }

    private static void Change(int delta)
    {
        var card = Current;
        if (card == null) return;
        CardOverrides.Effective(card.Id, out int cost, out int attack, out int health, out _);
        switch (field)
        {
            case 0: CardOverrides.Set(card.Id, CardEditorModel.Step(cost, delta, CardEditorModel.MinCost, CardEditorModel.MaxCost), null, null); break;
            case 1: CardOverrides.Set(card.Id, null, CardEditorModel.Step(attack, delta, CardEditorModel.MinAttack, CardEditorModel.MaxAttack), null); break;
            case 2: CardOverrides.Set(card.Id, null, null, CardEditorModel.Step(health, delta, CardEditorModel.MinHealth, CardEditorModel.MaxHealth)); break;
            default:
            {
                var numbers = CardEditorModel.Numbers(Text(card));
                if (numbers.Count == 0) break;
                token = Mathf.Clamp(token, 0, numbers.Count - 1);
                CardOverrides.SetText(card.Id, CardEditorModel.Replace(Text(card), token, Math.Max(0, numbers[token].Value + delta)));
                break;
            }
        }
    }

    private static void Reset()
    {
        var card = Current;
        if (card == null) return;
        bool all = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (all) { CardOverrides.Reset(card.Id); token = 0; return; }
        switch (field)
        {
            case 0: CardOverrides.Set(card.Id, card.PrintedCost, null, null); break;
            case 1: CardOverrides.Set(card.Id, null, card.PrintedAttack, null); break;
            case 2: CardOverrides.Set(card.Id, null, null, card.PrintedHealth); break;
            default: CardOverrides.SetText(card.Id, null); token = 0; break;
        }
    }

    private static EngineCard Current => cards.Count == 0 ? null : cards[Mathf.Clamp(index, 0, cards.Count - 1)];

    private static void Rebuild()
    {
        string wanted = Filters[filter];
        try
        {
            cards = Cards.All
                .Where(card => card != null && card.Collectible && card.Implemented)
                .Where(card => wanted == "All" || card.Class.ToString() == wanted)
                .OrderBy(card => card.Cost)
                .ThenBy(card => card.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception error)
        {
            cards = new List<EngineCard>();
            log?.LogWarning("CARD_EDITOR card list failed: " + error.Message);
        }
        index = 0;
        token = 0;
    }

    private static string ShippedText(EngineCard card)
    {
        string text = card?.Text;
        if (text != null && text.EndsWith(SpellDamageSuffix, StringComparison.Ordinal))
            text = text.Substring(0, text.Length - SpellDamageSuffix.Length);
        return text ?? "";
    }

    private static string Text(EngineCard card) => card == null ? "" : CardOverrides.Text(card.Id) ?? ShippedText(card);

    // ---- drawing ---------------------------------------------------------------------------------------------------
    // Called from OfflineProbe.OnGUI. Keyboard only: nothing here takes a click, so the native screen behind stays usable.
    internal static void Draw()
    {
        if (!open || failed || Event.current.type != EventType.Repaint) return;
        try
        {
            int height = Mathf.Max(240, Screen.height);
            int size = Mathf.Clamp(Mathf.RoundToInt(height / 62f), 11, 22);
            if (body == null || styleHeight != size)
            {
                title = new GUIStyle(GUI.skin.label) { fontSize = size + 2, fontStyle = FontStyle.Bold };
                body = new GUIStyle(GUI.skin.label) { fontSize = size };
                hint = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(9, size - 2) };
                chosen = new GUIStyle(body) { fontStyle = FontStyle.Bold };
                foreach (var style in new[] { title, body, hint, chosen })
                {
                    style.normal.textColor = new Color(1f, .93f, .80f, .98f);
                    style.wordWrap = false;
                }
                styleHeight = size;
            }
            var card = Current;
            float width = Mathf.Min(Screen.width * .72f, 900f * height / 720f);
            float boxHeight = Mathf.Min(Screen.height * .70f, 420f * height / 720f);
            var panel = new Rect((Screen.width - width) / 2f, (Screen.height - boxHeight) / 2f, width, boxHeight);
            GUI.color = new Color(0f, 0f, 0f, .82f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = new Color(.12f, .10f, .08f, .96f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = Color.white;
            float x = panel.x + size * 1.2f, y = panel.y + size * .9f, line = size * 1.55f;
            GUI.Label(new Rect(x, y, panel.width, line), LocalUiText.Get("cardEditor.title", "Card Editor"), title); y += line * 1.1f;
            if (card == null)
            {
                GUI.Label(new Rect(x, y, panel.width, line), LocalUiText.Get("cardEditor.empty", "No card to edit."), body);
                return;
            }
            CardOverrides.Effective(card.Id, out int cost, out int attack, out int health, out bool edited);
            GUI.Label(new Rect(x, y, panel.width, line), card.Name + "  (" + card.Id + ")", body); y += line;
            GUI.Label(new Rect(x, y, panel.width, line), FilterLine(), hint); y += line;
            y += DrawField(x, y, line, panel.width, 0, LocalUiText.Get("cardEditor.cost", "Cost"), cost.ToString(), false, edited);
            bool stats = card.Type == CardType.MINION || card.Type == CardType.WEAPON || card.Type == CardType.LOCATION;
            if (stats)
            {
                y += DrawField(x, y, line, panel.width, 1, LocalUiText.Get("cardEditor.attack", "Attack"), attack.ToString(), false, edited);
                y += DrawField(x, y, line, panel.width, 2, card.Type == CardType.WEAPON ? LocalUiText.Get("cardEditor.durability", "Durability") : LocalUiText.Get("cardEditor.health", "Health"), health.ToString(), false, edited);
            }
            else
            {
                y += line;
                y += line;
            }
            y += DrawField(x, y, line, panel.width, 3, LocalUiText.Get("cardEditor.text", "Text"), Text(card), true, edited);
            y += line * .4f;
            GUI.Label(new Rect(x, y, panel.width, line * 2.2f),
                LocalUiText.Get("cardEditor.keys", "F2 close   Tab field   Up/Down card   Left/Right change   R reset   Shift+R card   C class   Enter save"),
                hint);
        }
        catch (Exception error)
        {
            failed = true;
            log?.LogWarning("CARD_EDITOR panel disabled for the session: " + error.Message);
        }
    }

    private static float DrawField(float x, float y, float line, float width, int which, string label, string value, bool text, bool edited)
    {
        string marker = field == which ? "> " : "  ";
        string shown = text ? (value.Length > 72 ? value.Substring(0, 69) + "..." : value) : value;
        var style = field == which ? chosen : body;
        GUI.Label(new Rect(x, y, width, line), marker + label + ": " + shown, style);
        if (field == which && text)
        {
            var numbers = CardEditorModel.Numbers(value);
            if (numbers.Count != 0)
            {
                int at = Mathf.Clamp(token, 0, numbers.Count - 1);
                GUI.Label(new Rect(x + line, y + line * .72f, width - line, line * .8f),
                    LocalUiText.Get("cardEditor.number", "number") + " " + (at + 1) + "/" + numbers.Count + " = " + numbers[at].Value, hint);
                return line * 1.7f;
            }
        }
        return line;
    }

    private static string FilterLine() => LocalUiText.Get("cardEditor.position", "Card") + " " + (index + 1) + "/" + cards.Count
        + "   " + LocalUiText.Get("cardEditor.class", "Class") + ": " + Filters[filter];
}
