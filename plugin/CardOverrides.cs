using System;
using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using EngineCard = SabberStoneCore.Model.Card;

// The player's own card edits (the card editor): cost, attack, health and the numbers in a card's description.
//
// Every match copies a card's printed values into its entities when it builds them, so one edit on the shared definition
// ([Card.ApplyUserOverride]) reaches the player's decks, the NPC's decks, Arena drafts, shop recipes and the random pools
// alike. Nothing here changes a card's script: the effect stays the shipped one, and only the numbers it reads change.
//
// This file is client-free (the engine and the .NET base library only) so the public suites can compile it: the client
// side of the feature (the EntityDef numbers in the Collection) is hooked in through ClientChanged, which the plugin sets.
internal static class CardOverrides
{
    private static readonly List<LocalCardOverride> rows = new List<LocalCardOverride>();
    private static readonly Dictionary<string, LocalCardOverride> byId = new Dictionary<string, LocalCardOverride>(StringComparer.Ordinal);

    /// <summary>Called (string cardId) once a card's edit reached the engine, so the client's own numbers can follow.</summary>
    internal static Action<string> ClientChanged;

    /// <summary>The edits of the loaded save, in insertion order. Do not mutate: use Set, SetText and Reset.</summary>
    internal static IReadOnlyList<LocalCardOverride> Rows => rows;

    internal static bool Any => rows.Count != 0;

    /// <summary>Replaces every edit with the save's (an empty or null list clears them) and applies them to the engine.</summary>
    internal static void Load(IEnumerable<LocalCardOverride> saved)
    {
        // The client side is reset for every card the previous save edited, then written again below: a card dropped from
        // the save must not keep showing the old numbers.
        ResetAll();
        foreach (var row in saved ?? Enumerable.Empty<LocalCardOverride>())
        {
            var clean = Clean(row);
            if (clean == null) continue;
            // A hand-edited save can name the same card twice: the last row wins and the file stays one row per card.
            if (byId.TryGetValue(clean.Id, out var duplicate)) rows.Remove(duplicate);
            byId[clean.Id] = clean;
            rows.Add(clean);
        }
        ApplyAll();
        foreach (var row in rows) ClientChanged?.Invoke(row.Id);
    }

    /// <summary>The edits as the profile stores them: fresh copies, so a later edit cannot mutate a saved value.</summary>
    internal static List<LocalCardOverride> Snapshot() => rows.Select(Copy).ToList();

    internal static bool TryGet(string cardId, out LocalCardOverride row) =>
        cardId != null && byId.TryGetValue(cardId, out row) && row != null;

    /// <summary>The player's own description text for a card, or null while it keeps the shipped one.</summary>
    internal static string Text(string cardId) =>
        cardId != null && byId.TryGetValue(cardId, out var row) ? row.Text : null;

    /// <summary>Applies every edit to the card definitions. Idempotent; safe to call before each match.</summary>
    internal static void ApplyAll()
    {
        foreach (var row in rows) Apply(row);
    }

    /// <summary>
    /// Sets a card's numbers. A null member keeps what the row already had (so the editor can change one value at a time);
    /// passing all three null on a card with no text deletes the row. Returns false when the card is unknown here.
    /// </summary>
    internal static bool Set(string cardId, int? cost, int? attack, int? health)
    {
        var card = Card(cardId);
        if (card == null) return false;
        bool stats = card.Type == CardType.MINION || card.Type == CardType.WEAPON || card.Type == CardType.LOCATION;
        var row = byId.TryGetValue(cardId, out var found) ? found : null;
        if (row == null)
        {
            if (cost == null && attack == null && health == null) return true;
            row = new LocalCardOverride { Id = cardId };
            byId[cardId] = row;
            rows.Add(row);
        }
        // A value set back to the shipped one is not an edit: the row drops it (and disappears with its last member), so a
        // save only ever holds real differences.
        if (cost.HasValue) row.Cost = cost.Value == card.PrintedCost ? (int?)null : CardEditorModel.Cost(cost.Value);
        if (stats && attack.HasValue) row.Attack = attack.Value == card.PrintedAttack ? (int?)null : CardEditorModel.Attack(attack.Value);
        if (stats && health.HasValue) row.Health = health.Value == card.PrintedHealth ? (int?)null : CardEditorModel.Health(health.Value);
        card.ClearUserOverride();
        if (row.Cost == null && row.Attack == null && row.Health == null && row.Text == null) Remove(cardId);
        else card.ApplyUserOverride(row.Cost, row.Attack, row.Health);
        ClientChanged?.Invoke(cardId);
        return true;
    }

