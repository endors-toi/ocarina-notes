namespace OcarinaNotes;

public enum TabScreen { None = 0, Gossip = 1, Cards = 2, Quiz = 3, Map = 4 }

public static class TabLayout
{
    public const string Name = "OcarinaNotes_01";
    public const string Base = "Common/ChallengeMenu_01";
    public const string Category = "OcarinaNotes";
    const string NullSource = "Common/ChallengeMenu_01/N_Info_00";
    const string TitleSource = "Common/PaActorInfo_00/Pa_Name_00";
    const string CaptionSource = "Common/PaActorInfo_00/Pa_Caption_00";
    const string CellSource = "Common/PaItemMenu_00/Pa_ItemIcon_00";
    const string ButtonSource = "Common/GameOver_00/Pa_Button_00";
    const string PictureSource = "Common/PaCollectExpansionBtn_00/Pa_ReplaceIcon_00";
    const string LabelSource = "Common/PaMapWorld_00/Pa_DekuTree_00";
    const string CountSource = "Common/PaMapLocationBtn_00/Pa_HeartPiece_00";
    const string TreasureSource = "Common/PaMapIcon_00/Pa_Treasure_00";
    const string CollectSource = "Common/PaMapIcon_00/Pa_Collect_00";
    const string PlayerSource = "Common/PaMapIcon_00/Pa_Player_00";

    public const string TitleText = "T_Name_00";
    public const string CaptionText = "T_Caption_00";
    public const string ButtonText = "T_Btn_00";
    public const string CellIcon = "Pa_ReplaceIcon_00/P_ReplaceIcon_00";
    public const string PictureIcon = "P_ReplaceIcon_00";

    public static readonly IReadOnlyDictionary<TabScreen, string> Groups = new Dictionary<TabScreen, string>
    {
        [TabScreen.Gossip] = "N_Gossip_00",
        [TabScreen.Cards] = "N_Cards_00",
        [TabScreen.Quiz] = "N_Quiz_00",
        [TabScreen.Map] = "N_Map_00"
    };

    public const string GossipTitle = "Pa_GossipTitle_00";
    public static readonly string[] GossipRiddle = { "Pa_GossipRiddle_00", "Pa_GossipRiddle_01" };
    public const string GossipClue = "Pa_GossipClue_00";
    public static readonly string[] GossipCells = { "Pa_GossipCell_00", "Pa_GossipCell_01", "Pa_GossipCell_02" };
    public static readonly string[] GossipCellTexts = { "Pa_GossipCellText_00", "Pa_GossipCellText_01", "Pa_GossipCellText_02" };
    public static readonly string[] GossipBuy = { "Pa_GossipBuy_00", "Pa_GossipBuy_01" };
    public static readonly string[] GossipBuyIcons = { "Pa_GossipBuyIcon_00", "Pa_GossipBuyIcon_01" };
    public const string GossipNew = "Pa_GossipNew_00";
    public const string GossipMap = "Pa_GossipMap_00";
    public const string GossipDone = "Pa_GossipDone_00";

    public const string CardsTitle = "Pa_CardsTitle_00";
    public const string CardsLine = "Pa_CardsLine_00";
    public static readonly string[] CardsSuits = Enumerable.Range(0, 5).Select(i => $"Pa_CardsSuit_{i:00}").ToArray();
    public static readonly string[] CardsCells = Enumerable.Range(0, 10).Select(i => $"Pa_CardsCell_{i:00}").ToArray();
    public static readonly string[] CardsCellTexts = Enumerable.Range(0, 10).Select(i => $"Pa_CardsCellText_{i:00}").ToArray();

    public const string QuizTitle = "Pa_QuizTitle_00";
    public static readonly string[] QuizPrompt = { "Pa_QuizPrompt_00", "Pa_QuizPrompt_01" };
    public const string QuizPicture = "Pa_QuizPicture_00";
    public static readonly string[] QuizAnswers = Enumerable.Range(0, 4).Select(i => $"Pa_QuizAnswer_{i:00}").ToArray();
    public static readonly string[] QuizAnswerIcons = Enumerable.Range(0, 4).Select(i => $"Pa_QuizAnswerIcon_{i:00}").ToArray();
    public const string QuizTally = "Pa_QuizTally_00";
    public static readonly string[] QuizEnd = { "Pa_QuizEnd_00", "Pa_QuizEnd_01", "Pa_QuizEnd_02" };

