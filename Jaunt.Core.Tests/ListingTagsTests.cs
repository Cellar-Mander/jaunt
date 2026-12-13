using Jaunt.Core.Listings;

namespace Jaunt.Core.Tests;

public class ListingTagsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 14, 20, 0, 0, TimeSpan.Zero);

    private static Interests InterestsOf(string text) => ListingTags.Read(text).Interests;

    private static CachedListing Ad(string text) => new() { Source = ListingSource.Xivpf, Id = "1", Description = text };

    private static CachedListing Venue(bool? sfw, params string?[] tags) => new()
    {
        Source = ListingSource.FfxivVenues,
        Id = "v",
        Title = "The Test Lounge",
        Venue = new FfxivVenues.Fields(null, null, null, null, sfw, tags),
    };

    private static CachedListing PartakeEvent(string title, string? rating, params string[] tags) => new()
    {
        Source = ListingSource.Partake,
        Id = "p",
        Title = title,
        Rating = rating,
        SourceTags = tags,
    };

    private static CachedListing CalendarEvent(string name, string? rating, string? about = null) => new()
    {
        Source = ListingSource.RpEventCalendar,
        Id = "c",
        Title = name,
        Rating = rating,
        About = about is null ? null : new ListingAbout(about, false, []),
    };

    /// <summary>What a calendar event's description adds to Roleplay, which it always is.</summary>
    private static Interests AddedBy(string description)
    {
        var interests = ListingTags.Of(CalendarEvent("Gala", "Teen", description)).Interests;
        Assert.True(interests.HasFlag(Interests.Roleplay));
        return interests & ~Interests.Roleplay;
    }

    [Theory]
    [InlineData("DJ Damsca tonight", Interests.Clubs)]
    [InlineData("Live: twitch.tv/somedj", Interests.Clubs)]
    [InlineData("Dark alt lounge, cocktails", Interests.Bars)]
    [InlineData("Maid cafe with fresh coffee", Interests.Cafes)]
    [InlineData("Open Stage all night", Interests.LiveShows)]
    [InlineData("Giggle Fits Comedy open Tues at 8pm EST", Interests.LiveShows)]
    [InlineData("Looking for more rotating comedians!", Interests.LiveShows)]
    [InlineData("Stand-up night", Interests.LiveShows)]
    [InlineData("Standup and improv", Interests.LiveShows)]
    [InlineData("☆The Nightmare Before Starlight☆ theater♢music", Interests.LiveShows)]
    [InlineData("Community theatre tonight", Interests.LiveShows)]
    [InlineData("Gamba, DRT and a raffle", Interests.Gambling)]
    [InlineData("Spicy Black Jack | Fun times", Interests.Gambling)]
    [InlineData("Bingo and trivia, prizes to win", Interests.Games)]
    [InlineData("50/50 at midnight", Interests.Gambling)]
    [InlineData("Heavy RP, walk-ins welcome", Interests.Roleplay)]
    [InlineData("[21+RP]PureLew Bathhouse Now Open!", Interests.Roleplay | Interests.Spa)] // a word after an age
    [InlineData("Indoor bathhouse with hot springs", Interests.Spa)]
    [InlineData("Art gallery opening", Interests.Art)]
    [InlineData("Free gpose sessions", Interests.Photography)]
    [InlineData("Tarot readings by the fire", Interests.Tarot)]
    [InlineData("Open 24/7, AFK friendly", Interests.Chill)]
    [InlineData("喫茶 ひだまり", Interests.Cafes)]
    [InlineData("雑談しましょう", Interests.Chill)]
    [InlineData("喫茶 珈琲", Interests.Cafes)] // two Japanese keywords with one interest
    [InlineData("Truth or dare tonight", Interests.Games)]
    [InlineData("Fae-inspired Bar, Fight Ring!", Interests.Bars | Interests.Games)]
    [InlineData("Bounties, Brawls and a Wrestling Pit", Interests.Games)]
    [InlineData("Through Darkness or Light, we fight together", Interests.None)] // "fight" alone isn't a fight night
    [InlineData("LavB W25/P6/Bar", Interests.Bars)] // "/" between a digit and a letter splits words
    public void KeywordsTagTheirInterest(string text, Interests expected) => Assert.Equal(expected, InterestsOf(text));

    [Fact]
    public void AnAdUsuallyHasSeveralInterests() =>
        Assert.Equal(Interests.Clubs | Interests.Bars | Interests.Gambling | Interests.Tarot, InterestsOf("Bar/DJS/Tarot/Oracle readings, gamba"));

    [Theory]
    [InlineData("Party starts at 9")] // "art" inside "starts" and "party"
    [InlineData("Our team is open")] // "tea" inside "team"
    [InlineData("Barrel of laughs")] // "bar" inside "barrel"
    [InlineData("Ward 24 plot 7")] // 24 and 7 apart aren't 24/7
    [InlineData("Open the stage door")] // a phrase's words must be consecutive
    [InlineData("Open stagehands wanted")] // a phrase's words are whole words too
    [InlineData("Come play whose line, no drama")] // play, drama and line aren't keywords
    [InlineData("")]
    public void KeywordsMatchWholeWordsOnly(string text) => Assert.Equal(Interests.None, InterestsOf(text) & ~Interests.Clubs);

    [Fact]
    public void PluralsMatchTheirKeyword() => Assert.Equal(Interests.Bars | Interests.Spa, InterestsOf("Two bars and hot springs"));

    [Fact]
    public void BoxedLettersAreReadAsLetters()
    {
        // B A R in the game's boxed letters (U+E071 is A)
        var boxed = new string([(char)(0xE071 + 1), (char)0xE071, (char)(0xE071 + 17)]);

        Assert.Equal(Interests.Bars, InterestsOf($"{boxed} open now"));
    }

    [Theory]
    [InlineData("Club Noir open tonight", Interests.Clubs)]
    [InlineData("The Bubblegum Club", Interests.Clubs)]
    [InlineData("Two clubs, one night", Interests.Clubs)]
    [InlineData("18+ The Wildwood Club now open! | Fae bathhouse and social club for all.", Interests.Spa)] // the bare "club" is the social club
    [InlineData("Immersive RP, Bar + Host Club Open NOW!", Interests.Roleplay | Interests.Bars)]
    [InlineData("Eden Hall Hostess Club", Interests.None)]
    [InlineData("A gentleman's club", Interests.None)]
    [InlineData("Gentlemens Club", Interests.None)]
    [InlineData("Book clubs on Sunday", Interests.None)]
    [InlineData("Fight club tonight", Interests.Games)]
    [InlineData("Social club with a DJ", Interests.Clubs)] // other club words still count
    [InlineData("A nightclub, the best club in Mist", Interests.Clubs)] // "club" and another club word
    [InlineData("Gentlemen club", Interests.None)]
    [InlineData("Strip club", Interests.None)]
    [InlineData("Supper club", Interests.None)]
    [InlineData("Members club", Interests.None)]
    [InlineData("Fighting club", Interests.Games)]
    [InlineData("Criminal club", Interests.None)]
    public void ClubMeansANightclubUnlessTheTextSaysAnotherKind(string text, Interests expected)
    {
        // revert-check: not revert-sensitive (kills a surviving mutant: pins existing behaviour)
        Assert.Equal(expected, InterestsOf(text));
    }

    [Theory]
    [InlineData("ASC is OPEN! Join DJSeikat,Luckroll,Stella from 9pm-12am! Bar-Gamba-Giveaways-50/50! Primal/Excal/LavB/W25/P6")]
    [InlineData("GLACIAL EMBRACE 10PM-3AM ET Mari Goblet W3 P42 DJDie, The Mu, Nyx Darkly and FrostQueen Maya!")]
    [InlineData("Full bar, 50/50 | DjKittynip 9pm - 12a ET | Primal | Levi | Shiro | W27P15")]
    [InlineData("Live Dj100Mil DRT20Mil Bingo Giveaways Kraken Empy W25")]
    [InlineData("HELIOS DARK ROYALTY 50M DRT + 20M Bingo + Glam Contest | Dyna-Mari-Mist-W1-P15 4DJS!")]
    [InlineData("CHURCH OF SYCHOS | W5P13| 5DJs ,Bar, Giveaways, & Scratch")]
    [InlineData("THE SIGIL 80's night |4Dj/Bar|Primal/Famfrit/Goblet/W26.P60|8pm-12am EST")]
    [InlineData("Gamba | Raffle | Slots | W/ dDJ Velouria | Raff LavBed W8 P57")]
    [InlineData("VixXxeN OPEN 18+ NSFW SyncDJs Courts Dynamis - Kraken Empyreum W12 P2")]
    [InlineData("KITSUNES LOUNGE Today! 7PM ST Games&LiveDjs&Drinks - Light.Phoenix.Shirogane.W13.P15")]
    [InlineData("30Mil. in Giveaways | Gposes | LiveDJ's Rekse Moonpie Themis")]
    [InlineData("SOUNDSCAPES DJ配信/雑談 Today 19:50-24:00")]
    [InlineData("Djinn bar, then DJSeikat")] // a later word counts too
    [InlineData("Tonight 4djs")]
    [InlineData("Tonight LiveDJ")]
    public void ADjRunIntoANameOrNumberCountsAsClubs(string text) => Assert.True(InterestsOf(text).HasFlag(Interests.Clubs));

    [Theory]
    [InlineData("Djinn & Tonic - Open house/venue - Soph, Gob W14/P19 - Have a wander about, relax & enjoy - AFK friendly")]
    [InlineData("DJINN")]
    [InlineData("djinn")]
    [InlineData("Kujaku Smoke Lounge, eastern adjacent smoke lounge")]
    [InlineData("On-the-fly furnishing adjustments")]
    [InlineData("8PM EST! Live Music Gamba | 50/50 | https://discord.gg/kDjYBkjbQ")]
    [InlineData("Alpha - Goblet W22 P50 discord.gg/u9DJHVVnf")]
    [InlineData("Wifi: LLS-ZJWYV4FLFWDJ")]
    [InlineData("Djävulen")] // an accented letter has case too
    [InlineData("Tonight DJX")] // a capital as the text's last letter, with none after it to read
    public void OtherWordsWithDjInThemAreNotClubs(string text)
    {
        // revert-check: not revert-sensitive (guards against the run-on rule matching too much)
        Assert.False(InterestsOf(text).HasFlag(Interests.Clubs));
    }

    [Theory]
    [InlineData("Come party with us", true)]
    [InlineData("Come with us", false)]
    public void PartyCountsAsAClubNight(string text, bool club) => Assert.Equal(club, InterestsOf(text).HasFlag(Interests.Clubs));

    [Theory]
    [InlineData("[NSFW] lounge", true)]
    [InlineData("SFW lounge", false)]
    [InlineData("SFW bar with an NSFW back room", true)]
    [InlineData("A lounge", null)]
    [InlineData("nsfwish lounge", null)]
    [InlineData("open 18+NSFW LGBQ friendly", true)] // an age before it ends at its "+"
    [InlineData("[21+NSFW][Bathhouse]", true)]
    public void ExplicitWordsSaySfwOrNsfw(string text, bool? nsfw) => Assert.Equal(nsfw, ListingTags.Read(text).Nsfw);

    [Theory]
    [InlineData("18+ lounge", true)]
    [InlineData("(21+) lounge", true)]
    [InlineData("+18 only", true)]
    [InlineData("+21 only", true)]
    [InlineData("R18+ event", true)]
    [InlineData("Adult only tonight", true)]
    [InlineData("18+ONLY tonight", true)]
    [InlineData("R18 event", true)]
    [InlineData("R-18 event", true)]
    [InlineData("Adults only tonight", true)]
    [InlineData("18禁イベント", true)]
    [InlineData("R-18, adults only", true)] // two age phrases
    [InlineData("18禁 成人向け", true)] // two Japanese age words
    [InlineData("Ward 18 plot 21", false)]
    [InlineData("W18 P21", false)]
    [InlineData("Open 18:00", false)]
    public void AgeWordsMarkAnAgeRestriction(string text, bool restricted) => Assert.Equal(restricted, ListingTags.Read(text).AgeRestricted);

    [Theory]
    [InlineData("18+ lounge", 18)]
    [InlineData("21+ lounge", 21)]
    [InlineData("+21 only", 21)]
    [InlineData("R18 event", 18)]
    [InlineData("Adults only tonight", 18)]
    [InlineData("18禁イベント", 18)]
    [InlineData("21+ bar, 18+ dance floor", 21)] // the highest wins, whichever comes first
    [InlineData("18+ dance floor, 21+ bar", 21)]
    [InlineData("+21 bar, 18+ dance floor", 21)]
    [InlineData("21+ bar, adults only", 21)]
    [InlineData("21+ bar, 18禁", 21)]
    [InlineData("Ward 18 plot 21", 0)]
    [InlineData("Alpha Goblet-Ward 3-Plot13/18+ GAMBA", 18)] // after a slash
    [InlineData("Latina18+Gamba Now", 18)] // run on from a word
    [InlineData("Funk18+18+ Now", 18)]
    [InlineData("(RP21+) tonight", 21)]
    [InlineData("OBSESSIONS 18 + Gay Adult Bath house", 18)] // spaced
    [InlineData("18  + lounge", 18)]
    [InlineData("118+ members", 0)] // run on from another digit
    [InlineData("Lounge 18, + bar", 0)] // but not after other punctuation
    [InlineData("Lounge  + bar", 0)]
    [InlineData("Lounge W18 + bar", 0)] // nor after a word that isn't a number
    [InlineData("FESTIVAL Dec 18 + 19, 5 PM ST", 0)] // nor before a number
    [InlineData("Lounge 18 +", 18)]
    [InlineData("Apricoze Inn Seaside Bistro/Bath Sagitarius/Shiro W11 P38 18-21+ST", 0)] // opening hours in server time
    [InlineData("Apricoze Inn Seaside Bistro/Bath 18+ Sagitarius/Shiro W11 P38 18-21+ST Come, get cozy to enjoy your evening", 18)] // beside the ad's own age
    [InlineData("8-21+ST", 0)] // at the very start
    [InlineData("Alpha Goblet W3-P13-18+RP bar", 18)] // a plot and a dash, not hours
    [InlineData("Alpha Goblet W3-P13-18+ ST 20:00", 18)]
    [InlineData("Alpha Goblet W3-P13-18+Stage", 18)]
    [InlineData("Alpha Goblet W3-P13 18+ST 20:00", 18)] // no range
    [InlineData("Goblet-18+ST", 18)]
    [InlineData("18+ST", 18)]
    public void AgeWordsGiveTheAge(string text, int age) => Assert.Equal(age, ListingTags.Read(text).MinAge);

    [Theory]
    [InlineData("1 + bar", "1+ bar")] // a spaced plus after a number at the very start
    [InlineData(" + bar", "bar")] // a plus after nothing but spaces
    public void ASpacedPlusJoinsTheNumberBeforeIt(string text, string words) =>
        Assert.Equal(words, string.Join(' ', ListingTags.Split(text)));

    [Theory]
    [InlineData("SFW 18+ lounge", "18+")]
    [InlineData("(21+) lounge", "21+")]
    [InlineData("Chill lounge", null)]
    public void AnAdsAgeIsTheRestrictionItGives(string text, string? age) => Assert.Equal(age, ListingTags.AgeOf(Ad(text)));

    [Theory]
    [InlineData("Club night", "MATURE", "Mature")]
    [InlineData("Club night", " ADULT ", "Adult")]
    [InlineData("Club night", "EVERYONE", "Everyone")]
    [InlineData("Club night 18+", null, "18+")] // no rating: the title's age
    [InlineData("Club night 18+", "", "18+")]
    [InlineData("Club night", null, null)]
    public void APartakeEventsAgeIsItsRating(string title, string? rating, string? age) => Assert.Equal(age, ListingTags.AgeOf(PartakeEvent(title, rating)));

    [Theory]
    [InlineData("Tavern night", "Mature", "Mature")]
    [InlineData("[AO] Tavern night", null, "Adults Only")] // the name's tag when no rating is sent
    [InlineData("[AO] Tavern night", "Teen", "Teen")] // the rating sent wins over the tag
    [InlineData("Tavern night 18+", "Mature", "Mature")] // the rating wins over the name's age
    [InlineData("Tavern night 18+", " ", "18+")]
    [InlineData("Tavern night", null, null)]
    public void ACalendarEventsAgeIsItsRating(string name, string? rating, string? age) => Assert.Equal(age, ListingTags.AgeOf(CalendarEvent(name, rating)));

    [Fact]
    public void AVenueGivesNoAge()
    {
        var venue = Venue(false);
        venue.Title = "The 18+ Lounge";
        Assert.Null(ListingTags.AgeOf(venue));
    }

    [Theory]
    [InlineData("18+ lounge", true)]
    [InlineData("18+ SFW lounge", false)] // an explicit word wins
    [InlineData("NSFW lounge", true)]
    [InlineData("Lounge", false)]
    public void AnAdIsNsfwWhenItSaysSoOrGivesAnAgeWithoutSayingSfw(string text, bool nsfw) => Assert.Equal(nsfw, ListingTags.Of(Ad(text)).Nsfw);

    // Captured ads that gave no age and said neither SFW nor NSFW
    [Theory]
    [InlineData("Silk Rhapso OPEN NOW! | Drinks | Courts | Raffle/Gamba | VIP | Photos | 4 DJs | Dyn-Mar-Gob-W5-P13")]
    [InlineData("DJ CHOICE TONIGHT @ CALYX | 19-01 ST | Courtesans, Gamba, Drinks & Dancing | Raiden Empy W17 P12")]
    [InlineData("RP FC - Looking for sexy Casino Bunnies for escort, courtesan and dancer roles at Lucky Sevens!")]
    [InlineData("The Drop Zone is looking for new staff members Security/Barender/Gambler/Escort Dm me")]
    [InlineData("RP FC - Recruiting new Casino Bunnies for escorts, dancers")]
    [InlineData("RP FC - Looking for sexy Casino Bunnies for courtesan and dancer roles at Lucky Sevens!")]
    [InlineData("Lewd Night CLUB PULSE Live DJ's 6p-1a ET Bar BJ DRT Giveaways Diabolos.Mist.W26.P45")]
    [InlineData("VOIDSENT @10pm EST Lingerie Party | 20M Glam | Gamba | Diabolos/Mist/W9/P32")]
    [InlineData("CREAM HO HO HOLIDAY PARTY! Sat 8PM-2AM EST | 300M DRT! 200M Strip DRT! discord.gg/creamffxiv")]
    [InlineData("REDLIGHT Dyn-Raf-Gob-W5-P5 twitch.tv/beatjumper02")]
    [InlineData("NINJAS HIDEAWAY Roxannas Red Light, Live DJs Giveaways. New Location Omega|Goblet|W8|P38")]
    [InlineData("[THE MIKOSHI'S REST] [RP] - Adult Venue/Lounge - Open 6PM PT - Mateus Shiro W10 P16")]
    [InlineData("[THE MIKOSHI'S REST] [RP] - Adult Entertainment Venue/Lounge - Open Fri/Sun")]
    [InlineData("[RP]SHINKU TATSU Open Now! [A Gay Adult Lounge & Bathhouse][Mat | Shiro | W19 | P37]")]
    [InlineData("Sub&Dom Event at TheDropZone OPEN NOW Alpha Goblet W2 P60")]
    [InlineData("LUNAR MUSIC || GRAND OPENING || Materia | Sophia | Mist | 22 | 2 | 11/27 | 7 PM - 12 AM estNSFW 10 MIL")]
    [InlineData("Adult Lounge | Drinks | Courts")] // made up: a phrase and a word together
    public void AnAdNamingAnAdultServiceIsNsfw(string text)
    {
        Assert.True(ListingTags.Of(Ad(text)).Nsfw);
        Assert.False(ListingTags.Of(Ad($"[SFW] {text}")).Nsfw); // an explicit word wins
    }

    [Theory]
    [InlineData("Court of LalaLAW presents, Fight club. Mateus, Empy, W27 P60 8pm EST")]
    [InlineData("Elezen with chicken strips, feel free to join and yap or come visit! Maduin Goblet ward 9 plot 43")]
    [InlineData("Retro Nerds is actively recruiting trying to create an active and fun community of adult gamers :)")]
    [InlineData("[Cuchulainn] <BLACK IVY>Lounge and Host Club | Bath House | Join us tonight 6:30-9:30 pm EST | LB W13 P27!")]
    [InlineData("PROJECT XIV - OPEN NOW! Omega LB W29 P06 Naughty Santa partake.gg/events/56862")]
    [InlineData("TWIN SINS is open 6pm-1am cst. Music, bj, raffle, scratchers, and slots! Come indulge in sin. Golem Goblet W27 P13")]
    [InlineData("[Eofes Town] Materia DC / Bismarck, Goblet W15 (Main & Sub). Whole ward welcomes you!")]
    public void AnAdWithWordsOrdinaryVenuesUseIsNotNsfw(string text)
    {
        // revert-check: not revert-sensitive (guards the new adult terms against matching too much)
        Assert.False(ListingTags.Of(Ad(text)).Nsfw);
    }

    [Fact]
    public void AdultTermsLeaveTheOtherSourcesRatingsAlone()
    {
        // revert-check: not revert-sensitive (guards the sources that send a rating against the new adult terms)
        Assert.False(ListingTags.Of(PartakeEvent("Lewd Night", "MATURE")).Nsfw);
        Assert.False(ListingTags.Of(CalendarEvent("Lewd Night", "Mature")).Nsfw);
        var venue = Venue(true);
        venue.Title = "Redlight";
        Assert.False(ListingTags.Of(venue).Nsfw);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(null, false)] // cached before sfw was kept
    public void AVenuesSfwFieldDecides(bool? sfw, bool nsfw) => Assert.Equal(nsfw, ListingTags.Of(Venue(sfw)).Nsfw);

    [Fact]
    public void AVenueWithoutTagsTakesItsNamesKeywords() =>
        Assert.Equal(Interests.Bars, ListingTags.Of(new CachedListing
        {
            Source = ListingSource.FfxivVenues,
            Id = "v",
            Title = "The Test Lounge",
            Venue = new FfxivVenues.Fields(null, null, null, null),
        }).Interests);

    [Fact]
    public void TwoTagsWithOneInterestKeepIt() =>
        Assert.Equal(Interests.Bars, ListingTags.Of(new CachedListing
        {
            Source = ListingSource.FfxivVenues,
            Id = "v",
            Title = "Nowhere",
            Venue = new FfxivVenues.Fields(null, null, null, null, true, ["Bar", "Drink"]),
        }).Interests);

    [Fact]
    public void EveryKeywordTagsItsInterest()
    {
        var missed = ListingTags.Keywords.Where(k => !ListingTags.Read(k.Keyword).Interests.HasFlag(k.Interests)).Select(k => k.Keyword).ToList();

        Assert.True(missed.Count == 0, $"never match: {string.Join(", ", missed)}");
    }

    [Fact]
    public void EverySourceTagIsOneTheSourcesSend()
    {
        var unknown = ListingTags.SourceTagInterests.Keys.Where(t => !SentTags.Contains(t)).ToList();

        Assert.True(unknown.Count == 0, $"not sent by FFXIV Venues or Partake: {string.Join(", ", unknown)}");
    }

    // The tags FFXIV Venues (all venues) and Partake (120 events) sent on 2026-11-15
    private static readonly HashSet<string> SentTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "Drink", "Bar", "Food", "RP Heavy", "Nightclub", "Photography", "Twitch DJ", "Lounge", "Dancers", "Gambling",
        "Courtesans", "Syncshell available", "Bards", "VIP", "Open stage", "LGBTQIA+", "Tavern", "Cafe", "IC RP Only",
        "Performances", "Pillow", "Bath house", "Other", "Artists", "Tarot", "Deathroll", "Blackjack", "24/7 open house",
        "Triple triad", "Giveaways", "Restaurant", "Casino", "Sync DJ", "Void", "Den", "Other Games", "Truth or dare",
        "Bingo", "Maid cafe", "Inn", "Shop", "Fightclub", "Roulette", "Stylists", "Novel services", "Texas holdem",
        "Shows and Performances", "Library", "None", "Soft-counselling", "Auction house",
        "Nightlife & Entertainment", "Character Sync", "Live DJs", "Photography Services", "LGBTQ+ Friendly",
        "Mixed IC/OOC", "Gambling Available", "Includes giveaways", "Courtesan Services", "Bars & Lounges",
        "Casino & Gambling", "Casual RP", "VIP Services", "Mature Nightlife", "Community & Hangouts", "Live Performances",
        "Lightless Sync", "Cafes & Dining", "Roleplay & Story", "No RP (OOC)", "Tournaments & Competitions",
        "Performance & Shows", "Heavy RP", "Creative & Showcase", "Spa & Relaxation", "Fully IC", "Cafes, Taverns & Inns",
    };

    [Fact]
    public void AVenueTakesItsOwnTagsIgnoringCaseAndUnknownOnes() =>
        Assert.Equal(
            Interests.Spa | Interests.Tarot | Interests.Chill | Interests.Bars,
            ListingTags.Of(Venue(true, "bath house", " Tarot ", "24/7 open house", "Courtesans", null)).Interests);

    [Theory]
    [InlineData("Bar Night", "ADULT", true)]
    [InlineData("Bar Night", "adult ", true)]
    [InlineData("Bar Night", "MATURE", false)]
    [InlineData("Bar Night", "EVERYONE", false)]
    [InlineData("Bar Night", null, false)]
    [InlineData("NSFW Bar Night", "MATURE", true)]
    [InlineData("SFW Bar Night", "ADULT", false)] // an explicit word wins over the rating
    public void APartakeEventIsNsfwWhenAdultOrItsTitleSaysSo(string title, string? rating, bool nsfw) =>
        Assert.Equal(nsfw, ListingTags.Of(PartakeEvent(title, rating)).Nsfw);

    [Fact]
    public void APartakeEventTakesItsTagsAndTitle() =>
        Assert.Equal(
            Interests.Clubs | Interests.Gambling | Interests.Cafes | Interests.Bars | Interests.Tarot,
            ListingTags.Of(PartakeEvent("Tarot Tuesday", null, "Live DJs", "casino & gambling", "Cafes, Taverns & Inns", "LGBTQ+ Friendly")).Interests);

    [Theory]
    [InlineData("Moonlit Masquerade", "Adults Only", true)]
    [InlineData("[AO] Moonlit Masquerade", null, true)]
    [InlineData("Moonlit Masquerade", "Mature", false)]
    [InlineData("[M] Moonlit Masquerade", null, false)]
    [InlineData("Moonlit Masquerade (NSFW)", "Mature", true)]
    [InlineData("Moonlit Masquerade", "Teen", false)]
    public void AnRpCalendarEventIsNsfwWhenAdultsOnlyOrItsNameSaysSo(string name, string? rating, bool nsfw) =>
        Assert.Equal(nsfw, ListingTags.Of(CalendarEvent(name, rating)).Nsfw);

    [Fact]
    public void AnRpCalendarEventIsAlwaysRoleplay() =>
        Assert.Equal(Interests.Roleplay | Interests.Bars, ListingTags.Of(CalendarEvent("[T] Tavern Night", "Teen")).Interests);

    // Excerpts of cached events whose titles say none of this
    [Theory]
    [InlineData("The stage hosts live musical performances and dancers", Interests.Clubs | Interests.LiveShows)]
    [InlineData("larger events including, but not limited to club nights, performance nights, and quiz nights", Interests.Clubs | Interests.LiveShows)]
    [InlineData("a casual bar/eatery with an open stage for the aspiring Eorzean performer!", Interests.Bars | Interests.LiveShows)]
    [InlineData("Tavern and Inn for RPing or relaxing. Open stage for all performers.", Interests.Bars | Interests.LiveShows | Interests.Chill)]
    [InlineData("We also have an open stage for bard performances.", Interests.LiveShows)]
    [InlineData("Our bi-weekly open house! Dancers, drinks, food, comfort and company", Interests.Clubs | Interests.Chill)]
    [InlineData("We are open stage, and welcome bards, poets as well as performers", Interests.LiveShows)]
    [InlineData("a macro dance oriented performance venue", Interests.Clubs | Interests.LiveShows)]
    [InlineData("• Occasional Gil Raffles\n• DJs\n• Reservations Accepted", Interests.Clubs | Interests.Gambling)]
    [InlineData("tantalizing dancers and our house bard grace the stage", Interests.Clubs | Interests.LiveShows)]
    [InlineData("view one of our engaging performances, or partake in one of our signature drinks!", Interests.LiveShows)]
    [InlineData("while enjoying a performance on our open stage!", Interests.LiveShows)]
    [InlineData("Most of the time the stage is open mic.", Interests.LiveShows)]
    [InlineData("Weekly open bard, just talk to the witch.", Interests.LiveShows)]
    [InlineData("With table games, an open stage, and even more open bar!", Interests.Bars | Interests.LiveShows | Interests.Games)]
    [InlineData("Live bard music and antics are provided.", Interests.LiveShows)]
    [InlineData("we invite you to dance the night away in our ballroom upstairs", Interests.Clubs)]
    [InlineData("invited to an evening of dancing and delectable fare", Interests.Clubs)]
    [InlineData("We love Bards, Storytellers, Theatre Groups, 'n Dancers", Interests.Clubs | Interests.LiveShows)]
    [InlineData("Bards too, should they wish to set up shop somewhere in the market!", Interests.LiveShows)]
    public void ACalendarEventsDescriptionAddsItsKeywords(string description, Interests expected) => Assert.Equal(expected, AddedBy(description));

    // Mostly excerpts of cached events
    [Theory]
    [InlineData("A neutral-grounds criminal club for all walks of life.")]
    [InlineData("This isn’t a club.\nIt isn’t a bath house.\nIt isn’t another café with a bard in the corner playing soft music.")]
    [InlineData("It is not a club")]
    [InlineData("It is not an art gallery")]
    [InlineData("Managed by the Miqo'te Bard, the Rest seeks to be a home")]
    [InlineData("Music dances in these rafters, rattles the very bones of the foundation.")]
    [InlineData("these stones might be haunted and there is no bard to be seen.")]
    [InlineData("an atmosphere of good food, drink, and camaraderie")] // a tavern
    [InlineData("a seat with homemade foods and drinks")] // a cafe
    [InlineData("Beneath the lantern light of Shirogane’s quiet streets")]
    [InlineData("characters not yet in Shb in game to join")]
    [InlineData("Features free in-game food")]
    public void ADescriptionsWordsForSomethingElseDontCount(string description)
    {
        // revert-check: not revert-sensitive (guards against the description adding too much)
        Assert.Equal(Interests.None, AddedBy(description));
    }

    [Theory]
    [InlineData("We aren't a casino, and we have a bar", Interests.Bars)] // a negation covers only its clause
    [InlineData("Run by a bard (with a tavern)", Interests.Bars)]
    [InlineData("Ran by a bard: a tavern", Interests.Bars)]
    [InlineData("Owned by a bard\na tavern", Interests.Bars)]
    [InlineData("No club music, just a tavern", Interests.Bars)] // "no" covers only the next word
    [InlineData("No fees at the bar", Interests.Bars)]
    [InlineData("A quiet tavern with food", Interests.Bars)] // and the dropped words only themselves
    [InlineData("This isn’t just a nightclub", Interests.Clubs)]
    [InlineData("An old run down tavern by the sea", Interests.Bars)]
    [InlineData("Come and play a game in our den", Interests.Games)]
    [InlineData("Join DJSeikat tonight", Interests.Clubs)] // capitals still tell a run-on DJ
    [InlineData("𝙖 𝙗𝙖𝙩𝙝𝙝𝙤𝙪𝙨𝙚", Interests.Spa)] // letters as the fonts' maths symbols
    [InlineData("", Interests.None)]
    public void TheRestOfADescriptionStillCounts(string description, Interests expected) => Assert.Equal(expected, AddedBy(description));

    [Fact]
    public void ACalendarEventTakesItsNamesKeywordsAndItsDescriptions() =>
        Assert.Equal(
            Interests.Roleplay | Interests.Cafes | Interests.LiveShows,
            ListingTags.Of(CalendarEvent("Good Food Night", "Teen", "Live bard music, no food")).Interests); // "food" counts in a name

    [Fact]
    public void ACalendarEventTellsApartWhatOnlyItsDescriptionGives() =>
        Assert.Equal(
            new Tagging(Interests.Roleplay | Interests.Cafes | Interests.Bars, Nsfw: false, Interests.Bars),
            ListingTags.Of(CalendarEvent("Shroudrose Teahouse", "Teen", "Roleplay at the Shroudrose Teahouse and Tavern")));

    [Fact]
    public void WhatOneMemberNamesIsNotOnlyDescribed() =>
        Assert.Equal(
            new Tagging(Interests.Roleplay | Interests.Bars | Interests.Spa, false, Interests.Spa),
            ListingTags.Combine([
                new Tagging(Interests.Roleplay | Interests.Bars | Interests.Spa, false, Interests.Bars | Interests.Spa),
                new Tagging(Interests.Bars, false),
                new Tagging(Interests.Bars, false), // and a second naming it changes nothing
            ]));

    [Theory]
    [InlineData("The dress code is casual SFW. Absolutely no NSFW.", "Teen", false)]
    [InlineData("We do not offer nsfw services here", "Teen", false)]
    [InlineData("Strictly 18+, an adult venue", "Mature", false)]
    [InlineData("SFW bar", "Adults Only", true)]
    public void ACalendarEventsDescriptionLeavesItsRatingAlone(string description, string rating, bool nsfw)
    {
        // revert-check: not revert-sensitive (guards the rating against the description now read)
        var calendarEvent = CalendarEvent("Gala", rating, description);

        Assert.Equal(nsfw, ListingTags.Of(calendarEvent).Nsfw);
        Assert.Equal(rating, ListingTags.AgeOf(calendarEvent));
    }

    [Fact]
    public void OtherSourcesDescriptionsAddNothing()
    {
        // revert-check: not revert-sensitive (only the calendar's descriptions are read)
        var about = new ListingAbout("Live bard music", false, []);
        var partake = PartakeEvent("Gala", null);
        partake.About = about;
        var venue = Venue(true);
        venue.About = about;

        Assert.Equal(Interests.None, ListingTags.Of(partake).Interests);
        Assert.Equal(Interests.Bars, ListingTags.Of(venue).Interests);
    }

    [Fact]
    public void ListingsShownAsOneTakeEveryMembersInterests() =>
        Assert.Equal(
            Interests.Bars | Interests.Games | Interests.Tarot,
            ListingTags.Combine([
                new Tagging(Interests.Bars, false),
                new Tagging(Interests.Games | Interests.Bars, false),
                new Tagging(Interests.Tarot, false),
            ]).Interests);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)] // NSFW wins, even over an FFXIV Venues venue marked SFW
    [InlineData(true, true, true)]
    public void AnyNsfwMemberMakesListingsShownAsOneNsfw(bool firstNsfw, bool secondNsfw, bool nsfw) =>
        Assert.Equal(nsfw, ListingTags.Combine([new Tagging(Interests.None, firstNsfw), new Tagging(Interests.Roleplay, secondNsfw)]).Nsfw);

    [Fact]
    public void ACachedAdIsTaggedFromItsText()
    {
        var cache = new ListingCache();
        var ad = cache.SeenAd(ListingSource.InGamePartyFinder, "1", "18+ Bathhouse open now", null, Now);

        Assert.Equal(new Tagging(Interests.Spa, Nsfw: true), ListingTags.Of(ad));
    }

    public static TheoryData<CachedListing, Tagging> SourceRatings => new()
    {
        { Ad("18+ NSFW bathhouse"), new(Interests.None, false) },
        { Venue(sfw: false, "Bathhouse"), new(Interests.None, true) },
        { Venue(sfw: true), new(Interests.None, false) },
        { Venue(sfw: null), new(Interests.None, false) },
        { PartakeEvent("Bathhouse", " adult "), new(Interests.None, true) },
        { PartakeEvent("Bathhouse", "Mature"), new(Interests.None, false) },
        // Every calendar event is roleplay, which needs nothing read
        { CalendarEvent("[A] Bathhouse", " adults only "), new(Interests.Roleplay, true) },
        { CalendarEvent("[A] Bathhouse", null), new(Interests.Roleplay, false) },
    };

    // A listing whose tags fail is NSFW only as its source rates it, its text, tags and rating tag left unread
    [Theory]
    [MemberData(nameof(SourceRatings))]
    public void AsSentTakesNsfwFromTheSourcesRatingAlone(CachedListing listing, Tagging tagging) =>
        Assert.Equal(tagging, ListingTags.AsSent(listing));
}
