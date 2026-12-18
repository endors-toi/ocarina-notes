using System.Numerics;

namespace OcarinaNotes;

public enum ClerkLine
{
    Greeting,
    Toss,
    Offer,
    Cannot,
    Overflow,
    Picked,
    Refused,
    Delivered,
    Game,
    Playing,
    Loose,
    Over,
    Dig,
    Found,
    Gone,
    Hidden,
    Raid,
    Flock,
    Raided,
    Safe,
    Startled,
    Warning,
    ThrownOut,
    Shut,
    Forgiven,
    NoddingOff,
    Asleep,
    Woken
}

public sealed record MoodClips(string? Body, string? BodyThen, string? Face, string? FaceThen);

public sealed record GameWords(string File, params string[] Labels);

public sealed record ClerkCast(
    string Who,
    string Model,
    IReadOnlyList<string> Animations,
    IReadOnlyDictionary<ClerkMood, MoodClips> Moods,
    float Scale,
    Vector3 Offset,
    IReadOnlyDictionary<ClerkLine, string> Lines,
    IReadOnlyDictionary<ClerkLine, GameWords> Game,
    Color? Iris = null,
    IReadOnlyDictionary<string, string>? Follows = null)
{
    public const string Blink = "Face_Def_Normal_Blink";

    public bool Sleeps => Moods.ContainsKey(ClerkMood.Dozing);

    public bool Temper => Moods.ContainsKey(ClerkMood.Warning);

    public Matrix4x4 Placement => Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateTranslation(Offset);

    public IEnumerable<string> Clips => Moods.Values.SelectMany(m => new[] { m.Body, m.BodyThen, m.Face, m.FaceThen }).Concat(FollowClips).Append(Blink).OfType<string>().Distinct(StringComparer.Ordinal);

    public IEnumerable<string> BodyClips => Moods.Values.SelectMany(m => new[] { m.Body, m.BodyThen }).Concat(FollowClips).OfType<string>().Distinct(StringComparer.Ordinal);

    IEnumerable<string> FollowClips => Follows?.SelectMany(f => new[] { f.Key, f.Value }) ?? Enumerable.Empty<string>();

    public string? After(string? clip) => clip is not null && Follows?.TryGetValue(clip, out var next) == true ? next : null;

    static readonly Dictionary<ClerkMood, MoodClips> Grammar = new()
    {
        [ClerkMood.Greeting] = new("Act_Shop_Hello", "Def_Wait", "Face_Act_Shop_Hello", "Face_Def_Normal_Wait"),
        [ClerkMood.Idle] = new("Def_Wait", null, "Face_Def_Normal_Wait", null),
        [ClerkMood.Offering] = new("Def_Normal_Talk_A", "Def_Normal_Talk_Wait", "Face_Def_Normal_Talk", null),
        [ClerkMood.Delivering] = new("Def_Joy_Talk_A", "Def_Wait", "Face_Def_Joy_Talk", null),
        [ClerkMood.Startled] = new("Def_Detect_St", "Def_Detect_Wait", "Face_Damage_St", "Face_Damage"),
        [ClerkMood.StartledAgain] = new("Def_Detect_Hit", "Def_Detect_Wait", "Face_Damage_St", "Face_Damage"),
        [ClerkMood.Calming] = new("Def_Detect_Ed", null, "Face_Damage_Ed", null)
    };

    static Dictionary<ClerkMood, MoodClips> With(params (ClerkMood Mood, MoodClips Clips)[] overrides)
    {
        var moods = new Dictionary<ClerkMood, MoodClips>(Grammar);
        foreach (var (mood, clips) in overrides)
            moods[mood] = clips;
        return moods;
    }

    static Dictionary<ClerkLine, string> Words(params (ClerkLine Line, string Text)[] lines) => lines.ToDictionary(l => l.Line, l => l.Text);

    const string Shop = "EventFlowMsg/";

    public static readonly ClerkCast Bazaar = new(
        "the bazaar's clerk",
        "Npc_Hylia_MX_001",
        new[] { "Npc_Hylia_MX_Animation" },
        With(),
        1f,
        Vector3.Zero,
        Words(
            (ClerkLine.Greeting, "Welcome! What can I do for ya?"),
            (ClerkLine.Toss, "Toss some rupees down the hole, and I'll make change."),
            (ClerkLine.Offer, "That's {rupees} in there. How d'ya want 'em back?"),
            (ClerkLine.Cannot, "Can't break {rupees} any smaller, friend. Toss in a few more!"),
            (ClerkLine.Overflow, "That's more rupees than this table can hold!"),
            (ClerkLine.Picked, "Good pick! Pull the lever whenever you're ready."),
            (ClerkLine.Refused, "Pick how you want 'em first!"),
            (ClerkLine.Delivered, "There ya go! Pleasure doin' business."),
            (ClerkLine.Game, "Step right up! Land your rupees in my caskets and I'll multiply 'em. Thirty seconds!"),
            (ClerkLine.Playing, "The caskets are already out, friend. Throw!"),
            (ClerkLine.Loose, "They're already loose, friend! Guard those rupees!"),
            (ClerkLine.Over, "Time's up! Hit the button again for another round."),
            (ClerkLine.Dig, "Find the {fine} rupee among the {coarse} ones and drop it down the hole! Thirty seconds, and mind the edge!"),
            (ClerkLine.Found, "That's the one! Sharp eyes, friend."),
            (ClerkLine.Gone, "Oh no, over the edge it went!"),
            (ClerkLine.Hidden, "Time's up! It was right there, see?"),
            (ClerkLine.Raid, "Cuccos! Keep 'em off your rupees for thirty seconds. Grab 'em, toss 'em... just don't get too rough!"),
            (ClerkLine.Flock, "Now you've done it! Here comes the flock!"),
            (ClerkLine.Safe, "Time's up! Not a single rupee lost. Those cuccos won't try that again!"),
            (ClerkLine.Raided, "Time's up! Those cuccos made off with {stolen}."),
            (ClerkLine.Startled, "Whoa! Easy there, friend!")),
        new Dictionary<ClerkLine, GameWords>
        {
            [ClerkLine.Greeting] = new(Shop + "Npc_Hylia_018_Shop_Child.msbt", "Talk_01")
        });

    public static readonly ClerkCast Gallery = new(
        "the Shooting Gallery's owner",
        "Npc_Hylia_MX_002",
        new[] { "Npc_Hylia_MX_Animation", "Npc_Hylia_MX_003_Animation" },
        With(
            (ClerkMood.Greeting, new("Def_Normal_Talk_Hello", "Def_Wait", "Face_Def_Joy_Talk", "Face_Def_Normal_Wait")),
            (ClerkMood.Warning, new("Def_Angry_Talk_Hello", "Def_Angry_Talk_Wait", "Face_Def_Angry_Talk", null)),
            (ClerkMood.ThrownOut, new("Def_Angry_Talk_A", "Def_Angry_Talk_Wait", "Face_Def_Angry_Talk", null)),
            (ClerkMood.Shut, new("Def_Angry_Talk_Wait", null, "Face_Def_Angry_Wait", null)),
            (ClerkMood.Forgiven, new("Def_Joy_Talk_A", "Def_Wait", "Face_Def_Joy_Talk", null))),
        1f,
        Vector3.Zero,
        Words(
            (ClerkLine.Greeting, "Ah, a customer! Step right up."),
            (ClerkLine.Toss, "Rupees down the hole, and I'll make change. Simple enough, alright?"),
            (ClerkLine.Offer, "{rupees} on the counter. Now... how would you like 'em back?"),
            (ClerkLine.Cannot, "{rupees} won't break any smaller, bud. Toss in a few more, alright?"),
            (ClerkLine.Overflow, "Whoa there! That's more rupees than this table can hold!"),
            (ClerkLine.Picked, "A sophisticated choice. Pull the lever when you're ready."),
            (ClerkLine.Refused, "Pick one first. Rules are rules, alright?"),
            (ClerkLine.Delivered, "There you go. A pleasure doing business with a well-mannered patron."),
            (ClerkLine.Game, "Here's a real game of skill! Land your rupees in my caskets and I'll multiply 'em. Thirty seconds!"),
            (ClerkLine.Playing, "The caskets are already out. Take aim!"),
            (ClerkLine.Over, "Time's up! Press the button if you want another try."),
            (ClerkLine.Dig, "Find the {fine} rupee among the {coarse} ones and drop it down the hole. Thirty seconds, and keep it on the table!"),
            (ClerkLine.Found, "Bull's-eye! Now that's a sharp eye."),
            (ClerkLine.Gone, "Off the edge! That's a miss."),
            (ClerkLine.Hidden, "Time's up! It was right there. Better luck next time."),
            (ClerkLine.Raid, "Cuccos! Keep 'em off your rupees for thirty seconds. Grab 'em, toss 'em... but mind your manners!"),
            (ClerkLine.Flock, "Now look what you've done! Here comes the flock!"),
            (ClerkLine.Loose, "They're already loose, bud! Guard those rupees!"),
            (ClerkLine.Safe, "Time's up! Not a rupee lost. That's what I call skill."),
            (ClerkLine.Raided, "Time's up! The cuccos made off with {stolen}. Sloppy work."),
            (ClerkLine.Startled, "Whoa, bud!"),
            (ClerkLine.Warning, "Hey, bud! Cut that out in here!"),
            (ClerkLine.ThrownOut, "That's it. Out you go, bud."),
            (ClerkLine.Shut, "Hmph. Well? I'm waiting."),
            (ClerkLine.Forgiven, "Hmph... Fine. Apology accepted. Just mind your manners from now on, alright?")),
        new Dictionary<ClerkLine, GameWords>
        {
            [ClerkLine.Greeting] = new(Shop + "Npc_Hylia_019_Shop_Child.msbt", "Talk_00"),
            [ClerkLine.Startled] = new(Shop + "Npc_Hylia_019_Shop_Child.msbt", "Talk_65"),
            [ClerkLine.Warning] = new(Shop + "Npc_Hylia_019_Shop_Child.msbt", "Talk_81"),
            [ClerkLine.ThrownOut] = new(Shop + "Npc_Hylia_019_Shop_Adult.msbt", "Talk_60")
        },
        Color.FromArgb(0x5A, 0x3A, 0x22));

    public static readonly ClerkCast Bowling = new(
        "the Bombchu Bowling Alley's attendant",
        "Npc_Hylia_WN_008",
        new[] { "Npc_Hylia_WN_005_Animation" },
        With(
            (ClerkMood.Greeting, new("Def_Joy_Talk_Hello", "Def_Wait", "Face_Def_Joy_Talk", "Face_Def_Normal_Wait")),
            (ClerkMood.Dozing, new("Act_Counter_Wait_Sleep_St", "Act_Counter_Wait_Sleep", "Face_Act_Counter_Wait_Sleep_St", "Face_Act_Counter_Wait_Sleep")),
            (ClerkMood.DozingHappy, new("Act_Counter_Wait_Sleep_St_Joy", "Act_Counter_Wait_Sleep", "Face_Act_Counter_Wait_Sleep_St", "Face_Act_Counter_Wait_Sleep")),
            (ClerkMood.Waking, new("Act_Counter_WakeUp", "Def_Wait", "Face_Act_Counter_WakeUp", "Face_Def_Normal_Wait"))),
        1f,
        new Vector3(0f, 0.06f, 0f),
        Words(
            (ClerkLine.Greeting, "Oh, hey! Welcome in!"),
            (ClerkLine.Toss, "Drop some rupees down the hole and I'll make change for you!"),
            (ClerkLine.Offer, "That's {rupees}! How do you want them back?"),
            (ClerkLine.Cannot, "{rupees} won't break any smaller... Could you add a few more?"),
            (ClerkLine.Overflow, "Whoa! That's more rupees than this table can hold!"),
            (ClerkLine.Picked, "Ooh, good pick! Pull the lever whenever you're ready!"),
            (ClerkLine.Refused, "Oh, umm... you gotta pick one first!"),
            (ClerkLine.Delivered, "All set! Thanks so much!"),
            (ClerkLine.Game, "Alright! Land your rupees in my caskets and I'll multiply 'em. Thirty seconds!"),
            (ClerkLine.Playing, "The caskets are already out! Go on, throw!"),
            (ClerkLine.Over, "And that's time! Hit the button if you wanna go again."),
            (ClerkLine.Dig, "Find the {fine} rupee in with the {coarse} ones and put it down the hole! Thirty seconds, and watch the edge!"),
            (ClerkLine.Found, "You found it! You made that look easy!"),
            (ClerkLine.Gone, "Whoops! Over the edge it went..."),
            (ClerkLine.Hidden, "Aw, time's up! It was right there all along."),
            (ClerkLine.Raid, "Cuccos! Keep 'em off your rupees for thirty seconds! Grab 'em, toss 'em... just be nice about it!"),
            (ClerkLine.Flock, "Uh-oh! Now the whole flock's coming!"),
            (ClerkLine.Loose, "They're already loose! Guard those rupees!"),
            (ClerkLine.Safe, "Time's up! Not a single rupee lost. Nice work!"),
            (ClerkLine.Raided, "Aw, time's up! The cuccos ran off with {stolen}."),
            (ClerkLine.Startled, "Hey, careful!"),
            (ClerkLine.NoddingOff, "Just gonna rest my eyes a sec..."),
            (ClerkLine.Asleep, "Zzz..."),
            (ClerkLine.Woken, "Huh? Oh! Sorry, I'm up!")),
        new Dictionary<ClerkLine, GameWords>
        {
            [ClerkLine.Greeting] = new(Shop + "Npc_Hylia_067_Shop_Child.msbt", "Talk_38"),
            [ClerkLine.Delivered] = new(Shop + "Npc_Hylia_067_Shop_Child.msbt", "Talk_17"),
            [ClerkLine.Startled] = new(Shop + "Npc_Hylia_067_Shop_Child.msbt", "Talk_57"),
            [ClerkLine.NoddingOff] = new(Shop + "Npc_Hylia_067_Shop_Child.msbt", "Talk_67", "Talk_68", "Talk_69", "Talk_70"),
            [ClerkLine.Asleep] = new(Shop + "Npc_Hylia_067_Shop_Child.msbt", "Talk_53"),
            [ClerkLine.Woken] = new(Shop + "Npc_Hylia_067_Shop_Child.msbt", "Talk_10")
        },
        Color.FromArgb(0x3C, 0xA0, 0x6E));

    public static readonly ClerkCast Kokiri = new(
        "the Kokiri shop's boy",
        "Npc_Kokiri_MC_001",
        new[] { "Npc_Kokiri_MC_Animation", "Npc_Kokiri_MC_001_Animation" },
        With(
            (ClerkMood.Greeting, new("Act_Salesperson_Kokiri", null, "Face_Act_Salesperson_Kokiri", "Face_Def_Normal_Wait")),
            (ClerkMood.Idle, new("Act_Salesperson_Kokiri", null, "Face_Def_Normal_Wait", null)),
            (ClerkMood.Offering, new("Act_Salesperson_Kokiri", null, "Face_Def_Normal_Talk", null)),
            (ClerkMood.Delivering, new("Act_Salesperson_Kokiri", null, "Face_Def_Joy_Talk", null))),
        1f,
        new Vector3(0f, 0.08f, 0.2f),
        Words(
            (ClerkLine.Greeting, "Hiii! Step on in, there's lots to see!"),
            (ClerkLine.Toss, "Pop some rupees down the hole and I'll swap 'em for you!"),
            (ClerkLine.Offer, "Ooh, {rupees}! So how do you want 'em back?"),
            (ClerkLine.Cannot, "{rupees} won't break any smaller. Add a few more, OK?"),
            (ClerkLine.Overflow, "Whoa, that's more rupees than the table can fit!"),
            (ClerkLine.Picked, "Good one! Pull the lever whenever you're ready!"),
            (ClerkLine.Refused, "Hold on, you didn't pick one yet!"),
            (ClerkLine.Delivered, "All done! Thanks a buuunch!"),
            (ClerkLine.Game, "Land your rupees in my caskets and I'll multiply 'em! Thirty seconds, gooo!"),
            (ClerkLine.Playing, "The caskets are already out! Throw, throw!"),
            (ClerkLine.Over, "Time's uuup! Hit the button for another round!"),
            (ClerkLine.Dig, "Find the {fine} rupee hiding with the {coarse} ones and pop it down the hole! Thirty seconds, and don't let it fall off!"),
            (ClerkLine.Found, "You found it! Better eyes than Mido, that's for sure!"),
            (ClerkLine.Gone, "Nooo, it fell off the edge!"),
            (ClerkLine.Hidden, "Time's up! It was right there!"),
            (ClerkLine.Raid, "Cuccos! Keep 'em off your rupees for thirty seconds! Grab 'em, toss 'em, but be gentle!"),
            (ClerkLine.Flock, "Uh-oh... you made the whole flock mad!"),
            (ClerkLine.Loose, "They're already out! Guard your rupees!"),
            (ClerkLine.Safe, "Time's up! Not one rupee lost! Those cuccos can go home now!"),
            (ClerkLine.Raided, "Time's up! The cuccos ran off with {stolen}!"),
            (ClerkLine.Startled, "Hey! Quit it! You're as bad as Mido!")),
        new Dictionary<ClerkLine, GameWords>
        {
            [ClerkLine.Greeting] = new(Shop + "Npc_Kokiri_001_Shop_Child.msbt", "Talk_0001"),
            [ClerkLine.Delivered] = new(Shop + "Npc_Kokiri_001_Shop_Child.msbt", "Talk_0002")
        },
        Follows: new Dictionary<string, string>
        {
            ["Act_Salesperson_Kokiri"] = "Act_Salesperson_Random",
            ["Act_Salesperson_Random"] = "Act_Salesperson_Kokiri"
        });

    public static readonly ClerkCast Goron = new(
        "the Goron shopkeeper",
        "Npc_Goron_GON_001",
        new[] { "Npc_Goron_GON_Animation", "Npc_Goron_GON_003_Animation" },
        With(
            (ClerkMood.Greeting, new("Act_Shop_Hello", "Def_Wait", "Face_Def_Joy_Talk", "Face_Def_Normal_Wait"))),
        1f,
        new Vector3(0f, 0.09f, -0.15f),
        Words(
            (ClerkLine.Greeting, "Oh! H-hello there, goro. Come on in, I guess."),
            (ClerkLine.Toss, "Put some rupees down the hole and I'll make change for ya."),
            (ClerkLine.Offer, "That's {rupees}, I think... Yeah. How do ya want it back?"),
            (ClerkLine.Cannot, "Sorry, I can't break {rupees} any smaller... Maybe add a few more, yeah?"),
            (ClerkLine.Overflow, "Whoa, whoa! That's more rupees than this table can carry, ya know?"),
            (ClerkLine.Picked, "Good choice, goro! Pull the lever when you're ready. No rush."),
            (ClerkLine.Refused, "Um... ya gotta pick one first."),
            (ClerkLine.Delivered, "There ya go. That went real smooth."),
            (ClerkLine.Game, "Land your rupees in my caskets and I'll multiply 'em! Thirty seconds... I think that's right."),
            (ClerkLine.Playing, "The caskets are already out! Go on, throw!"),
            (ClerkLine.Over, "And that's time! Press the button if you want another go."),
            (ClerkLine.Dig, "There's a {fine} rupee hiding with the {coarse} ones. Put it down the hole in thirty seconds... and mind the edge!"),
            (ClerkLine.Found, "You found it! Wow, those are some sharp eyes, goro!"),
            (ClerkLine.Gone, "Oh no... it rolled right off the edge!"),
            (ClerkLine.Hidden, "Time's up! It was right there, see? Sorry..."),
            (ClerkLine.Raid, "C-cuccos! Keep 'em away from your rupees for thirty seconds! Grab 'em, toss 'em... just not too hard, okay?"),
            (ClerkLine.Flock, "Oh no, oh no! Here comes the whole flock!"),
            (ClerkLine.Loose, "They're already loose! Watch your rupees!"),
            (ClerkLine.Safe, "Time's up! Not a single rupee lost. Phew!"),
            (ClerkLine.Raided, "Time's up... Those cuccos got away with {stolen}."),
            (ClerkLine.Startled, "Yeesh! Don't do that!")),
        new Dictionary<ClerkLine, GameWords>
        {
            [ClerkLine.Greeting] = new(Shop + "Npc_Goron_011_Shop_Child.msbt", "Near_00"),
            [ClerkLine.Startled] = new(Shop + "Npc_Goron_011_Shop_Child.msbt", "Near_01"),
            [ClerkLine.Delivered] = new(Shop + "Npc_Goron_011_Shop_Child.msbt", "Talk_06")
        },
        Color.FromArgb(0xB0, 0x60, 0xFF));

    public static readonly ClerkCast Zora = new(
        "the Zora shopkeeper",
        "Npc_Zora_ZN_001",
        new[] { "Npc_Zora_ZN_Animation", "Npc_Zora_ZN_002_Animation" },
        With(
            (ClerkMood.Greeting, new("Def_Normal_Talk_Hello", "Def_Wait", "Face_Def_Normal_Talk", "Face_Def_Normal_Wait"))),
        1f,
        Vector3.Zero,
        Words(
            (ClerkLine.Greeting, "Welcome, welcome! It's so good to see you."),
            (ClerkLine.Toss, "Place your rupees in the hole, and I'll gladly make change for you."),
            (ClerkLine.Offer, "That comes to {rupees}. Now, how shall I return it to you?"),
            (ClerkLine.Cannot, "Oh dear, {rupees} won't break any smaller. Perhaps a few more?"),
            (ClerkLine.Overflow, "My, that's more rupees than this table can hold!"),
            (ClerkLine.Picked, "A fine choice! Pull the lever whenever you're ready."),
            (ClerkLine.Refused, "Ah, you'll need to choose one first, I'm afraid."),
            (ClerkLine.Delivered, "There you are! Always a pleasure."),
            (ClerkLine.Game, "Land your rupees in my caskets and I'll multiply them. Thirty seconds, starting now!"),
            (ClerkLine.Playing, "The caskets are already out, my friend. Go on, throw!"),
            (ClerkLine.Over, "And that's time! Press the button again for another round."),
            (ClerkLine.Dig, "A {fine} rupee hides among the {coarse} ones. Drop it in the hole within thirty seconds, and mind the edge!"),
            (ClerkLine.Found, "Splendid! Eyes as sharp as a heron's, I'd say."),
            (ClerkLine.Gone, "Oh! Over the edge it went, like a fish slipping the line."),
            (ClerkLine.Hidden, "Time's up! It was right there, you see?"),
            (ClerkLine.Raid, "Cuccos! Keep them off your rupees for thirty seconds. Catch them, toss them... gently, please!"),
            (ClerkLine.Flock, "Oh my, now you've upset the entire flock!"),
            (ClerkLine.Loose, "They're already loose, my friend! Guard those rupees!"),
            (ClerkLine.Safe, "Time's up! Not a single rupee lost. Marvelous!"),
            (ClerkLine.Raided, "Time's up! The cuccos made off with {stolen}. Dreadful birds."),
            (ClerkLine.Startled, "Oh! My, you startled me!")),
        new Dictionary<ClerkLine, GameWords>
        {
            [ClerkLine.Greeting] = new(Shop + "Npc_Zora_011_Shop_Child.msbt", "Talk_01"),
            [ClerkLine.Delivered] = new(Shop + "Npc_Zora_011_Shop_Child.msbt", "Talk_10")
        });

    public static readonly IReadOnlyList<ClerkCast> All = new[] { Bazaar, Gallery, Bowling, Kokiri, Goron, Zora };

    public static IEnumerable<(string File, string Label)> GameLines =>
        All.SelectMany(c => c.Game.Values).SelectMany(w => w.Labels.Select(l => (w.File, l))).Distinct();
}