    public const string MapPicture = "Pa_MapPicture_00";
    public const string MapLabel = "Pa_MapLabel_00";
    public const string MapLabelName = "T_LocationName_00";
    public static readonly string[] MapCounts = { "Pa_MapCountSkull_00", "Pa_MapCountHeart_00" };
    public const string MapPlayer = "Pa_MapPlayer_00";
    public static readonly string[] MapRings = { "Pa_MapRing_00", "Pa_MapRing_01" };
    public const string MapNext = "Pa_MapNext_00";
    public const string MapFloor = "Pa_MapFloor_00";
    public static readonly string[] MapSwitches = { "Pa_MapSwitch_00", "Pa_MapSwitch_01" };
    public const string MapCaption = "Pa_MapCaption_00";
    public const string MapLine = "Pa_MapLine_00";
    public const int MapMarks = 40;
    public static readonly string[] MapMarkers = Enumerable.Range(0, MapMarks).Select(i => $"Pa_MapMark_{i:00}").ToArray();
    public static readonly string[] MapItems = Enumerable.Range(0, 4).Select(i => $"Pa_MapItem_{i:00}").ToArray();
    public static readonly string[] MapItemIcons = Enumerable.Range(0, 4).Select(i => $"Pa_MapItemIcon_{i:00}").ToArray();
    public static readonly (string Part, string Picture, string Inner, string Source, string State, float Value)[] MapPalette =
    {
        ("Pa_MapPalChest_00", "P_Icon_00", "N_Treasure_00", TreasureSource, "IsOpen", 0),
        ("Pa_MapPalChest_01", "P_Icon_00", "N_Treasure_00", TreasureSource, "IsOpen", 1),
        ("Pa_MapPalCheck_00", "P_Icon_00", "N_Collect_00", CollectSource, "Type", 0),
        ("Pa_MapPalCheck_01", "P_Icon_00", "N_Collect_00", CollectSource, "Type", 1),
        ("Pa_MapPalPlain_00", "P_Collect_00", "N_Collect_00", CountSource, "Type", 0),
        ("Pa_MapPalPlain_01", "P_Collect_00", "N_Collect_00", CountSource, "Type", 1)
    };
    public const float MapMarkScale = 0.5f;
    const float PaletteX = 5000;

    public const float CellScale = 0.6f;
    const float CaptionBelow = 185;
    const float IconScale = 0.26f;

    public static IEnumerable<string> Sources => new[] { Base, NullSource, TitleSource, CaptionSource, CellSource, ButtonSource, PictureSource,
            LabelSource, CountSource, TreasureSource, CollectSource, PlayerSource }
        .Select(s => string.Join('/', s.Split('/').Take(2))).Distinct();

