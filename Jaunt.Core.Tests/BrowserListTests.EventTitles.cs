using System.Globalization;
using Jaunt.Core.Browser;
using Jaunt.Core.Listings;

namespace Jaunt.Core.Tests;

// A venue's entry takes the name of the Partake or RP calendar event on during each of its openings
public partial class BrowserListTests
{
    // The venue is open 19:00 to 23:00 on Saturdays, now and next week; 24/7 when every day is whole
    private static string[] OpeningTitles(BrowserList list) => [.. list.Groups.SelectMany(g => g.Entries).OrderBy(e => e.When.Start).Select(e => e.Title)];

    [Theory]
    [InlineData(ListingSource.Partake, "Rocky Horror")]
    [InlineData(ListingSource.RpEventCalendar, "[M] Rocky Horror")]
    public void AVenuesEntryIsTitledByTheEventOnlyWhileItIsOn(ListingSource source, string title)
    {
        Venue("v", "The Inferno");
        Event(source, "e", title, "Empyreum W16 P20");

        var list = Refreshed(List());

        var row = Assert.Single(Rows(list));
        Assert.Equal(2, row.Members.Count);
        Assert.Equal(["Rocky Horror", "The Inferno"], OpeningTitles(list));
        Assert.Equal("Rocky Horror", row.Title);
    }

    [Fact]
    public void AnEventAtTheNextOpeningTitlesThatOneAndNotTheEntry()
    {
        Venue("v", "The Inferno");
        var later = Event(ListingSource.Partake, "e", "Rocky Horror", "Empyreum W16 P20");
        (later.StartsAt, later.EndsAt) = (Now.AddDays(7), Now.AddDays(7).AddHours(1));

        var list = Refreshed(List());

        Assert.Equal(["The Inferno", "Rocky Horror"], OpeningTitles(list));
        Assert.Equal("The Inferno", Assert.Single(Rows(list)).Title);
    }

    [Fact]
    public void AnAdMergedWithTheVenueAndEventChangesNothing()
    {
        Venue("v", "The Inferno");
        Event(ListingSource.Partake, "e", "Rocky Horror", "Empyreum W16 P20");
        Ad("a", "INFERNO open now Siren Empyreum W16 P20");

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal(3, row.Members.Count);
        Assert.Equal("Rocky Horror", row.Title);
    }

    [Theory]
    [InlineData("Inferno Nightclub", null)]
    [InlineData("Grand Opening", null)]
    [InlineData("???", null)]
    [InlineData("Rocky Horror", "Harvest Ball")]
    public void AnEventSayingNoMoreOrTwoAtOnceLeaveTheVenuesTitle(string event1, string? event2)
    {
        // revert-check: not revert-sensitive (the title stays as it was; it guards against taking an event on too little)
        Venue("v", "The Inferno");
        Event(ListingSource.Partake, "e1", event1, "Empyreum W16 P20");
        if (event2 is not null)
            Event(ListingSource.Partake, "e2", event2, "Empyreum W16 P20");

        Assert.Equal("The Inferno", Assert.Single(Rows(Refreshed(List()))).Title);
    }

    [Fact]
    public void AnEventWithSeveralOpeningsTitlesEachOfThem()
    {
        Venue("v", "The Inferno");
        Event(ListingSource.RpEventCalendar, "e", "Rocky Horror", "Empyreum W16 P20").Openings =
            [new ListingOpening(Now.AddHours(-1), Now.AddHours(2)), new ListingOpening(Now.AddDays(3), Now.AddDays(3).AddHours(2))];

        Assert.Equal(["Rocky Horror", "Rocky Horror", "The Inferno"], OpeningTitles(Refreshed(List())));
    }

    [Fact]
    public void AnEventNamedAsEitherVenueAtTheAddressSaysNoMore()
    {
        // revert-check: not revert-sensitive (the title stays as it was; it guards against taking an event on too little)
        Venue("v1", "The Inferno");
        Venue("v2", "Velvet Room");
        Event(ListingSource.Partake, "e", "Velvet Room Grand Opening", "Empyreum W16 P20");

        Assert.Equal("The Inferno", Assert.Single(Rows(Refreshed(List()))).Title);
    }

    [Fact]
    public void EventsWithNoVenueKeepOneTitle()
    {
        // revert-check: not revert-sensitive (only a venue's entry takes titles by opening; this pins that others don't)
        Event(ListingSource.Partake, "p", "Rocky Horror", "Empyreum W16 P20");
        Event(ListingSource.RpEventCalendar, "c", "Harvest Ball", "Empyreum W16 P20").Openings =
            [new ListingOpening(Now.AddHours(-1), Now.AddHours(2)), new ListingOpening(Now.AddDays(3), Now.AddDays(3).AddHours(2))];

        Assert.Equal(["Rocky Horror", "Rocky Horror"], OpeningTitles(Refreshed(List())));
    }

    [Fact]
    public void AVenueOpenAroundTheClockIsTitledByAnEventOnNowOnly()
    {
        var venue = Venue("v", "The Inferno");
        venue.Venue = VenueFields(20, Now.AddHours(-1)) with
        {
            Schedule = [.. Enumerable.Range(0, 7).Select(day => new FfxivVenues.Opening(day, new(0, 0, false), new(23, 59, false), new(0, 1)))],
        };
        var later = Event(ListingSource.Partake, "e", "Rocky Horror", "Empyreum W16 P20");
        (later.StartsAt, later.EndsAt) = (Now.AddHours(2), Now.AddHours(3));
        var list = Refreshed(List());
        Assert.Equal("The Inferno", Assert.Single(Rows(list)).Title);

        // The list is out of date once the event starts, and again once it ends
        Assert.True(list.Refresh(Now.AddHours(2)));
        Assert.Equal("Rocky Horror", Assert.Single(Rows(list)).Title);
        Assert.True(list.Refresh(Now.AddHours(3)));
        Assert.Equal("The Inferno", Assert.Single(Rows(list)).Title);
    }

    // Hidden venues lists the place long after the event
    [Fact]
    public void AMarkedPlaceKeepsTheVenuesName()
    {
        Venue("v", "The Inferno");
        Event(ListingSource.Partake, "e", "Rocky Horror", "Empyreum W16 P20");

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal("Rocky Horror", row.Title);
        Assert.Equal("The Inferno", row.Marks.Title);
    }

    [Fact]
    public void AddToCalendarNamesTheEventOfTheOpeningItAdds()
    {
        Venue("v", "The Inferno");
        Event(ListingSource.Partake, "e", "Rocky Horror", "Empyreum W16 P20");
        var list = Refreshed(List());

        var view = list.DetailOf(Assert.Single(Rows(list)), Now, CultureInfo.InvariantCulture, "Aether");

        Assert.Equal("Rocky Horror", view.Calendar!.Title);
    }
}
