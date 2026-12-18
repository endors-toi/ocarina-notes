namespace OcarinaNotes;

public enum FigureGain { Start, Story, Quests, Price }

public enum CardSuit { Masks, Start, Story, Quests, Bought }

public sealed record Figure(int Model, string Game, string Title, string Subtitle, string Sigil, string Id, FigureGain Gain, int Amount, string Story = "")
{
    public byte[] IdBytes => Convert.FromHexString(Id);

    public bool Limited => Model is not (FigureTable.FairyKid or FigureTable.Princess);

    public CardSuit Suit => !Limited ? CardSuit.Masks : Gain switch
    {
        FigureGain.Start => CardSuit.Start,
        FigureGain.Story => CardSuit.Story,
        FigureGain.Quests => CardSuit.Quests,
        _ => CardSuit.Bought
    };

    public string Name => (Subtitle.Length > 0 ? $"{Title}, {Subtitle}" : Title) + $" · {Game}";

    public string HowToGet(bool free) => Gain switch
    {
        FigureGain.Start => Story.Length > 0 ? $"After {Story}" : "Yours from the start",
        FigureGain.Story => $"After {Story}",
        FigureGain.Quests => $"Complete {Amount} Gossip Quests",
        _ => Prices.Rupees(Amount, free)
    };
}

public static class FigureTable
{
    public const int FairyKid = 1277;
    public const int Princess = 1279;
    public const int First = 843;

    const string Ocarina = "Ocarina of Time";
    const string Smash = "Super Smash Bros.";
    const string Tears = "Tears of the Kingdom";
    const string Wild = "Breath of the Wild";

    public static readonly CardSuit[] Suits = { CardSuit.Start, CardSuit.Masks, CardSuit.Story, CardSuit.Quests, CardSuit.Bought };

    public static readonly Figure[] All =
    {
        new(843, Ocarina, "Link", "", "Item_Ocarina_Time", "01000000034b0902", FigureGain.Start, 0, "stepping into Hyrule Field"),
        new(1277, Ocarina, "Young Link", "", "Armor_Child_Mask_Amiibo0", "0100000004fd0902", FigureGain.Story, 200, "the Kokiri's Emerald"),
        new(1279, Ocarina, "Young Zelda", "", "Armor_Child_Mask_Amiibo1", "0101000004ff0902", FigureGain.Story, 203, "meeting Princess Zelda"),
        new(856, Wild, "Daruk", "", "Armor_Adult_Goron", "0105000003580902", FigureGain.Story, 205, "the Goron's Ruby"),
        new(892, Smash, "Young Link", "", "Item_Ocarina_Fairy", "01000000037c0002", FigureGain.Story, 206, "the Zora's Sapphire"),
        new(854, Wild, "Zelda", "", "Item_Arrow_Light", "0101000003560902", FigureGain.Story, 204, "the Light Medallion"),
        new(23, Smash, "Sheik", "", "Item_DekuNut", "0101010000170002", FigureGain.Story, 201, "the Forest Medallion"),
        new(27, Smash, "Ganondorf", "", "Item_DinFire", "01020100001b0002", FigureGain.Story, 209, "the Fire Medallion"),
        new(858, Wild, "Mipha", "", "Armor_Adult_Zora", "01070000035a0902", FigureGain.Story, 210, "the Water Medallion"),
        new(853, Wild, "Guardian", "", "Item_AgonyStone", "0140000003550902", FigureGain.Story, 211, "the Shadow Medallion"),
        new(857, Wild, "Urbosa", "", "Armor_Child_Mask_Gerudo", "0106000003590902", FigureGain.Story, 212, "the Spirit Medallion"),
        new(847, "The Legend of Zelda", "8-Bit Link", "", "Weapon_Sword_Kokiri", "01000000034f0902", FigureGain.Quests, 10),
        new(844, "Majora's Mask", "Link", "", "Armor_Child_Mask_Keaton", "01000000034c0902", FigureGain.Quests, 20),
        new(848, "The Wind Waker", "Toon Link", "", "Item_Boomerang", "0100010003500902", FigureGain.Quests, 30),
        new(850, "The Wind Waker", "Toon Zelda", "", "Item_Scale_Gold", "0101000003520902", FigureGain.Quests, 40),
        new(845, "Twilight Princess", "Link", "", "Item_Hookshot", "01000000034d0902", FigureGain.Quests, 50),
        new(591, "Twilight Princess", "Midna & Wolf Link", "", "Item_Bottle_Poe", "01030000024f0902", FigureGain.Quests, 60),
        new(846, "Skyward Sword", "Link", "", "Weapon_Shield_Hylian", "01000000034e0902", FigureGain.Quests, 70),
        new(1044, "Skyward Sword", "Zelda & Loftwing", "", "Item_Bottle_Fairy", "0101030004140902", FigureGain.Quests, 80),
        new(921, "Link's Awakening", "Link", "", "Item_WeirdEgg", "0100000003990902", FigureGain.Quests, 90),
        new(4, Smash, "Link", "", "Weapon_Sword_Master", "0100000000040002", FigureGain.Price, 100),
        new(14, Smash, "Zelda", "", "Item_NayruLove", "01010000000e0002", FigureGain.Price, 100),
        new(1048, Tears, "Link", "", "Item_BrokenSword", "0100000004180902", FigureGain.Price, 250),
        new(1049, Tears, "Zelda", "", "Item_ZeldaLetter", "0101000004190902", FigureGain.Price, 250),
        new(1050, Tears, "Ganondorf", "", "Item_Token_Gerudo", "01020100041a0902", FigureGain.Price, 250),
        new(851, Wild, "Link", "Archer", "Weapon_Range_Bow", "0100000003530902", FigureGain.Price, 200),
        new(852, Wild, "Link", "Rider", "Land_Gerudo_HorsebackArcheryTarget_A_01", "0100000003540902", FigureGain.Price, 200),
        new(859, Wild, "Revali", "", "Item_Arrow_Normal", "01080000035b0902", FigureGain.Price, 200),
        new(860, Wild, "Bokoblin", "", "Item_DekuStick", "01410000035c0902", FigureGain.Price, 200),
        new(22, Smash, "Toon Link", "", "Item_Bomb", "0100010000160002", FigureGain.Price, 100),
    };

    public static readonly int[] Tracked =
    {
        4, 14, 22, 23, 27, 591, 843, 844, 845, 846, 847, 848, 850, 851, 852, 853, 854, 856, 857, 858, 859, 860, 892, 921,
        1044, 1048, 1049, 1050, 1187, 1188, 1189, 1190, 1277, 1279
    };

    public static Figure? Find(int model) => All.FirstOrDefault(f => f.Model == model);

    public static IEnumerable<Figure> InSuit(CardSuit suit) => All.Where(f => f.Suit == suit);
}