    public static BuilDocument Document(int baseCount)
    {
        var doc = new BuilDocument { Base = Base, Name = Name };
        doc.Edits.Add(new BuilPane { Name = "N_Info_00", Visible = false });
        doc.Edits.Add(new BuilPane { Name = "N_IsOpen_01", Visible = true });

        int Add(string name, string clone, int parent, float x, float y, float? scale = null, (float, float)? scales = null, bool? visible = null, List<KeyValuePair<string, float>>? states = null) =>
            doc.Add(new BuilPane
            {
                Name = name, Clone = clone, Parent = parent, Translate = (x, y),
                Scale = scales ?? (scale is { } s ? (s, s) : null), Visible = visible, States = states
            }, baseCount);

        List<KeyValuePair<string, float>> Cell() => new() { new("ItemPattern", 0), new("State", 1) };

        var gossip = Add(Groups[TabScreen.Gossip], NullSource, 0, 0, 0, visible: false);
        Add(GossipTitle, TitleSource, gossip, -760, 620);
        Add(GossipRiddle[0], CaptionSource, gossip, -760, 490);
        Add(GossipRiddle[1], CaptionSource, gossip, -760, 422);
        Add(GossipClue, CaptionSource, gossip, -760, 330);
        float[] cellX = { -1300, -760, -220 };
        for (var i = 0; i < 3; i++)
            Add(GossipCells[i], CellSource, gossip, cellX[i], 70, CellScale, states: Cell());
        for (var i = 0; i < 3; i++)
            Add(GossipCellTexts[i], CaptionSource, gossip, cellX[i], 70 - CaptionBelow, 0.8f);
        float[] buyY = { -300, -490 };
        for (var i = 0; i < 2; i++)
            Add(GossipBuy[i], ButtonSource, gossip, -760, buyY[i], 0.85f);
        for (var i = 0; i < 2; i++)
            Add(GossipBuyIcons[i], PictureSource, gossip, -1150, buyY[i], IconScale);
        Add(GossipNew, ButtonSource, gossip, -760, -680, 0.85f);
        Add(GossipMap, PictureSource, gossip, 950, 40, scales: (1560f / 540, 874f / 540));
        Add(GossipDone, CaptionSource, gossip, 950, -520);

        var cards = Add(Groups[TabScreen.Cards], NullSource, 0, 0, 0, visible: false);
        Add(CardsTitle, TitleSource, cards, 0, 740);
        Add(CardsLine, CaptionSource, cards, 0, 622);
        for (var i = 0; i < 5; i++)
            Add(CardsSuits[i], ButtonSource, cards, -1440 + 720 * i, 430, 0.78f);
        for (var i = 0; i < 10; i++)
            Add(CardsCells[i], CellSource, cards, -1400 + 700 * (i % 5), i < 5 ? 40 : -450, CellScale, states: Cell());
        for (var i = 0; i < 10; i++)
            Add(CardsCellTexts[i], CaptionSource, cards, -1400 + 700 * (i % 5), (i < 5 ? 40 : -450) - CaptionBelow, 0.8f);

        var quiz = Add(Groups[TabScreen.Quiz], NullSource, 0, 0, 0, visible: false);
        Add(QuizTitle, TitleSource, quiz, 0, 740);
        Add(QuizPrompt[0], CaptionSource, quiz, 0, 610);
        Add(QuizPrompt[1], CaptionSource, quiz, 0, 542);
        Add(QuizPicture, PictureSource, quiz, 0, 200, 560f / 540);
        (float X, float Y)[] answers = { (-640, -230), (640, -230), (-640, -440), (640, -440) };
        for (var i = 0; i < 4; i++)
            Add(QuizAnswers[i], ButtonSource, quiz, answers[i].X, answers[i].Y, 0.92f);
        for (var i = 0; i < 4; i++)
            Add(QuizAnswerIcons[i], PictureSource, quiz, answers[i].X - 400, answers[i].Y, IconScale);
        Add(QuizTally, CaptionSource, quiz, 0, -640);
        float[] endX = { -900, 0, 900 };
        for (var i = 0; i < 3; i++)
            Add(QuizEnd[i], ButtonSource, quiz, endX[i], -330, 1f);

        for (var i = 0; i < MapPalette.Length; i++)
        {
            var (part, _, _, source, state, value) = MapPalette[i];
            Add(part, source, 0, PaletteX + 220 * i, 0, states: new() { new(state, value) });
        }
        var map = Add(Groups[TabScreen.Map], NullSource, 0, 0, 0, visible: false);
        Add(MapPicture, PictureSource, map, -600, -130, scales: (2000f / 512, 1440f / 512));
        foreach (var marker in MapMarkers)
            Add(marker, PictureSource, map, -600, -130, MapMarkScale, visible: false);
        Add(MapRings[0], CellSource, map, -600, -130, scales: (0.42f, 0.21f), visible: false, states: Cell());
        Add(MapRings[1], PictureSource, map, -600, -130, 0.3f, visible: false);
        Add(MapPlayer, PlayerSource, map, -600, -130, visible: false);
        Add(MapLabel, LabelSource, map, -1230, 560, states: new() { new("IsCollectItem", 1), new("IsMelodyIconVisible", 0), new("IsPlayer", 0) });
        Add(MapCounts[0], CountSource, map, -1319, 466, 0.75f, states: new() { new("Type", 1), new("IsVisibleTotal", 1) });
        Add(MapCounts[1], CountSource, map, -1139, 466, 0.75f, states: new() { new("Type", 0), new("IsVisibleTotal", 1) });
        Add(MapNext, ButtonSource, map, 1280, 520, 0.85f);
        Add(MapFloor, ButtonSource, map, 1280, 330, 0.85f);
        Add(MapSwitches[0], ButtonSource, map, 1280, 330, 0.85f);
        Add(MapSwitches[1], ButtonSource, map, 1280, 140, 0.85f);
        Add(MapCaption, CaptionSource, map, 1280, 2);
        float[] itemY = { 60, -130, -320, -510 };
        for (var i = 0; i < 4; i++)
            Add(MapItems[i], ButtonSource, map, 1280, itemY[i], 0.85f);
        for (var i = 0; i < 4; i++)
            Add(MapItemIcons[i], PictureSource, map, 890, itemY[i], IconScale);
        Add(MapLine, CaptionSource, map, -600, -900);
        return doc;
    }
}
