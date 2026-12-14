using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

// ---- the engine's own override: printed values, tags, clamping, weapons -------------------------------------------
var yeti = Cards.FromId("CS2_182");
Check(yeti.Cost == 4 && yeti.ATK == 4 && yeti.Health == 5, "shipped Yeti is 4/4/5");

yeti.ApplyUserOverride(1, 7, 9);
Check(yeti.Cost == 1 && yeti.ATK == 7 && yeti.Health == 9, "override reaches the properties");
Check(yeti.Tags[GameTag.COST] == 1 && yeti.Tags[GameTag.ATK] == 7 && yeti.Tags[GameTag.HEALTH] == 9,
    "override reaches the tags an entity copies");
Check(yeti.HasUserOverride && yeti.PrintedCost == 4 && yeti.PrintedAttack == 4 && yeti.PrintedHealth == 5,
    "the shipped values stay readable while an edit is applied");

yeti.ApplyUserOverride(-5, -5, 0);
Check(yeti.Cost == 0 && yeti.ATK == 0 && yeti.Health == 1, "values are clamped to the editor's range");

yeti.ClearUserOverride();
Check(yeti.Cost == 4 && yeti.ATK == 4 && yeti.Health == 5 && !yeti.HasUserOverride, "clear restores the shipped card");
Check(yeti.Tags[GameTag.COST] == 4 && yeti.Tags[GameTag.ATK] == 4 && yeti.Tags[GameTag.HEALTH] == 5,
    "clear restores the tags too");

var axe = Cards.FromId("CS2_106");
Check(axe.Type == CardType.WEAPON, "fixture is a weapon");
int shippedDurability = axe.Tags[GameTag.DURABILITY];
axe.ApplyUserOverride(null, 5, 4);
Check(axe.ATK == 5 && axe.Tags[GameTag.DURABILITY] == 4, "a weapon's health member is its durability");
Check(!axe.Tags.ContainsKey(GameTag.HEALTH), "a weapon's health tag is not rewritten with durability");
axe.ClearUserOverride();
Check(axe.ATK == 3 && axe.Tags[GameTag.DURABILITY] == shippedDurability, "weapon clear restores attack and durability");

var hero = Cards.FromId("HERO_08");
Check(hero.Type == CardType.HERO, "fixture is a hero");
int heroAttack = hero.ATK;
hero.ApplyUserOverride(2, 50, 50);
Check(hero.Cost == 2 && hero.ATK == heroAttack, "a hero's cost can change; its printed stats cannot");
hero.ClearUserOverride();

// ---- the plugin store: rows, equality with the shipped value, load and reset --------------------------------------
CardOverrides.ResetAll();
Check(!CardOverrides.Any, "an empty store has no rows");
Check(CardOverrides.Set("CS2_182", 1, null, null), "setting a cost");
Check(Cards.FromId("CS2_182").Cost == 1, "the store applies to the definition at once");
CardOverrides.Effective("CS2_182", out int effectiveCost, out int effectiveAttack, out int effectiveHealth, out bool edited);
Check(effectiveCost == 1 && effectiveAttack == 4 && effectiveHealth == 5 && edited, "Effective reports the played values");

var snapshot = CardOverrides.Snapshot();
Check(snapshot.Count == 1 && snapshot[0].Cost == 1 && snapshot[0].Attack == null && snapshot[0].Health == null,
    "a snapshot holds exactly the edited members");
snapshot[0].Cost = 50;
Check(CardOverrides.Snapshot()[0].Cost == 1, "a snapshot is a copy, not the live row");

CardOverrides.Set("CS2_182", 4, null, null);
Check(!CardOverrides.Any, "setting a value back to the shipped one removes the edit");
Check(Cards.FromId("CS2_182").Cost == 4 && !Cards.FromId("CS2_182").HasUserOverride, "and restores the definition");

CardOverrides.Load(new[]
{
    new LocalCardOverride { Id = "NOT_A_CARD", Cost = 1 },
    new LocalCardOverride { Id = "CS2_182", Attack = 6 },
});
Check(CardOverrides.Rows.Count == 1 && CardOverrides.Rows[0].Id == "CS2_182", "a row for an unknown card is dropped");
Check(Cards.FromId("CS2_182").ATK == 6, "a loaded row is applied");

CardOverrides.Load(null);
Check(!CardOverrides.Any && Cards.FromId("CS2_182").ATK == 4, "loading nothing clears every edit");

// ---- the description text ----------------------------------------------------------------------------------------
Check(CardOverrides.SetText("CS2_029", "Deal $9 damage."), "storing a description");
Check(CardOverrides.Text("CS2_029") == "Deal $9 damage.", "the stored text comes back");
Check(CardOverrides.SetText("CS2_029", "   ") && CardOverrides.Text("CS2_029") == null, "blank text restores the shipped one");
Check(CardOverrides.SetText("NOT_A_CARD", "x") == false, "an unknown card takes no text");
CardOverrides.ResetAll();

var numbers = CardEditorModel.Numbers("Deal $6 damage to 2 minions.");
Check(numbers.Count == 2 && numbers[0].Value == 6 && numbers[1].Value == 2, "every number in the text is found");
Check(CardEditorModel.Replace("Deal $6 damage to 2 minions.", 0, 11) == "Deal $11 damage to 2 minions.",
    "replacing a number keeps every mark around it");
Check(CardEditorModel.Replace("Deal $6 damage.", 9, 1) == "Deal $6 damage.", "an out-of-range index changes nothing");
Check(CardEditorModel.Cost(150) == 99 && CardEditorModel.Cost(-1) == 0, "cost clamp");
Check(CardEditorModel.Attack(-3) == 0 && CardEditorModel.Attack(5000) == 999, "attack clamp");
Check(CardEditorModel.Health(0) == 1 && CardEditorModel.Health(5000) == 999, "health clamp");
Check(CardEditorModel.CleanText("a\u0007b") == "ab", "control characters are stripped");
Check(CardEditorModel.CleanText("   ") == null, "blank text is no text");

// ---- the point of the feature: a match built from the edited definition plays the edited numbers ------------------
CardOverrides.Load(null);
CardOverrides.Set("CS2_182", 1, 7, 9);
var game = new Game(new GameConfig
{
    Player1HeroClass = CardClass.MAGE,
    Player2HeroClass = CardClass.MAGE,
    Player1Deck = Enumerable.Repeat(Cards.FromId("CS2_182"), 30).ToList(),
    Player2Deck = Enumerable.Repeat(Cards.FromId("CS2_182"), 30).ToList(),
    StartPlayer = 1,
    Shuffle = false,
    SkipMulligan = true,
    RandomSeed = 7,
    History = false,
    Logging = false,
});
var minion = (Minion)game.Player1.DeckZone.First();
Check(minion.Card.Id == "CS2_182", "fixture deck holds the edited card");
Check(minion.Cost == 1 && minion.Attack == 7 && minion.Health == 9, "an entity made from the edited definition plays it");
CardOverrides.ResetAll();
Check(Cards.FromId("CS2_182").Cost == 4 && Cards.FromId("CS2_182").ATK == 4 && Cards.FromId("CS2_182").Health == 5,
    "clearing the editor puts every definition back");

Console.WriteLine("card-overrides: all checks passed");
