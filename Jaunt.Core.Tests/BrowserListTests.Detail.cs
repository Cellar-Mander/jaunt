using System.Globalization;
using Jaunt.Core.Browser;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

// The detail pane's view of an entry, visits marked from the list, and warming
public partial class BrowserListTests
{
    private static readonly CultureInfo Locale = CultureInfo.InvariantCulture;

    private DetailView Detail(string? currentWorld = "Siren")
    {
        var list = Refreshed(List());
        return list.DetailOf(Assert.Single(Rows(list)), Now, Locale, TestGazetteer.Instance.TravelRegion(currentWorld));
    }

    [Fact]
    public void DetailsAnAdOpenNow()
    {
        Ad("123", TavernAd);

        var view = Detail();

        Assert.True(view.Open);
        Assert.NotNull(view.Status);
        Assert.Equal([ListingSource.InGamePartyFinder], view.Sources);
        Assert.Equal(123UL, view.PartyFinderAd);
        Assert.NotNull(view.Travel);
        var line = Assert.Single(view.Addresses);
        Assert.Equal(("Siren, Empyreum, W16, P20", false), (line.Copied, line.ListedWorld));
        Assert.NotNull(line.Address);
        Assert.Equal("SFW", view.Rating);
        Assert.Equal((-1, -1, ""), (view.Page, view.Discord, view.CalendarWhen));
    }

    [Fact]
    public void AnXivpfAdTheGameCanOpenListsThePartyFinderBeforeIt()
    {
        Venue("v", "The Tavern");
        Ad("77", TavernAd, source: ListingSource.Xivpf);

        Assert.Equal([ListingSource.FfxivVenues, ListingSource.InGamePartyFinder, ListingSource.Xivpf], Detail().Sources);
        Assert.Equal([ListingSource.FfxivVenues, ListingSource.InGamePartyFinder, ListingSource.Xivpf], Detail("Balmung").Sources); // on Crystal, the ad on Aether
        Assert.Equal([ListingSource.FfxivVenues, ListingSource.Xivpf], Detail("Moogle").Sources);
    }

    [Fact]
    public void AnAddressOnTheWorldTheAdIsListedOnSaysSo()
    {
        Ad("a", "Tavern night Empyreum W16 P20 then on to Limsa X 9.2 Y 10.8");

        var view = Detail();

        Assert.Equal(2, view.Addresses.Length);
        Assert.True(view.Addresses[0].ListedWorld);
        Assert.Equal("Limsa Lominsa Lower Decks", view.Addresses[1].Place?.Zone.Name);
        Assert.Null(view.Addresses[1].Address);
    }

    [Fact]
    public void PlacesStandInForAnEventsLocationText()
    {
        Event(ListingSource.RpEventCalendar, "e", "Hunt", "Hyrstmill, North Shroud");

        var view = Detail();

        Assert.True(view.LocationPlaced);
        Assert.Equal("North Shroud", Assert.Single(view.Addresses).Place?.Zone.Name);
        Assert.Null(view.Travel);
    }

    [Fact]
    public void AnEventsCalendarEntryTakesItsPageAndLocation()
    {
        var picnic = Event(ListingSource.Partake, "p", "Picnic", "the meadow");
        picnic.StartsAt = Now.AddHours(1);
        picnic.LinkTexts = ["https://discord.gg/picnic", "https://picnic.example.com"];
        picnic.Rating = "MATURE";

        var view = Detail();

        Assert.Equal((1, 0), (view.Page, view.Discord));
        Assert.Equal(("the meadow", new Uri("https://picnic.example.com")), (view.Calendar?.Location, view.Calendar?.Url));
        Assert.NotEqual("", view.CalendarWhen);
        Assert.False(view.Open);
        Assert.Equal("Mature · SFW", view.Rating);
    }

    [Fact]
    public void AnEventAtAnAddressIsInTheCalendarThere()
    {
        var gala = Event(ListingSource.Partake, "p", "Gala", "Empyreum W16 P20");
        gala.StartsAt = Now.AddHours(1);
        gala.LinkTexts = ["https://discord.gg/gala"];

        var view = Detail();

        Assert.Equal(("Siren · Empyreum · Ward 16, Plot 20", null), (view.Calendar?.Location, view.Calendar?.Url));
        Assert.Equal((-1, 0), (view.Page, view.Discord));
    }

