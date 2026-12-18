namespace OcarinaNotes;

public static class QuizLines
{
    static string Pick(params string[] lines) => lines[Random.Shared.Next(lines.Length)];

    public static string Greeting(QuizRecord quiz, bool cheat)
    {
        var best = QuizRecord.Levels.ToDictionary(l => l, l => quiz.Best(l));
        var today = QuizRecord.Levels.ToDictionary(l => l, l => quiz.Today(l));
        var latest = QuizRecord.Levels.SelectMany(l => today[l].Select(r => (Level: l, Round: r))).OrderBy(p => p.Round.At).LastOrDefault();
        var open = QuizRecord.Levels.Where(quiz.Unlocked).ToList();
        var free = open.Where(l => today[l].Count == 0).ToList();
        var egg = best[QuizLevel.Egg];
        var cucco = best[QuizLevel.Cucco];
        var master = best[QuizLevel.Master];
        if (egg is null && cucco is null && QuizRecord.Levels.All(l => quiz.Last(l) is null))
            return Pick(
                "A new challenger! Answer before the ring runs out, and don't miss a single one.",
                "Your first time? Start with Egg. One wrong answer and the round is over!",
                "So you think you know Hyrule? Let's put that to the test.");
        if (latest.Round is { Score: > 0 } round && best[latest.Level] is { } top && top.Score == round.Score && top.Date == DateTime.Now.Date)
            return Pick(
                $"{round.Score} on {QuizRecord.Name(latest.Level)}! A new best. I knew you had it in you.",
                $"A new best of {round.Score} on {QuizRecord.Name(latest.Level)}! Think you can go even higher?");
        if (quiz.Unlocked(QuizLevel.Master) && master is null && quiz.Last(QuizLevel.Master) is null)
            return Pick(
                "Cojiro has been watching you. The Master round is open now... if you dare.",
                $"{QuizRecord.MasterUnlock} on Cucco? Then Cojiro will see you now. {QuizRecord.Limit(QuizLevel.Master).TotalSeconds:0} seconds a question, and no mercy!",
                $"Cojiro pays {QuizRecord.Reward(QuizLevel.Master)} rupees for every {QuizRecord.RewardEvery} right. Only a true master will collect.");
        if (egg is not null && cucco is null)
            return Pick(
                $"You reached {egg.Score} on Egg. Ready for Cucco? Its questions bite back.",
                $"Egg is getting easy for you, isn't it? Cucco pays {QuizRecord.Reward(QuizLevel.Cucco)} rupees for every {QuizRecord.RewardEvery} right.");
        if (cucco is not null && egg is null)
            return "Straight to Cucco, how bold! Egg has a round waiting for you too.";
        if (free.Count == open.Count)
            return Pick(
                $"Welcome back! Your best is {egg?.Score ?? 0} on Egg and {cucco?.Score ?? 0} on Cucco. Every round is free today.",
                $"A new day, a free round on each level. Can you beat {Math.Max(Math.Max(egg?.Score ?? 0, cucco?.Score ?? 0), master?.Score ?? 0)}?",
                $"{QuizRecord.RewardEvery} right in a row pays {QuizRecord.Reward(QuizLevel.Egg)} rupees on Egg and {QuizRecord.Reward(QuizLevel.Cucco)} on Cucco. Let's fill that wallet!");
        if (free.Count > 0)
            return Pick(
                $"{QuizRecord.Name(free[0])} still has a free round today. Don't keep it waiting!",
                $"One round down! {QuizRecord.Name(free[0])} is still free today.");
        if (!quiz.Unlocked(QuizLevel.Master) && cucco is { Score: >= 5 } close)
            return Pick(
                $"Only {QuizRecord.MasterUnlock - close.Score} more on Cucco and Cojiro will take you on.",
                $"Reach {QuizRecord.MasterUnlock} on Cucco and a Master round opens. You're nearly there!");
        if (latest.Round is { Score: <= 2 } low)
            return Pick(
                "A rough round? Shake it off. Everyone slips on the easy ones.",
                $"Only {low.Score}? You know more than that. One more go?");
        var strongest = QuizRecord.Levels.Where(l => best[l] is not null).OrderByDescending(l => best[l]!.Score).First();
        if (best[strongest]!.Score >= 20)
            return $"{best[strongest]!.Score} in a row on {QuizRecord.Name(strongest)}... are you secretly a Sage?";
        return Pick(
            $"Your best on {QuizRecord.Name(strongest)} is {best[strongest]!.Score}. One more round could top it!",
            cheat ? "So close! Retries are free. Feeling lucky?" : $"So close! A retry is only {QuizRecord.RetryCost} rupees. Feeling lucky?");
    }

    public static (string Headline, string Cheer) Cheer(QuizResult? result)
    {
        if (result is null)
            return ("Round over", "");
        var (headline, cheer) = result.Score switch
        {
            0 => ("So close!", Pick("Shake it off. The next round is yours!", "Even heroes miss sometimes. Go again!")),
            < 5 => ("Nice start!", Pick("Every streak starts somewhere. Keep at it!", "You're warming up. Next time, further!")),
            < 10 => ("Great run!", Pick("You know your way around Hyrule!", "That's some real adventuring knowledge.")),
            < 20 => ("Superb!", Pick("The Sages would be proud.", "A true Hero of Time!")),
            _ => ("Legendary!", Pick("Even the Great Deku Tree is impressed.", "Hyrule has never seen a streak like this!"))
        };
        if (!result.NewBest || result.Score == 0)
            return (headline, cheer);
        return (headline, result.Score switch
        {
            < 5 => Pick("A new best. Keep climbing!", "That's your best yet. Next time, one further!"),
            < 10 => Pick("Your best run yet. The cuccos are trembling.", "A new best, and a good one!"),
            _ => Pick("You've never gone this far. Incredible!", "A new best. Hyrule takes notice!")
        });
    }
}