    /// <summary>
    /// Stores the player's own description text for a card. The text is presentation only: the engine keeps the shipped
    /// text, which its spell-damage and card-text logic reads. Null or whitespace restores the shipped text.
    /// </summary>
    internal static bool SetText(string cardId, string text)
    {
        if (Card(cardId) == null) return false;
        bool blank = string.IsNullOrWhiteSpace(text);
        var row = byId.TryGetValue(cardId, out var found) ? found : null;
        if (blank)
        {
            if (row == null) return true;
            row.Text = null;
        }
        else
        {
            if (row == null)
            {
                row = new LocalCardOverride { Id = cardId };
                byId[cardId] = row;
                rows.Add(row);
            }
            row.Text = CardEditorModel.CleanText(text);
        }
        if (row.Cost == null && row.Attack == null && row.Health == null && row.Text == null) Remove(cardId);
        return true;
    }

    /// <summary>Restores one card's shipped values and text, in the engine and on the client.</summary>
    internal static void Reset(string cardId)
    {
        Remove(cardId);
        Card(cardId)?.ClearUserOverride();
        ClientChanged?.Invoke(cardId);
    }

    /// <summary>Restores every card, in the engine and on the client.</summary>
    internal static void ResetAll()
    {
        var touched = rows.Select(row => row.Id).ToList();
        rows.Clear();
        byId.Clear();
        foreach (var card in Cards.All)
        {
            if (card != null && card.HasUserOverride) card.ClearUserOverride();
        }
        foreach (string id in touched) ClientChanged?.Invoke(id);
    }

    /// <summary>The values a match plays with: the edit where it exists, the shipped value otherwise.</summary>
    internal static void Effective(string cardId, out int cost, out int attack, out int health, out bool edited)
    {
        var card = Card(cardId);
        edited = card != null && card.HasUserOverride;
        if (card == null) { cost = attack = health = 0; return; }
        cost = card.Cost;
        attack = card.ATK;
        health = card.Type == CardType.WEAPON
            ? (card.Tags.TryGetValue(GameTag.DURABILITY, out int durability) ? durability : 0)
            : card.Health;
    }

    private static void Apply(LocalCardOverride row)
    {
        var card = Card(row.Id);
        if (card == null) return;
        card.ApplyUserOverride(row.Cost, row.Attack, row.Health);
    }

    private static void Remove(string cardId)
    {
        if (cardId == null) return;
        if (byId.TryGetValue(cardId, out var row))
        {
            byId.Remove(cardId);
            rows.Remove(row);
        }
    }

    private static EngineCard Card(string cardId)
    {
        if (string.IsNullOrEmpty(cardId)) return null;
        try { return Cards.FromId(cardId); }
        catch (KeyNotFoundException) { return null; }
    }

    // A saved row that names a card this build does not have is dropped: a card file that changed between versions must
    // never stop a save from loading. Numbers are clamped here too, so an edited save cannot reach a match unvalidated.
    private static LocalCardOverride Clean(LocalCardOverride row)
    {
        if (row == null || string.IsNullOrEmpty(row.Id)) return null;
        var card = Card(row.Id);
        if (card == null) return null;
        bool stats = card.Type == CardType.MINION || card.Type == CardType.WEAPON || card.Type == CardType.LOCATION;
        var clean = new LocalCardOverride { Id = row.Id };
        if (row.Cost.HasValue) clean.Cost = CardEditorModel.Cost(row.Cost.Value);
        if (stats && row.Attack.HasValue) clean.Attack = CardEditorModel.Attack(row.Attack.Value);
        if (stats && row.Health.HasValue) clean.Health = CardEditorModel.Health(row.Health.Value);
        clean.Text = CardEditorModel.CleanText(row.Text);
        if (clean.Cost == null && clean.Attack == null && clean.Health == null && clean.Text == null) return null;
        return clean;
    }

    private static LocalCardOverride Copy(LocalCardOverride row) =>
        new LocalCardOverride { Id = row.Id, Cost = row.Cost, Attack = row.Attack, Health = row.Health, Text = row.Text };

}

// One line of the save's card edits. Nullable members are omitted from the XML (the *Specified pattern), so a save with no
// edits stays byte-identical and an older build reads it without noticing the element.
public sealed class LocalCardOverride
{
    public string Id;
    public int? Cost;
    public bool CostSpecified => Cost.HasValue;
    public int? Attack;
    public bool AttackSpecified => Attack.HasValue;
    public int? Health;
    public bool HealthSpecified => Health.HasValue;
    public string Text;
    public bool ShouldSerializeText() => !string.IsNullOrEmpty(Text);
}
