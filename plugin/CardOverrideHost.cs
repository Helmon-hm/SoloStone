using System;
using BepInEx.Logging;

// Binds the player's card edits to the open save and keeps the two consumers in step: the engine's card definitions (what a
// match plays) and the client's own definitions (what the Collection shows). Called once per frame from OfflineProbe: a
// different open save loads its own edits, and the first frame after the save opens applies them.
internal static class CardOverrideHost
{
    private static ManualLogSource log;
    private static LocalProfile bound;

    internal static LocalProfile Profile => bound;

    internal static void Initialize(ManualLogSource logger)
    {
        log = logger;
        ClientCardDefStats.Initialize(logger);
        CardOverrides.ClientChanged = Sync;
        // The Collection, the deck list and a match all draw a card's text through LocalNativeText: one hook serves them all.
        LocalNativeText.UserTextOverride = CardOverrides.Text;
    }

    internal static void Tick()
    {
        var profile = LocalLadder.Profile;
        if (ReferenceEquals(profile, bound)) return;
        bound = profile;
        try { CardOverrides.Load(profile?.CardEdits); }
        catch (Exception error) { log?.LogWarning("CARD_EDITOR load failed: " + error.Message); }
    }

    /// <summary>Writes the edits into the open save. The editor calls it when its session ends; a failed write keeps them live for this session.</summary>
    internal static void Save()
    {
        if (bound == null) return;
        try { bound.SaveCardEdits(CardOverrides.Snapshot()); }
        catch (Exception error) { log?.LogWarning("CARD_EDITOR save failed: " + error.Message); }
    }

    private static void Sync(string cardId)
    {
        try
        {
            if (CardOverrides.TryGet(cardId, out var row))
                ClientCardDefStats.Apply(cardId, row.Cost, row.Attack, row.Health);
            else
                ClientCardDefStats.Reset(cardId);
        }
        catch (Exception error) { log?.LogWarning("CARD_EDITOR display sync failed: " + error.Message); }
    }
}
