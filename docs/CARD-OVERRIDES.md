# The card editor

SoloStone can play a card with your own printed values: its **cost**, a minion's **attack and health** (a weapon's
durability) and the **numbers in its description**. The change lives in the open save, applies to the **engine's card
definitions**, and therefore to everything that reads them: your decks, the NPC's decks, Arena drafts, shop recipes and
the random-generation pools. It changes no card script: the effect is the shipped one, only the numbers it reads change.

This is a single-player feature. Nothing validates it against cheating: a save you edit is your save.

## Open it

Press **F2** outside a match (the Collection, the hub, anywhere with a save open). The panel opens on the card the
Collection is showing when the client can name it; otherwise on the list's first card.

| Key | Does |
|---|---|
| `F2` | Open, and close (closing saves) |
| `Tab` / `Shift+Tab` | Next / previous field: Cost, Attack, Health, Text |
| `Up` / `Down` | Previous / next card (`Shift` skips five) |
| `PageUp` / `PageDown` | Jump ten cards |
| `Left` / `Right` | Change the field (`Shift` = five). In Text, change the selected number |
| `Up` / `Down` in Text | Pick which number in the description |
| `R` / `Shift+R` | Reset this field / the whole card |
| `C` | Cycle the class filter |
| `Enter` | Save and close |

The editor is keyboard-only on purpose: it is drawn over the native screen, whose buttons read the mouse through the
game's own input, so a clickable overlay would also click whatever is behind it.

## What it does not change

- **A card's effect.** Text is presentation: the engine keeps the shipped text, which its spell-damage and card-text
  logic reads. A number you change in the text changes what the card *says* (in every language — your text wins over
  every translation), not what it does. Changing damage means changing the card script, not this panel.
- **`facts/`.** The card file is untouched; `facts-drift` and the goldens keep their meaning.
- **The random cost buckets.** "Summon a random N-cost minion" still draws from the shipped cost of each card
  (`LegacyGenerationV1`): an edited cost moves a card in a deck, not between those frozen buckets.
- **Deck legality checks the client owns.** Odd/even and similar rules follow the edited cost, because the engine reads
  the edited definition; the native client may disagree in its own deck warnings.

## Where it is stored

In the save, as an optional `<CardOverrides>` element written only when at least one card is edited: a save with no edits
keeps its bytes, and an older build ignores the element. There is no version bump. A row naming a card this build does not
have is dropped when the save loads.

Values are clamped on the way in and on the way out (cost 0–99, attack 0–999, health 1–999, text 512 characters), so an
edited save cannot put an impossible number into a match.

## Limits

- **The Collection's own numbers** come from the client's card definitions, not from SoloStone. The plugin writes the
  edited values there when it can resolve that storage; when it cannot, one warning is logged and a match still plays the
  edited numbers while the Collection keeps the shipped ones.
- **A running match keeps the values it began with**: entities copy the definition when they are created. Edit between
  matches.
- **Saving happens when the panel closes** (or at the next save). A crash with the panel open loses the last edit.