    [Fact]
    public void AnEventsFirstLinkIsItsPageAndALaterInviteItsDiscord()
    {
        var gala = Event(ListingSource.Partake, "p", "Gala", "Empyreum W16 P20");
        gala.StartsAt = Now.AddHours(1);
        gala.LinkTexts = ["https://gala.example.com", "https://discord.gg/gala"];

        var view = Detail();

        Assert.Equal((0, 1), (view.Page, view.Discord));
        Assert.Equal(new Uri("https://gala.example.com"), view.Calendar?.Url);
    }

    [Fact]
    public void LocationListsAtMostSixAddressesAndPlaces()
    {
        Ad("a", "Tavern night Empyreum W16 P20 then Limsa X 9.2 Y 10.8, Kugane X 12.2 Y 10.5, Mor Dhona X 22.3 Y 8.1, "
            + "Foundation X 10.0 Y 12.1, New Gridania X 11.9 Y 11.8, Central Thanalan X 21.1 Y 18.1, Shaaloani X 29.1 Y 30.8");

        Assert.Equal(BrowserList.MaxAddresses, Detail().Addresses.Length);
    }

    [Fact]
    public void AnNsfwEntrySaysSoInItsRating()
    {
        Event(ListingSource.RpEventCalendar, "e", "Gala", "Siren Empyreum W16 P20").Rating = "Adults Only";
        configuration.Filters.SfwOnly = false;

        Assert.Equal("Adults Only · NSFW", Detail().Rating);
    }

    [Fact]
    public void DetailsARowOutsideTheListAsItsOwnMember()
    {
        var listing = Venue("v", "The Tavern");
        var row = new BrowserRow(listing, "The Tavern", new ListingDetails([], []), null, ListingSchedule.Always, null);

        var view = List().DetailOf(row, Now, Locale, null);

        Assert.Equal([ListingSource.FfxivVenues], view.Sources);
        Assert.Null(view.Status);
        Assert.False(view.Open);
    }

    [Fact]
    public void AVenueOpenNowIsOpen()
    {
        Venue("v", "The Tavern");

        Assert.True(Detail().Open);
    }

    [Fact]
    public void MarksAVenueVisitedWhileThePlayerIsThereAndItIsOpen()
    {
        Venue("v", "The Tavern");
        var list = Refreshed(List());
        var visits = new AutoVisits();

        list.CheckVisits(visits, Now);
        Assert.Equal(0, cacheSaves);
        Assert.False(list.Stale(Now));

        visits.At(new AddressKey("SIREN", District.Empyreum, 16, 20, null, false));
        list.CheckVisits(visits, Now);

        Assert.Equal(1, cacheSaves);
        Assert.True(list.Stale(Now));
        var row = Assert.Single(Rows(list));
        Assert.True(EntryMarks.Has(row.Marks, row.Place, EntryMark.Visited));
    }

    [Fact]
    public void WarmingIsDoneOnlyOnceEveryRowIsWorkedOut()
    {
        Ad("here", TavernAd);
        var list = List();

        while (!list.Warmed)
            Assert.Equal(list.WarmStep(Now, 60_000), list.Warmed);

        Assert.True(list.WarmStep(Now, 60_000));
    }

    [Fact]
    public void WarmingWithNoTimeLeftWarmsNoRows()
    {
        Ad("here", TavernAd);
        var list = List();

        // Time enough for the parse on another thread to finish
        for (var i = 0; i < 200; i++)
        {
            Assert.False(list.WarmStep(Now, 0));
            Thread.Sleep(1);
        }

        Assert.False(list.Warmed);
    }

    [Fact]
    public void WarmingIsDoneWhileLoggedOut()
    {
        region = null;

        Assert.True(List().WarmStep(Now, 60_000));
    }

    [Fact]
    public void AnAdWarmedWhileListingNothingIsListedOnceSeenAgain()
    {
        cache.SeenAd(ListingSource.InGamePartyFinder, "old", TavernAd, "Siren", Now.AddDays(-1));
        var list = List();
        Assert.True(SpinWait.SpinUntil(() => list.WarmStep(Now, 60_000), TimeSpan.FromMinutes(1)));

        cache.SeenAd(ListingSource.InGamePartyFinder, "old", TavernAd, "Siren", Now.AddMinutes(-1));
        list.Refresh(Now);

        Assert.Equal(1, list.ListingCount);
    }
}
