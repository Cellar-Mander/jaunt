using Jaunt.Core.Browser;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

public partial class BrowserListTests
{
    private static readonly Uri ForwardedSite = new("https://caelumacademy.com/");

    private CachedListing ForwardedEvent(string location = "Siren Empyreum W16 P20")
    {
        var calendar = Event(ListingSource.RpEventCalendar, "e", "Social", location);
        calendar.LinkTexts = ["https://xiv.fyi/gbL8"];
        return calendar;
    }

    private void LookUp(Uri? target)
    {
        cache.Forwards.TakeDue(cache.Listings, Now);
        cache.Forwards.Record([("gbL8", target)]);
    }

    [Fact]
    public void ACalendarEventShowsTheSiteItsForwarderLeadsToOnceLookedUp()
    {
        ForwardedEvent();
        var list = Refreshed(List());
        Assert.Equal(["https://xiv.fyi/gbL8"], Assert.Single(Rows(list)).Details.Links.Select(l => l.Text));

        LookUp(ForwardedSite);

        Assert.True(list.Refresh(Now));
        var row = Assert.Single(Rows(list));
        Assert.Equal([ForwardedSite], row.Details.Links.Select(l => l.Uri));
        Assert.Equal(ForwardedSite, CopyLinks.Choose(row.Details.Links, [(ListingSource.RpEventCalendar, "e")]).Uri);
    }

    [Fact]
    public void AFailedLookupLeavesTheForwarderLink()
    {
        ForwardedEvent();
        LookUp(null);

        Assert.Equal(["https://xiv.fyi/gbL8"], Assert.Single(Rows(Refreshed(List()))).Details.Links.Select(l => l.Text));
    }

    [Fact]
    public void AVenueAndAnEventWhoseForwarderLeadsToItsSiteShowItOnce()
    {
        var venue = Venue("v", "Caelum Academy");
        venue.Venue = venue.Venue! with { Website = "https://caelumacademy.com" };
        ForwardedEvent();
        LookUp(ForwardedSite);

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal([ForwardedSite], row.Details.Links.Select(l => l.Uri));
    }

    [Fact]
    public void AMarkFollowsAVenueToAnEventWhoseForwarderLeadsToItsWebsite()
    {
        var oldHome = new AddressKey("SIREN", District.Goblet, 9, 1, null, false);
        var place = cache.Place(oldHome);
        place.Favourite = true;
        place.Websites.Add("caelumacademy.com");
        ForwardedEvent();
        var list = Refreshed(List());
        Assert.Null(Assert.Single(Rows(list)).Place);

        LookUp(ForwardedSite);
        list.Refresh(Now);

        Assert.True(Assert.Single(Rows(list)).Place?.Favourite);
    }
}
