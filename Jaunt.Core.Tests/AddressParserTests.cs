using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

public partial class AddressParserTests
{
    /// <summary>
    /// Each address as "World[?] District W.P extras", where ? marks a world taken from the listing.
    /// Joined by " ; ", or "-" when there is none.
    /// </summary>
    private static string P(string text, string? listedOn = "Lich")
    {
        var addresses = TestGazetteer.Parser.Parse(text, listedOn);
        return addresses.Count == 0 ? "-" : string.Join(" ; ", addresses.Select(Short));
    }

    private static string Short(HousingAddress a)
    {
        var parts = new List<string>
        {
            (a.World ?? "null") + (a.WorldFrom == WorldSource.Listing ? "?" : ""),
            a.District?.ToString() ?? "null",
            $"{a.Ward}.{a.Plot?.ToString() ?? "_"}",
        };
        if (a.Subdivision is { } s)
            parts.Add(s ? "sub" : "main");
        if (a.Apartment is { } apt)
            parts.Add($"apt{apt}");
        if (a.Room is { } room)
            parts.Add($"room{room}");
        return string.Join(' ', parts);
    }

    [Theory]
    [InlineData("Plot 30, 1st Ward Mist", "Lich? Mist 1.30")]
    [InlineData("Plot 30, 2nd Ward Mist", "Lich? Mist 2.30")]
    [InlineData("Plot 30, 3rd Ward Mist", "Lich? Mist 3.30")]
    [InlineData("5th Ward Plot 3 Mist", "Lich? Mist 5.3")] // an ordinal as the ad's first token
    [InlineData("Mist 第5, 12", "Lich? Mist 5.12")] // 第 marks the ward, so any gap before the plot will do
    [InlineData("ミスト5-12番地 qq rr Sagi", "Sagittarius Mist 5.12")] // 番地 is read, so the world is two words on
    public void WardForms(string text, string expected)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal(expected, P(text));
    }

    [Theory]
    [InlineData("Mist W5 P12 Topmast Room 3", "Lich? Mist 5.12 apt3")] // a room in an apartment building is an apartment
    [InlineData("Mist W5 P12 Room A", "Lich? Mist 5.12")] // a room needs a number
    [InlineData("Mist W5 P12 Room 0", "Lich? Mist 5.12 room0")]
    [InlineData("Mist W5 P12 0号室", "Lich? Mist 5.12 room0")]
    [InlineData("W5 P12 Room 3 Mist", "Lich? Mist 5.12 room3")]
    [InlineData("W5 P12 3号室 Mist", "Lich? Mist 5.12 room3")]
    [InlineData("Mist W5 P12 3号室 Sub", "Lich? Mist 5.12 sub room3")]
    [InlineData("Mist W5 Apt 1-24 qq rr Sagi", "Sagittarius Mist 5._ apt24")]
    [InlineData("W5 Apt 28 Mist", "Lich? Mist 5._ apt28")]
    [InlineData("W5 Apt 28号室 qq rr Mist", "Lich? Mist 5._ apt28")]
    [InlineData("Mist W5 P12 Apt 28号室", "Lich? Mist 5.12 apt28")]
    [InlineData("Mist W5 Apt qq", "Lich? Mist 5._")] // an apartment needs a number
    [InlineData("Mist W5 P12 Sub Sub Sub Sub Sub Sub Sub Sub Main", "Lich? Mist 5.12 sub")] // eight tokens of tail, no more
    [InlineData("Mist W5 P29/30 qq rr Sagi", "Sagittarius Mist 5.29 ; Sagittarius Mist 5.30")]
    [InlineData("Mist W2/30 qq rr Sagi", "Sagittarius Mist 2.30")]
    public void WhatFollowsThePlot(string text, string expected)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal(expected, P(text));
    }

    [Theory]
    [InlineData("Mist W5 P12 (Sub)(B1)", "Lich? Mist 5.12 sub roomB1")]
    [InlineData("Mist W5 P12 (Main)", "Lich? Mist 5.12 main")]
    [InlineData("Mist W5 P12 (AB12)", "Lich? Mist 5.12 roomAB12")] // four characters, the longest room code
    [InlineData("Mist W5 P12 (Sub1)", "Lich? Mist 5.12 roomSub1")] // a room code, not a subdivision
    [InlineData("Mist W5 P12 (B1 2)", "Lich? Mist 5.12")] // a room code's parts touch
    [InlineData("Mist W5 P12 (1é)", "Lich? Mist 5.12")] // and are ASCII letters and digits
    [InlineData("Mist W5 (B1)", "Lich? Mist 5._")] // a room needs a plot
    [InlineData("Mist W5 P12 (abc) (Sub", "Lich? Mist 5.12")] // an unclosed bracket is not read
    [InlineData("Mist W5 P12 (Sub qq qq qq qq qq qq qq qq qq)", "Lich? Mist 5.12 sub")] // ten tokens, the most a bracket holds
    public void Brackets(string text, string expected)
    {
        // revert-check: not revert-sensitive (kills surviving and uncovered mutants: pins existing behaviour)
        Assert.Equal(expected, P(text));
    }

    [Theory]
    [InlineData("Sagi W5 P12 Mist", "Sagittarius Mist 5.12")] // world before, district after
    [InlineData("W5 P12 Mist qq rr Sagi", "Sagittarius Mist 5.12")]
    [InlineData("W5 P12 Sagi qq rr Mist", "Sagittarius Mist 5.12")]
    [InlineData("W5 P12 Sagi Mist", "Sagittarius Mist 5.12")]
    [InlineData("Sagi qq qq qq qq Mist 5-12", "Lich? Mist 5.12")] // past a district, the world is at most three words back
    [InlineData("Sagi Mist W5 P12 ; Goblet W3 P4 qq qq qq qq Zalera", "Sagittarius Mist 5.12 ; Sagittarius Goblet 3.4")] // the last world given beats a full name elsewhere
    [InlineData("Lavender, Beds W5 P12", "Lich? null 5.12")] // a name's words are not split by punctuation
    [InlineData("Lavender.Beds W5 P12", "Lich? LavenderBeds 5.12")] // except a dot
    [InlineData("Mistɐ W5 P12", "Lich? Mist 5.12")] // U+0250 is past the Latin letters, so it doesn't join the word
    public void DistrictAndWorldAround(string text, string expected)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal(expected, P(text));
    }

    [Theory]
    [InlineData("at Sagi 6-11pm", "-")]
    [InlineData("at Sagi 6-51号室", "-")] // nor a room number
    [InlineData("Mist 5-12 (ST)", "Lich? Mist 5.12")] // a time word only after a space or nothing
    public void TimesAfterNumbers(string text, string expected)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal(expected, P(text));
    }

    [Fact]
    public void TheListingWorldIsNamedAsTheGameWritesIt()
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal("Lich? Mist 5.12", P("Mist W5 P12", "lich"));
    }

    [Fact]
    public void ANameDoesNotReachIntoTheAddressBefore()
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        // A district whose first word ends the address before it: the second address reads only "Hills"
        var parser = new AddressParser(new Gazetteer([new GameWorld("Lich", "Light", "EU")], [new(District.Shirogane, "Ward Hills")]));

        var addresses = parser.Parse("Plot 30, 5th Ward Hills W3 P4", "Lich");

        Assert.Equal([null, null], addresses.Select(a => a.District));
    }

    [Theory]
    [InlineData("Mist W5 P12 qq qq qq qq Twin", "TWIN Mist 5.12")] // a full name anywhere, even one two worlds share
    [InlineData("Lic Light Mist W5 P12", "Odin? Mist 5.12")] // a data centre from the game where the world would be
    [InlineData("Lic Dyn Mist W5 P12", "Odin? Mist 5.12")] // and one players use
    [InlineData("Mists W5 P12", "Odin? Mist 5.12")] // a district name players use
    [InlineData("Exl Mist W5 P12", "Excalibur Mist 5.12")] // and a world name
    public void TheGazetteerKnowsFullNamesDataCentresAndAliases(string text, string expected)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        // A new gazetteer, since the shared one is built before a mutant is switched on
        var parser = new AddressParser(new Gazetteer(
            [new GameWorld("Twin", "Primal", "NA"), new GameWorld("TWIN", "Light", "EU"), new GameWorld("Odin", "Light", "EU"), new GameWorld("Lich", "Light", "EU"),
                new GameWorld("Excalibur", "Primal", "NA")],
            [new(District.Mist, "Mist")]));

        Assert.Equal(expected, Short(Assert.Single(parser.Parse(text, "Odin"))));
    }

    [Theory]
    [InlineData("Lich LB W20 P28", "Lich LavenderBeds 20.28")]
    [InlineData("Odin /Goblet /Ward27 /Plot36", "Odin Goblet 27.36")]
    [InlineData("Alpha Emp W:27P:43", "Alpha Empyreum 27.43")]
    [InlineData("Alpha Emp W 22 - P 37", "Alpha Empyreum 22.37")]
    [InlineData("ODIN/EMP/W2/30", "Odin Empyreum 2.30")] // plot without a P
    [InlineData("Mat| Gob| W9|34", "Mateus Goblet 9.34")]
    [InlineData("Omega Goblet W6 P29/30", "Omega Goblet 6.29 ; Omega Goblet 6.30")]
    public void WardThenPlot(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("Alpha Mist W2 30", "Alpha Mist 2._")] // a bare plot needs / or |
    [InlineData("Alpha Mist W2-30", "Alpha Mist 2._")]
    [InlineData("Alpha Mist W2/30pm", "Alpha Mist 2._")] // a time, not a plot
    [InlineData("Alpha Mist W2 P3 / 4", "Alpha Mist 2.3 ; Alpha Mist 2.4")]
    [InlineData("Alpha Mist W2 P3 - 4", "Alpha Mist 2.3")] // only / joins a second plot
    public void BarePlotsNeedTheirSeparator(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("Phoenix at Lavender Beds, Plot 40, Ward 5", "Phoenix LavenderBeds 5.40")]
    [InlineData("Bryn, LB, P51 W11", "Brynhildr LavenderBeds 11.51")]
    [InlineData("Plot 30, 5th Ward, Goblet, Midgard", "Midgardsormr Goblet 5.30")]
    [InlineData("Plot 8 / 26th Ward Shirogane", "Lich? Shirogane 26.8")]
    [InlineData("Mist 5th Ward Plot 3", "Lich? Mist 5.3")]
    [InlineData("Mist 5 Ward Plot 3", "-")] // an ordinal needs its suffix
    [InlineData("Mist 5thWard Plot 3", "Lich? Mist 5.3")]
    public void PlotThenWardAndOrdinals(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("Lich Mist W30 P60", "Lich Mist 30.60")]
    [InlineData("Lich Mist W1 P1", "Lich Mist 1.1")]
    [InlineData("Lich Mist W31 P2", "-")]
    [InlineData("Lich Mist W0 P2", "-")]
    [InlineData("Lich Mist W5 P61", "Lich Mist 5._")] // the plot is dropped, the ward stays
    [InlineData("Lich Mist 31-2", "-")]
    [InlineData("Lich Mist 5-61", "-")]
    [InlineData("Lich Mist 5-0", "-")]
    [InlineData("Lich Mist W5 P1234567", "Lich Mist 5._")] // too long to be a number at all
    public void WardsAndPlotsMustBeInRange(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("Raiden-LB-3-28", "Raiden LavenderBeds 3.28")]
    [InlineData("Alpha Empy 6 12", "Alpha Empyreum 6.12")]
    [InlineData("Mana/Chocobo/Mist/17-17", "Chocobo Mist 17.17")]
    [InlineData("AFK CLUB BalGob28 P5", "Balmung Goblet 28.5")]
    [InlineData("Alpha Mist 11/6", "Alpha Mist 11.6")] // a slash too: no ad in the captures puts a date there
    [InlineData("Coeurl LB 16/46", "Coeurl LavenderBeds 16.46")]
    [InlineData("Raff-Shiro-9/24! Stop on in", "Rafflesia Shirogane 9.24")]
    [InlineData("Alpha - Shiro - 1 / 30", "Alpha Shirogane 1.30")]
    [InlineData("Light/Twin/lav. 19/36", "Twintania LavenderBeds 19.36")]
    [InlineData("10pm-2am EST Goblet | 17 | 43 50M Bingo", "Lich? Goblet 17.43")] // or a bar
    [InlineData("Cry/ Diabolos/ Mist/ 28/ 5. (18+) Gamba", "Diabolos Mist 28.5")] // an age in brackets is no room
    [InlineData("Alpha Mist 11/6pm", "-")] // still not before a time
    [InlineData("Alpha Mist 24/7", "-")] // always open
    [InlineData("Alpha Mist 24-7", "Alpha Mist 24.7")]
    [InlineData("Alpha Mist 24/8", "Alpha Mist 24.8")]
    [InlineData("Alpha Mist 23/7", "Alpha Mist 23.7")]
    [InlineData("Alpha Mist 8-11pm", "-")] // a time
    [InlineData("Alpha Mist 8-11 EST", "-")]
    [InlineData("Alpha Mist 8-11:30", "-")]
    [InlineData("Alpha Mist 8", "-")]
    [InlineData("Alpha Mist W8", "Alpha Mist 8._")]
    public void DistrictThenBareNumbers(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("Excl", "Excalibur")]
    [InlineData("Crl", "Coeurl")]
    [InlineData("Middy", "Midgardsormr")]
    [InlineData("Matues", "Mateus")]
    [InlineData("Mateaus", "Mateus")]
    [InlineData("CuChu", "Cuchulainn")] // two words, as a lower-case letter meets an upper-case one
    [InlineData("Cuchi", "Cuchulainn")]
    [InlineData("Cucho", "Cuchulainn")]
    [InlineData("Cucu", "Cuchulainn")]
    [InlineData("Cuchuliann", "Cuchulainn")]
    [InlineData("Saggi", "Sagittarius")]
    [InlineData("Saggitarius", "Sagittarius")]
    [InlineData("Sagitarius", "Sagittarius")]
    [InlineData("Omgea", "Omega")]
    [InlineData("Spriggin", "Spriggan")]
    [InlineData("Louisois", "Louisoix")]
    [InlineData("Phx", "Phoenix")]
    [InlineData("Zodik", "Zodiark")]
    [InlineData("Sepirot", "Sephirot")]
    [InlineData("Atoms", "Atomos")]
    [InlineData("Ruda", "Garuda")]
    [InlineData("Alx", "Alexander")]
    [InlineData("Pandemonium", "Pandaemonium")]
    public void AbbreviationsAndMisspellingsFromAdsNameTheirWorld(string written, string world) =>
        Assert.Equal($"{world} Mist 5.12", P($"{written} Mist W5 P12", world));

    [Theory]
    [InlineData("Balmung", "Balmung? Goblet 5.3")] // another region: a venue's name, not the world
    [InlineData("Ridill", "Pandaemonium Goblet 5.3")] // another world in its region
    [InlineData("Nowhere", "Pandaemonium Goblet 5.3")] // a listing world the gazetteer doesn't know
    public void MisspellingsNameTheirWorldOnlyInItsRegion(string listedOn, string expected) =>
        Assert.Equal(expected, P("PANDEMONIUM | Goblet W5 P3", listedOn));

    [Theory]
    [InlineData("Pandemonium Goblet W5 P3", "Ridill", "Pandaemonium Goblet 5.3")]
    [InlineData("Pandemonium Goblet W5 P3", "Balmung", "Balmung? Goblet 5.3")] // only in its region
    [InlineData("Pandemonium qq qq qq qq qq Goblet W5 P3", "Ridill", "Ridill? Goblet 5.3")] // and not trusted away from an address
    public void ANewGazetteerReadsMisspellings(string text, string listedOn, string expected)
    {
        // A new gazetteer, since the shared one is built before a mutant is switched on
        var parser = new AddressParser(new Gazetteer(
            [new GameWorld("Pandaemonium", "Mana", "JP"), new GameWorld("Ridill", "Gaia", "JP"), new GameWorld("Balmung", "Crystal", "NA")],
            [new(District.Goblet, "Goblet")]));

        Assert.Equal(expected, Short(Assert.Single(parser.Parse(text, listedOn))));
    }

    [Theory]
    [InlineData("Lich Mist W5 P3 (B1)", "Lich Mist 5.3 roomB1")]
    [InlineData("Lich Mist W5 P3 (B1+)", "Lich Mist 5.3")] // more than the code inside the brackets
    [InlineData("Lich Mist W5 P3 (#B1)", "Lich Mist 5.3")]
    public void ARoomCodeFillsItsBrackets(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("Gaia/Ifrit/6-51", "Ifrit null 6.51")]
    [InlineData("Ifrit 6 51", "-")] // after a world, only a dash
    [InlineData("Ifrit 6-11pm", "-")]
    public void WorldThenBareNumbers(string text, string expected) => Assert.Equal(expected, P(text, "Anima"));

    [Theory]
    [InlineData("Animaラベ21区16番地", "Anima LavenderBeds 21.16")]
    [InlineData("ゆに鯖ゴブ第23区32番地", "Unicorn Goblet 23.32")]
    [InlineData("メテオ/ベリアス/ラベ21区13", "Belias LavenderBeds 21.13")]
    [InlineData("マナパンデモゴブ27-10", "Pandaemonium Goblet 27.10")] // no spaces at all
    [InlineData("Belias ラベ10ー58", "Belias LavenderBeds 10.58")] // long-vowel mark as a dash
    [InlineData("Belias ラベ10ーー58", "-")]
    [InlineData("ＫｕｊａｔａＥｍｐｙｒｅｕｍ２１－４１", "Kujata Empyreum 21.41")] // full-width, run together
    [InlineData("パンデモ ゴブ27-10 16時close", "Pandaemonium Goblet 27.10")]
    [InlineData("パンデモ ゴブ19-5時", "-")]
    public void JapaneseWardsAndPlots(string text, string expected) => Assert.Equal(expected, P(text, "Anima"));

    [Theory]
    [InlineData("ー")] // at the start
    [InlineData("Mist 5ー")] // at the end
    [InlineData("Mist 5 ー12")] // nothing touching before
    public void ALongVowelMarkIsADashOnlyInsideAnAddress(string text)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal("-", P(text));
    }

    [Fact]
    public void JapaneseNamesAreKeptWholeInTheGazetteer()
    {
        // revert-check: not revert-sensitive (kills a surviving mutant: pins existing behaviour)
        // A new gazetteer, since the shared one is built before a mutant is switched on
        var parser = new AddressParser(new Gazetteer([new GameWorld("Lich", "Light", "EU")], [new(District.Shirogane, "シロガネ")]));

        Assert.Equal(District.Shirogane, Assert.Single(parser.Parse("シロガネ5-12", "Lich")).District);
    }

    [Theory]
    [InlineData("メテオベリエンピ2区52号室", "Belias Empyreum 2._ apt52")] // a room number after a ward is an apartment
    [InlineData("Ifrit エンピ6-51 4号室", "Ifrit Empyreum 6.51 room4")] // after a plot it is a room
    [InlineData("Gaia/Ifrit/6-51(若草) & 4号室", "Ifrit null 6.51 room4")]
    [InlineData("Alex/Mist30拡張アパ6号室", "Alexander Mist 30._ sub apt6")]
    [InlineData("Gungnir鯖ミスト30区拡張トップマスト53号室", "Gungnir Mist 30._ sub apt53")]
    [InlineData("マナIxion:ミスト14区表・トップマスト81号", "Ixion Mist 14._ main apt81")]
    [InlineData("ラムウミスト22-アパ1- 24", "Ramuh Mist 22._ apt24")] // building 1, room 24
    [InlineData("Ramuh ミスト22", "-")] // a bare ward needs an apartment after it
    [InlineData("Ramuh ミスト22区", "Ramuh Mist 22._")]
    [InlineData("Animaエンピ15‐2 個室001", "Anima Empyreum 15.2 room001")]
    [InlineData("槍鯖 シロガネ30-18【B1】", "Gungnir Shirogane 30.18 roomB1")]
    [InlineData("Anima ラベ18-48[地下]", "Anima LavenderBeds 18.48")] // no digit, so not a room
    [InlineData("Anima ラベ18-48【ABCDE1】", "Anima LavenderBeds 18.48")] // too long
    [InlineData("Anima ラベ18-48【B 1】", "Anima LavenderBeds 18.48")]
    [InlineData("Ifrit エンピ1-55(拡張街南東)", "Ifrit Empyreum 1.55 sub")]
    [InlineData("Ifrit エンピ1-55(拡張街南東", "Ifrit Empyreum 1.55")] // never closed
    public void JapaneseRoomsApartmentsAndSubdivisions(string text, string expected) => Assert.Equal(expected, P(text, "Anima"));

    [Theory]
    [InlineData("Shinryu ミスト9 トップマスト1-36 主不在", "Shinryu Mist 9._ apt36")] // wing 1, room 36; no 区 after the ward
    [InlineData("Anima ラベ30リリーヒルズ2-1", "Anima LavenderBeds 30._ sub apt1")] // wing 2 is the subdivision's
    [InlineData("マネキンで格安20万Gで無人販売中!AtomosMist30TheTopmast2-32 見学〇", "Atomos Mist 30._ sub apt32")]
    [InlineData("shinryu ミスト15 TheTopmast59 / 和風と緑", "Shinryu Mist 15._ apt59")]
    [InlineData("Pandemonium/Mist8/Topmast1-4 のんびり営業中", "Pandaemonium Mist 8._ apt4")]
    [InlineData("hadesミスト4区TheTopmast1-43 ご自由に", "Hades Mist 4._ apt43")]
    [InlineData("Gungnir Empyreum 24 Ingleside(アパルトメント) 1-34 主不在", "Gungnir Empyreum 24._ apt34")]
    [InlineData("トンベリエンピレアム8イングルサイド(拡張街)12 ss撮影", "Tonberry Empyreum 8._ sub apt12")]
    [InlineData("Gaia/Tiamat ミスト8-アパ表50", "Tiamat Mist 8._ main apt50")] // the side between アパ and its number
    [InlineData("Fae/LB/W23/Lily Hills #80 SFW", "Faerie LavenderBeds 23._ apt80")]
    [InlineData("Anima ミスト9 トップマスト90", "Anima Mist 9._ apt90")] // the highest
    [InlineData("Anima ミスト9 トップマスト1", "Anima Mist 9._ apt1")] // and lowest
    [InlineData("Anima ミスト9 トップマスト2-90", "Anima Mist 9._ sub apt90")]
    [InlineData("Anima ミスト9 トップマスト59 18:00〆", "Anima Mist 9._ apt59")] // a time after it, not a range
    [InlineData("Anima ミスト9 トップマスト59(月曜定休)", "Anima Mist 9._ apt59")] // a weekday, not a month
    [InlineData("Anima ミスト9 トップマスト42誰でもおいで", "Anima Mist 9._ apt42")]
    public void ABareNumberAfterAnApartmentBuildingIsARoom(string text, string expected) => Assert.Equal(expected, P(text, "Anima"));

    [Theory]
    [InlineData("トップマスト21時〆")] // a time
    [InlineData("トップマスト 9pm")]
    [InlineData("トップマスト10:30")]
    [InlineData("トップマスト1-4am")]
    [InlineData("トップマスト8-11")] // a range, as there is no wing 8
    [InlineData("トップマスト24/7")]
    [InlineData("トップマスト12月20日")] // a date
    [InlineData("トップマスト20日")]
    [InlineData("トップマスト30分")]
    [InlineData("トップマスト5名募集")] // a count
    [InlineData("トップマスト5人")]
    [InlineData("トップマスト2階")]
    [InlineData("トップマスト50万ギル")] // a price
    [InlineData("トップマスト2億")]
    [InlineData("トップマスト2件")]
    [InlineData("トップマスト3つ")]
    [InlineData("トップマスト3個")]
    [InlineData("トップマスト3台")]
    [InlineData("トップマスト3周")]
    [InlineData("トップマスト3回")]
    [InlineData("トップマスト50k")]
    [InlineData("Topmast 18+")] // an age
    [InlineData("Topmast 50 mil giveaway")]
    [InlineData("Topmast 50 m")]
    [InlineData("Topmast 50 k")]
    [InlineData("Topmast 5 min")]
    [InlineData("Topmast 5 mins")]
    [InlineData("トップマスト 5 名募集")]
    [InlineData("トップマスト91")] // past the last room
    [InlineData("トップマスト0")]
    [InlineData("トップマスト1-91")]
    [InlineData("トップマスト-59")]
    [InlineData("トップマスト1・2・12・23号室")] // several rooms
    public void ANumberAfterAnApartmentBuildingThatIsNoRoom(string text)
    {
        // revert-check: not revert-sensitive (near misses: text the new shapes must leave as it was)
        // A bare ward needs its apartment; a marked one is still an address, without one
        Assert.Equal("-", P("Anima ミスト9 " + text));
        Assert.Equal("Anima Mist 9._", P("Anima ミスト9区 " + text));
    }

    [Fact]
    public void ABareNumberAfterABuildingIsNoRoomOfAHouseOrASecondApartment()
    {
        // revert-check: not revert-sensitive (near misses: text the new shapes must leave as it was)
        Assert.Equal("Anima Mist 9.12", P("Anima ミスト9-12 トップマスト前 トップマスト59"));
        Assert.Equal("Anima Mist 9.12", P("Anima ミスト9-12 トップマスト 59"));
        Assert.Equal("Anima Mist 9._ apt15", P("Anima ミスト9 アパ15 トップマスト 59"));
    }

    [Theory]
    [InlineData("Valefor ラベ9区アパ1号棟41号室 主不在", "Valefor LavenderBeds 9._ apt41")] // wing 1, not apartment 1
    [InlineData("Durandal ミスト6アパ1号棟013 冬コーデ", "Durandal Mist 6._ apt13")]
    [InlineData("アレキ ゴブ5区ナナモ大風車2号棟4号室", "Alexander Goblet 5._ sub apt4")]
    [InlineData("エンピレアム 第19区 イングルサイド 1号棟 20号室 マネキン", "Anima? Empyreum 19._ apt20")]
    [InlineData("ミスト15/トップマスト1号棟/37号室/家主不在", "Anima? Mist 15._ apt37")]
    [InlineData("Kujataミスト4区トップマスト1棟39号室", "Kujata Mist 4._ apt39")]
    [InlineData("チョコボ エンピ 第13区イングルサイド1 18号室", "Chocobo Empyreum 13._ apt18")]
    [InlineData("Anima ミスト9区 トップマスト2 18号室", "Anima Mist 9._ sub apt18")]
    [InlineData("ラベ2区 リリ1号 62号室", "Anima? LavenderBeds 2._ apt62")]
    [InlineData("Anima ミスト9区 トップマスト2号 62号室", "Anima Mist 9._ sub apt62")]
    [InlineData("Anima ミスト9区 トップマスト2号室 3号室", "Anima Mist 9._ apt3")] // two rooms, not a wing
    [InlineData("Ramuh*ラベ30区/リリー1/26号室*放置", "Ramuh LavenderBeds 30._ apt26")]
    [InlineData("Anima ミスト9 トップマスト2 / 18号室", "Anima Mist 9._ sub apt18")]
    [InlineData("Anima ミスト9 トップマスト2/18号室", "Anima Mist 9._ sub apt18")]
    [InlineData("Anima ミスト9 トップマスト2 1号室", "Anima Mist 9._ sub apt1")]
    [InlineData("ミスト9アパ1号棟013 拡張", "Anima? Mist 9._ sub apt13")] // reading goes on just after the room
    [InlineData("ミスト9アパ1号棟24号室 qq rr Choco", "Chocobo Mist 9._ apt24")]
    [InlineData("Anima ミスト9 トップマスト3 18号室", "Anima Mist 9._ apt18")]
    [InlineData("Anima ミスト9区 アパ2号棟です", "Anima Mist 9._ sub")] // a wing with no room
    [InlineData("Typhon ミスト28区アパート2-10", "Typhon Mist 28._ sub apt10")]
    [InlineData("Anima ミスト9 アパ3-10", "Anima Mist 9._ apt10")] // there are only two wings
    [InlineData("Anima ミスト9 アパ2 10", "Anima Mist 9._ apt2")]
    public void WingsOfAnApartmentBuilding(string text, string expected) => Assert.Equal(expected, P(text, "Anima"));

    [Fact]
    public void ARoomNumberedZeroInAWingIsReadAsWritten()
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal("Anima Mist 9._ sub apt0", P("Anima ミスト9 アパ2-0"));
    }

    [Theory]
    [InlineData("Faerie, Lavender Beds, W30 Wing 2 A29 discord.gg/x We chill!", "Faerie LavenderBeds 30._ sub apt29")]
    [InlineData("ADA Shirogane Ward 30 Kobai Goten Wing 2 Room #42", "Adamantoise Shirogane 30._ sub apt42")]
    [InlineData("ADA Shirogane Ward 30 Kobai Wing 2 Room #42", "Adamantoise Shirogane 30._ sub apt42")]
    [InlineData("UNICORN / Lavender Beds / LilyHillssubdivision Ward 2 Wing 2 Room 48, Come on in", "Unicorn LavenderBeds 2._ sub apt48")]
    [InlineData("Mateus|Empy|Ward29|Wing1|Apt19", "Mateus Empyreum 29._ apt19")]
    [InlineData("Open now| Mal Shiro W10 Wing 1 Apt53", "Malboro Shirogane 10._ apt53")]
    [InlineData("Seraph-Mists- W 12- Wing 1- Apt.27", "Seraph Mist 12._ apt27")]
    [InlineData("Seraph-Mists- W 13- Topmast- Wing 1-Apt.27.", "Seraph Mist 13._ apt27")]
    [InlineData("famfrit, empyreum, w4, ingleside wing 1 room#40", "Famfrit Empyreum 4._ apt40")]
    [InlineData("Tonberry Shiro W15 Wing 1 Apartment Room 77 | OPEN NOW!", "Tonberry Shirogane 15._ apt77")]
    [InlineData("Come to Shiro apartment W10 Wing 1 Room 8 on excalibur", "Excalibur Shirogane 10._ apt8")]
    [InlineData("say a prayer a little?/ W1 Wing1 #16/Empyreum Garuda Elemental/Untill 2PM(+9", "Garuda Empyreum 1._ apt16")]
    [InlineData("W1 Ingleside Wing1#16 / Empyreum Garuda ElementalDC", "Garuda Empyreum 1._ apt16")]
    [InlineData("Siren/Shiro/W11/APT57/Wing 1. Very few rules.", "Siren Shirogane 11._ apt57")] // the wing after the apartment
    [InlineData("Siren/Shiro/W11/APT57/Wing 2. Very few rules.", "Siren Shirogane 11._ sub apt57")]
    [InlineData("Siren Shiro W11 Wing 2", "Siren Shirogane 11._ sub")] // a wing with no room
    [InlineData("Siren Shiro 11 Wing 2 Apt 57", "Siren Shirogane 11._ sub apt57")] // a bare ward, as an apartment follows
    [InlineData("W11 A57 Wing 2 qq rr Shiro", "Siren? Shirogane 11._ sub apt57")] // and just after the wing
    [InlineData("W11 Wing 2 A57 qq rr Shiro", "Siren? Shirogane 11._ sub apt57")] // reading goes on just after the room
    public void EnglishWingsOfAnApartmentBuilding(string text, string expected) => Assert.Equal(expected, P(text, "Siren"));

    [Theory]
    [InlineData("The Wyrm's Wing is open! Siren | Empy | Ward 3 | Plot 12", "Siren Empyreum 3.12")] // a venue's name
    [InlineData("Siren Empy W3 P12 Wing 2 Apt 5", "Siren Empyreum 3.12")] // a house has no wing
    [InlineData("Siren Empy W3 The Wing 2 drinks", "Siren Empyreum 3._")]
    [InlineData("Siren Empy W3 Wing #16", "Siren Empyreum 3._")] // there are only two wings
    [InlineData("Siren Empy W3 Wing 0 #16", "Siren Empyreum 3._")]
    [InlineData("Siren Empy W3 Wing 3 #16", "Siren Empyreum 3._")]
    [InlineData("Siren Empy W3 Wing / 2 #16", "Siren Empyreum 3._")]
    [InlineData("Siren Empy W3 Wings 2 #16", "Siren Empyreum 3._")]
    [InlineData("Siren Empy W3 Wing 1 9pm-12am", "Siren Empyreum 3._")] // a time, not a room
    [InlineData("Siren Empy W3 Wing 1 50 mil giveaway", "Siren Empyreum 3._")]
    [InlineData("W3 farm, wing 2 of 7", "-")] // the mount, at no address
    [InlineData("Siren Empy W3 Wing 1 18+ RP", "Siren Empyreum 3._")] // an age
    [InlineData("Siren Empy W3 A59 Wing 1 Room 3 is open", "Siren Empyreum 3._ apt59")] // the apartment is known
    public void AWingThatIsNoApartmentBuildings(string text, string expected)
    {
        // revert-check: not revert-sensitive (near misses: text the new shapes must leave as it was)
        Assert.Equal(expected, P(text, "Siren"));
    }

    [Theory]
    [InlineData("Carbuncle Mist 18 アパ1-59号室 W18-TheTopmastWing1-Rm59", "Carbuncle Mist 18._ apt59")]
    [InlineData("Carbuncle Mist 18 アパ1-59号室 W18-Rm59 Carbuncle", "Carbuncle Mist 18._ apt59")]
    [InlineData("Carbuncle Mist W18 S A59 or S W18 A59", "Carbuncle Mist 18._ sub apt59")]
    [InlineData("Carbuncle Mist W18 S A59 or W18 A59", "Carbuncle Mist 18._ sub apt59")] // the side left out
    public void AnApartmentWrittenAgainWithoutItsDistrictIsReadOnce(string text, string expected) => Assert.Equal(expected, P(text, "Garuda"));

    [Theory]
    [InlineData("W18 A59", "Garuda? null 18._ apt59")] // the ad's first
    [InlineData("Carbuncle Mist 18 アパ1-59号室 W18-Rm59 Garuda", "Carbuncle Mist 18._ apt59 ; Garuda null 18._ apt59")] // another world's
    [InlineData("Carbuncle Mist 18 アパ1-59号室 W18-Rm58", "Carbuncle Mist 18._ apt59 ; Carbuncle null 18._ apt58")] // another room
    [InlineData("Carbuncle Mist W18 A59 / W17 A59", "Carbuncle Mist 18._ apt59 ; Carbuncle null 17._ apt59")] // another ward
    [InlineData("Carbuncle Mist W18 A59 or S W18 A59", "Carbuncle Mist 18._ apt59 ; Carbuncle null 18._ sub apt59")] // the subdivision's building
    [InlineData("Carbuncle Mist W18 P5 / W18 P5/6", "Carbuncle Mist 18.5 ; Carbuncle null 18.5 ; Carbuncle null 18.6")] // houses
    [InlineData("Carbuncle Mist W18 A59 / Goblet W18 A59", "Carbuncle Mist 18._ apt59 ; Carbuncle Goblet 18._ apt59")] // another district
    public void AnAddressLikeTheOneBeforeIsStillRead(string text, string expected)
    {
        // revert-check: not revert-sensitive (near misses: text the new shapes must leave as it was)
        Assert.Equal(expected, P(text, "Garuda"));
    }

    [Theory]
    [InlineData("バハミスト拡張4区トップマスト80号室 主不在", "Bahamut Mist 4._ sub apt80")]
    [InlineData("Alexanderエンピレアム拡張街2区イングルサイド2号室", "Alexander Empyreum 2._ sub apt2")]
    [InlineData("Belias ミスト[拡張街] 30区 アパ29号室", "Belias Mist 30._ sub apt29")]
    [InlineData("アルテマ/ラベ/拡張 7区 38番地 個室5", "Ultima LavenderBeds 7.38 sub room5")]
    [InlineData("Anima ゴブ表第5区アパ7", "Anima Goblet 5._ main apt7")]
    [InlineData("エレatomosShiroganesubdivision21-39 フル禁断対応可", "Atomos Shirogane 21.39 sub")] // run into the district
    [InlineData("Lavender Beds / LilyHillssubdivision Ward 2 Room 48", "Anima? LavenderBeds 2._ sub apt48")]
    [InlineData("Valefor ミスト24区 拡張区トップマスト33 主放置多め", "Valefor Mist 24._ sub apt33")]
    [InlineData("fenrirラべ17拡アパ14", "Fenrir LavenderBeds 17._ sub apt14")]
    public void SubdivisionBesideTheWard(string text, string expected) => Assert.Equal(expected, P(text, "Anima"));

    [Theory]
    [InlineData("Valeforサーバー シロガネ一区21番地 21時まで開店中", "Valefor Shirogane 1.21")]
    [InlineData("Ultimaエンピ第四区イングル10号室", "Ultima Empyreum 4._ apt10")]
    [InlineData("ゴブレットビュート二区6番地", "Anima? Goblet 2.6")]
    [InlineData("ミスト九区6番地", "Anima? Mist 9.6")]
    [InlineData("ミスト十区6番地", "Anima? Mist 10.6")]
    [InlineData("ミスト十五区6番地", "Anima? Mist 15.6")]
    [InlineData("ミスト二十三区6番地", "Anima? Mist 23.6")]
    [InlineData("ミスト三十区6番地", "Anima? Mist 30.6")]
    [InlineData("ミスト三十一区6番地", "-")] // no such ward
    [InlineData("ミスト二三区6番地", "-")] // digits, not a number as it's said
    [InlineData("ミスト二十三四区6番地", "-")] // too long
    [InlineData("ミスト二階5区6番地", "-")] // only before 区
    [InlineData("ミスト一6番地", "-")]
    [InlineData("ミスト区6番地", "-")]
    public void KanjiWards(string text, string expected) => Assert.Equal(expected, P(text, "Anima"));

    [Theory]
    [InlineData("Carbuncle シロガネ26の30。普通の西洋風街並み", "Carbuncle Shirogane 26.30")]
    [InlineData("ラムウ ラベ 27の39", "Ramuh LavenderBeds 27.39")]
    [InlineData("Anima ラベ 27のP39", "-")] // の only between digits
    [InlineData("ハデス、シロガネ16ー13の2階〆未定", "Anima? Shirogane 16.13")] // the plot's second floor
    [InlineData("ラムウミスト22ーアパ1ー24にて", "Ramuh Mist 22._ apt24")] // a dash before アパ
    [InlineData("ベリアスミストー10拡張街トップマスト24", "Belias Mist 10._ sub apt24")] // and before the ward
    [InlineData("Mist 5ーP12", "Anima? Mist 5.12")]
    [InlineData("Belias ラベーー10-58", "-")] // one, not two
    [InlineData("Meteor Uni ゴブ 21_8 主不在", "Unicorn Goblet 21.8")]
    public void JoinersJapaneseAdsWriteBetweenNumbers(string text, string expected) => Assert.Equal(expected, P(text, "Anima"));

    [Theory]
    [InlineData("Mana Ixion鯖ラベ7-55 LT 16:00まで", "Ixion LavenderBeds 7.55")] // the zone is the next time's
    [InlineData("シロガネ17-43 LT1300閉店", "Anima? Shirogane 17.43")]
    [InlineData("シロガネ17-43 LT 閉店", "-")]
    [InlineData("シロガネ17-24 LT 16:00", "-")] // 24 can be an hour
    [InlineData("シロガネ17-25 LT 16:00", "Anima? Shirogane 17.25")]
    [InlineData("シロガネ9-30pm 16:00", "-")] // am and pm belong to the number before
    [InlineData("シロガネ9-30am 16:00", "-")]
    [InlineData("シロガネ9-30p 16:00", "-")]
    public void ATimeZoneAfterAPlotCanStartTheNextTime(string text, string expected) => Assert.Equal(expected, P(text, "Anima"));

    [Theory]
    [InlineData("ラベ", District.LavenderBeds)]
    [InlineData("ラべ", District.LavenderBeds)] // a hiragana べ, drawn like the katakana one
    [InlineData("らべ", District.LavenderBeds)]
    [InlineData("ラベンダー", District.LavenderBeds)]
    [InlineData("ラベンダ", District.LavenderBeds)]
    [InlineData("ラヘ", District.LavenderBeds)]
    [InlineData("ラへ", District.LavenderBeds)] // a hiragana へ
    [InlineData("Lavenderbed", District.LavenderBeds)]
    [InlineData("ゴブレ", District.Goblet)]
    [InlineData("ごぶ", District.Goblet)]
    [InlineData("エンピリアル", District.Empyreum)]
    [InlineData("ミス卜", District.Mist)] // the kanji 卜 for ト
    public void DistrictsAsJapaneseAdsSpellThem(string written, District district)
    {
        Assert.Equal($"Anima {district} 22.10", P($"Anima {written}22区10番", "Titan"));
        Assert.Equal($"Anima {district} 22.10", P($"Anima{written}22-10", "Titan"));
    }

    [Theory]
    [InlineData("ガル", "Garuda")]
    [InlineData("テュポ", "Typhon")]
    [InlineData("アルティマ", "Ultima")]
    [InlineData("あるてま", "Ultima")]
    [InlineData("デュラ", "Durandal")]
    [InlineData("イフ", "Ifrit")]
    [InlineData("ぱんでも", "Pandaemonium")]
    [InlineData("神龍", "Shinryu")]
    [InlineData("シンリュウ", "Shinryu")]
    [InlineData("ヴぁる", "Valefor")]
    public void WorldsAsJapaneseAdsSpellThem(string written, string world)
    {
        Assert.Equal($"{world} LavenderBeds 13.21", P($"{written}鯖ラベ13-21", "Anima"));
        Assert.Equal($"{world} LavenderBeds 13.21", P($"{written}ラベ13-21", "Anima"));
        Assert.Equal("Anima? LavenderBeds 13.21", P($"{written} 雑談 放置 ラベ13-21", "Anima")); // not a full name, so only beside an address
    }

    [Fact]
    public void AHiraganaLookAlikeInAWorldNameIsReadAsItsKatakana() =>
        Assert.Equal("Belias Goblet 22.31", P("メテオ べリアス ゴブ 22ー31", "Anima"));

    [Theory]
    [InlineData("トップマスト")]
    [InlineData("The Topmast")]
    [InlineData("ナナモ大風車")]
    [InlineData("ナナモ")]
    [InlineData("リリーヒルズ")]
    [InlineData("リリー")]
    [InlineData("リリヒル")]
    [InlineData("リリ")]
    [InlineData("イングルサイド")]
    [InlineData("イングル")]
    [InlineData("アパート")]
    [InlineData("アパルト")]
    public void ApartmentBuildingsAsJapaneseAdsSpellThem(string building) =>
        Assert.Equal("Anima Mist 9._ sub apt15", P($"Anima ミスト9{building}2-15号室"));

    [Theory]
    [InlineData("Anima ミスト9区アパ12(拡散希望)", "Anima Mist 9._ apt12")] // "please share", not the subdivision
    [InlineData("Anima ミスト9区アパ12 拡散希望", "Anima Mist 9._ apt12")]
    [InlineData("Anima ミスト9区 拡 アパ12", "Anima Mist 9._")] // 拡 must touch its アパ
    [InlineData("手数料ゼロ! ラベ5-12", "Anima? LavenderBeds 5.12")] // "no fee", not Zeromus
    [InlineData("ゼロ鯖 ラベ5-12", "Zeromus LavenderBeds 5.12")]
    [InlineData("ロスガル ラベ5-12", "Anima? LavenderBeds 5.12")] // a race, not Garuda
    [InlineData("スローライフ ラベ5-12", "Anima? LavenderBeds 5.12")] // "slow life", not Ifrit
    [InlineData("ァイフ ラベ5-12", "Anima? LavenderBeds 5.12")] // the first and last katakana
    [InlineData("ヺイフ ラベ5-12", "Anima? LavenderBeds 5.12")]
    [InlineData("メイドのイフ ラベ5-12", "Ifrit LavenderBeds 5.12")] // other kana don't run on into a name
    [InlineData("鯖イフ ラベ5-12", "Ifrit LavenderBeds 5.12")]
    [InlineData("誰でもおいでーガル ミスト1区", "Garuda Mist 1._")]
    [InlineData("ライフ/イフ ラベ5-12", "Ifrit LavenderBeds 5.12")]
    [InlineData("メテユニ シロガネ24ー41", "Unicorn Shirogane 24.41")] // after a short form of Meteor
    public void WordsThatOnlyContainAName(string text, string expected) => Assert.Equal(expected, P(text, "Anima"));

    [Theory]
    [InlineData("アイテムのラベル 5-12")] // only contains a district's letters
    [InlineData("ラベンダー色 5-12")]
    [InlineData("ゴブリン22-23")]
    [InlineData("ゴブスキン 12-9")]
    [InlineData("装備くらべ5-12")]
    [InlineData("ぁらべ5-12")] // the first and last hiragana
    [InlineData("ゖらべ5-12")]
    [InlineData("白銀 22-24")] // the raid tier, as well as another way to write Shirogane
    [InlineData("ラべ5-12時")] // a time
    [InlineData("ラベンダー 12-20時")]
    [InlineData("ミスト12月20日")] // a date
    [InlineData("ミスト 8:30-11:00")]
    [InlineData("ラベンダ 5-120万ギル")] // a price
    [InlineData("ミスト 100万 20セット")]
    [InlineData("ミストL5/35 or M6/36")] // a house for sale or wanted, by size: not a venue
    [InlineData("ゴブL13/43")]
    [InlineData("ミスト32L付き")]
    public void JapaneseTextThatIsNoAddress(string text)
    {
        // revert-check: not revert-sensitive (near misses: text the new shapes must leave as it was)
        Assert.Equal("-", P(text, "Anima"));
    }

    [Theory]
    [InlineData("Shirogane w1p21 room 3", "Lich? Shirogane 1.21 room3")]
    [InlineData("Rav LB W9 LHS Room#6", "Ravana LavenderBeds 9._ apt6")] // after a building name, an apartment
    [InlineData("LB W 22 Apt 28", "Lich? LavenderBeds 22._ apt28")]
    [InlineData("Lich Mist W3 P4 subdivision", "Lich Mist 3.4 sub")]
    public void RoomsAndApartments(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("Gob S W4 A15", "Lich? Goblet 4._ sub apt15")]
    [InlineData("Gob W4 A15", "Lich? Goblet 4._ apt15")]
    [InlineData("BRY GOB W4 S A15 star-burger.org", "Brynhildr Goblet 4._ sub apt15")] // S after the ward
    [InlineData("Gob W4S A15", "Lich? Goblet 4._ sub apt15")]
    [InlineData("Gob W4 S Apt 15", "Lich? Goblet 4._ sub apt15")]
    [InlineData("Gob W4's A15", "Lich? Goblet 4._")] // a possessive s is not the subdivision
    [InlineData("Gob W4 S/A15", "Lich? Goblet 4._")] // only a space may come between S and the apartment
    [InlineData("Gob W4 S 15", "Lich? Goblet 4._")] // S needs an apartment after it
    [InlineData("Gob W4 S Apt", "Lich? Goblet 4._")] // and the apartment a number
    [InlineData("Gob W4 P5 S A15", "Lich? Goblet 4.5")] // a house has no apartment
    [InlineData("Gob S W4 P5", "Lich? Goblet 4.5 sub")]
    [InlineData("Gob S/W4 P5", "Lich? Goblet 4.5")] // only a space may come between S and the ward
    [InlineData("Mist's W4 P5", "Lich? Mist 4.5")] // a possessive s is not the subdivision
    [InlineData("Gob W4 P5 A15", "Lich? Goblet 4.5")] // a house has no apartment
    [InlineData("Gob W4 A 15", "Lich? Goblet 4._")] // the A must touch its number
    [InlineData("Gob W4 A15-3", "Lich? Goblet 4._ apt3")] // building then room, as after Apt
    [InlineData("Gob W4 A0", "Lich? Goblet 4._ apt0")] // read as written, as Room 0 is
    [InlineData("Gob W4 S Apt 0", "Lich? Goblet 4._ sub apt0")]
    [InlineData("Gob one two three four five six S W4 A15", "Lich? Goblet 4._ sub apt15")] // the S isn't one of the 6 words skipped
    public void SingleLetterSubdivisionAndApartment(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("PRIMAL- EXCL-MIST-TMSub-W20-APT 18", "Excalibur Mist 20._ sub apt18")]
    [InlineData("Jenova - Mist - Topmast(sub) - W30 - Room #50 - Open until 4am (EST)", "Jenova Mist 30._ sub apt50")]
    [InlineData("Behe/Shiro-subdiv/ward23/apt12 go time", "Behemoth Shirogane 23._ sub apt12")]
    [InlineData("Aegis Shirogane Kobai Goten subd. apt W26 #3 AFK/chill", "Aegis Shirogane 26._ sub")]
    [InlineData("Mat LB W8 SUBD. APT #64", "Mateus LavenderBeds 8._ sub apt64")] // the same words after the ward
    [InlineData("mateus shiro w28 subdiv a84", "Mateus Shirogane 28._ sub apt84")]
    [InlineData("#16-Wing1-1st Ward/Empyreum Garuda ElementalDC", "Garuda Empyreum 1._ apt16")]
    [InlineData("#16 Ingleside Wing1,1st Ward Empyreum, Garuda ElementalDC", "Garuda Empyreum 1._ apt16")]
    [InlineData("a little?/ #16 Wing1 1st Ward / Empyreum Garuda", "Garuda Empyreum 1._ apt16")]
    [InlineData("#16 Wing2 1st Ward / Empyreum Garuda", "Garuda Empyreum 1._ sub apt16")]
    [InlineData("Room #63, W28, Lilly Hills, The Lvder Beds", "Excalibur? LavenderBeds 28._ apt63")]
    [InlineData("Empy Apt 90 Ingleside Sub W6", "Excalibur? Empyreum 6._ sub apt90")]
    [InlineData("Empy Ingleside Sub Apt 1 W6", "Excalibur? Empyreum 6._ sub apt1")]
    [InlineData("Empy Apt 5 Room 7 W6", "Excalibur? Empyreum 6._ apt7")] // the nearer
    [InlineData("Empy Wing 2 W6 Apt 3", "Excalibur? Empyreum 6._ sub apt3")]
    [InlineData("Empy Apt 5 Wing 2 W6", "Excalibur? Empyreum 6._ sub apt5")] // the apartment, then its wing
    [InlineData("Empy Wing 2 Room 5 W6", "Excalibur? Empyreum 6._ sub apt5")] // and the other way round
    [InlineData("Siren Empy #16 Wing1 W6", "Siren Empyreum 6._ apt16")] // the district just before
    [InlineData("Empy one two three four five six Room 5 W6", "Excalibur? Empyreum 6._ apt5")] // none of the 6 words skipped
    [InlineData("Siren Empy W5 P12 RP Sub W6 Apt 3", "Siren Empyreum 5.12 ; Siren null 6._ sub apt3")] // a word between them and the house before
    [InlineData("Empy one two three four five six Ingleside Sub W6 Apt 3", "Excalibur? Empyreum 6._ sub apt3")] // none of the 6 words skipped
    [InlineData("Siren Empy W5 P12 | RP | Empy Ingleside Sub W6 Apt 3", "Siren Empyreum 5.12 ; Siren Empyreum 6._ sub apt3")] // a later house's own
    public void TheSubdivisionWingOrApartmentBeforeTheWard(string text, string expected) => Assert.Equal(expected, P(text, "Excalibur"));

    [Theory]
    [InlineData("Siren Empy W5 P12 Wing 2, W6 Apt 3", "Siren Empyreum 5.12 ; Siren null 6._ apt3")] // the house before's wing
    [InlineData("Siren Empy W5 P12 Sub, W6 Apt 3", "Siren Empyreum 5.12 sub ; Siren null 6._ apt3")]
    [InlineData("Siren Empy W5 Apt 7 Sub, W6 Apt 3", "Siren Empyreum 5._ sub apt7 ; Siren null 6._ apt3")]
    [InlineData("Empy Room 5 Sub W6 P3", "Siren? Empyreum 6.3")] // a house has neither
    [InlineData("Empy Non-Sub W6 Apt 3", "Siren? Empyreum 6._ apt3")]
    [InlineData("Empy needs a sub! W6 Apt 3", "Siren? Empyreum 6._ apt3")] // another sentence
    [InlineData("Empy are you a sub? W6 Apt 3", "Siren? Empyreum 6._ apt3")]
    [InlineData("Empy sub and dom W6 Apt 3", "Siren? Empyreum 6._ apt3")] // not just before the ward
    [InlineData("Empy Sub W6 Main Apt 3", "Siren? Empyreum 6._ main apt3")] // what follows the ward counts first
    [InlineData("Empy Room 5 W6 Apt 3", "Siren? Empyreum 6._ apt3")]
    [InlineData("Empy Wing 3 W6 Apt 3", "Siren? Empyreum 6._ apt3")] // there are only two wings
    [InlineData("Empy Wing / 2 W6 Apt 3", "Siren? Empyreum 6._ apt3")]
    [InlineData("Empy Room / 5 W6", "Siren? Empyreum 6._")]
    [InlineData("Empy Room 0 W6", "Siren? Empyreum 6._")]
    [InlineData("Empy Room 91 W6", "Siren? Empyreum 6._")]
    [InlineData("Empy dom/sub W6 Apt 3", "Siren? Empyreum 6._ apt3")]
    [InlineData("Empy come in #16, W6", "Siren? Empyreum 6._")] // without a wing, any number
    [InlineData("Empy the #1 Ingleside, W6", "Siren? Empyreum 6._")]
    [InlineData("Empy 16 Wing1 W6", "Siren? Empyreum 6._")] // nor is a bare one a room
    public void WhatIsNotTheWardsSubdivisionWingOrApartment(string text, string expected)
    {
        // revert-check: not revert-sensitive (near misses: text the new shapes must leave as it was)
        Assert.Equal(expected, P(text, "Siren"));
    }

    [Theory]
    [InlineData("#16 Wing11st Ward/Empyreum Garuda", "-")] // "Wing1 1st", not ward 11
    [InlineData("Empyreum Wing12nd Ward", "-")]
    [InlineData("Empyreum Wing13rd Ward", "-")]
    [InlineData("Empyreum 10st Ward", "Siren? Empyreum 10._")]
    [InlineData("Empyreum 11th Ward", "Siren? Empyreum 11._")]
    [InlineData("Empyreum 13th Ward", "Siren? Empyreum 13._")]
    [InlineData("Empyreum 14nd Ward", "Siren? Empyreum 14._")]
    [InlineData("Empyreum 21st Ward", "Siren? Empyreum 21._")]
    public void ElevenToThirteenAreOrdinalsOnlyWithTh(string text, string expected) => Assert.Equal(expected, P(text, "Siren"));

    [Theory]
    [InlineData("Ward 2", "-")] // a ward alone needs a district
    [InlineData("Lavender Beds - x10 y15 - Ward 2 - Omega", "Omega LavenderBeds 2._")]
    [InlineData("W5 P3", "Lich? null 5.3")]
    public void WardOnlyNeedsADistrict(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("Dia♥Gobby♥w1♥p4", "Diabolos Goblet 1.4")] // nearest is the district
    [InlineData("Gobby Empy W17 - P 37", "Goblin Empyreum 17.37")] // then the world
    [InlineData("CRYSTAL / GOB / SHIRO / W25 P31", "Goblin Shirogane 25.31")]
    [InlineData("Crystal, Dia, w20 Plot 38", "Diabolos null 20.38")]
    [InlineData("Materia-LB-W22-p36", "Balmung? LavenderBeds 22.36")] // a data centre where the world goes
    [InlineData("Twin Materia-LB-W22-p36", "Balmung? LavenderBeds 22.36")]
    [InlineData("DR/ Pri/Exl/Lav Bed/W25/P6", "Excalibur LavenderBeds 25.6")]
    [InlineData("HypMist W18P35", "Hyperion Mist 18.35")] // split where the case changes
    [InlineData("TheLavenderBeds W1 P2", "Balmung? LavenderBeds 1.2")]
    [InlineData("ALPHA The Goblet W13 P11", "Alpha Goblet 13.11")]
    [InlineData("Jenova Lav.Beds W8 P58", "Jenova LavenderBeds 8.58")]
    [InlineData("Primal/Excal/LavB/W25/P6", "Excalibur LavenderBeds 25.6")]
    [InlineData("Crystal Goblet Zalera W7 P5", "Zalera Goblet 7.5")] // the district before the world
    [InlineData("Mist Lich W7 P5", "Lich Mist 7.5")]
    [InlineData("Mist Twin Lich W7 P5", "Lich Mist 7.5")] // the nearest world
    public void DistrictIsNearestThenWorld(string text, string expected) => Assert.Equal(expected, P(text, "Balmung"));

    [Theory]
    [InlineData("Mist a b c d e f W1 P2", "Lich? Mist 1.2")] // six words between
    [InlineData("Mist a b c d e f g W1 P2", "Lich? null 1.2")] // seven is too far
    [InlineData("Twin x y z Mist W1 P2", "Twintania Mist 1.2")] // three words before the district
    [InlineData("Twin w x y z Mist W1 P2", "Lich? Mist 1.2")]
    [InlineData("Mist x y z Twin W1 P2", "Twintania Mist 1.2")] // three words before the world
    [InlineData("Mist w x y z Twin W1 P2", "Twintania null 1.2")]
    [InlineData("Grand Library open W8 P45 Mist Sagi", "Sagittarius Mist 8.45")] // after, when none before
    [InlineData("Mist W8 P45 open stage Twin", "Twintania Mist 8.45")] // but only just after
    [InlineData("Mist W8 P45 open stage now Twin", "Lich? Mist 8.45")]
    public void DistrictAndWorldMustBeNearby(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("ハウス公開:ユニらべ8-36、あにゴブ6-35、あすエンピ26-47",
        "Unicorn LavenderBeds 8.36 ; Anima Goblet 6.35 ; Asura Empyreum 26.47")] // each house its own world
    [InlineData("ぱんゴブ17-35&24-49、まさミスト2-35&エンピ19-60、バハゴブ13-5",
        "Pandaemonium Goblet 17.35 ; Masamune Mist 2.35 ; Masamune Empyreum 19.60 ; Bahamut Goblet 13.5")] // バハ is the next house's
    [InlineData("Masa-Empy19-60&Mist2-35 Baha-Gob13-5", "Masamune Empyreum 19.60 ; Masamune Mist 2.35 ; Bahamut Goblet 13.5")]
    [InlineData("、とあすエンピ26-47", "Lich? Empyreum 26.47")] // the end of a longer word
    [InlineData("、あ すエンピ26-47", "Lich? Empyreum 26.47")] // not one word
    [InlineData("Mist W8 P45 Sagi Gob 3-4", "Lich? Mist 8.45 ; Sagittarius Goblet 3.4")] // a world before the next district and ward
    public void EachHouseInAListKeepsItsOwnWorld(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("デュラミスト10区 アパ拡張26号室/アパ80号室", "Durandal Mist 10._ sub apt26 ; Durandal Mist 10._ apt80")]
    [InlineData("デュラミスト10区拡張アパ26/ミストアパ80", "Durandal Mist 10._ sub apt26 ; Durandal Mist 10._ apt80")]
    [InlineData("Ifrit Mist W10 Apt 26、Apt 80 Sub", "Ifrit Mist 10._ apt26 ; Ifrit Mist 10._ sub apt80")]
    [InlineData("デュラミスト10区アパ26/ゴブアパ80", "Durandal Mist 10._ apt26")] // another district names no ward
    [InlineData("デュラミスト10区アパ26 アパ80", "Durandal Mist 10._ apt26")] // not a list
    [InlineData("デュラミスト10区アパ26/ミスト", "Durandal Mist 10._ apt26")]
    [InlineData("デュラミスト10区アパ26/アパ1234567", "Durandal Mist 10._ apt26")] // no apartment number for the second
    [InlineData("デュラミスト10-5 アパ1/アパ80", "Durandal Mist 10.5 apt1")] // a house before it, not an apartment
    public void EachOfTwoApartmentsInOneWard(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("Ult Mist W1 P2", "Ultros", "Ultros Mist 1.2")] // prefixes resolve in the listing's region
    [InlineData("Ult Mist W1 P2", "Anima", "Ultima Mist 1.2")]
    [InlineData("Ult Mist W1 P2", null, "null? Mist 1.2")] // ambiguous anywhere
    [InlineData("Ult Mist W1 P2", "Lich", "Lich? Mist 1.2")] // none in the region, several elsewhere
    [InlineData("Sagi Mist W1 P2", "Ultros", "Sagittarius Mist 1.2")] // none in the region, one elsewhere
    [InlineData("Ul Mist W1 P2", "Ultros", "Ultros? Mist 1.2")] // too short
    [InlineData("10m gil Mist W1 P2", "Ultros", "Ultros? Mist 1.2")] // a common word
    [InlineData("Ultima Mist W1 P2", "Ultros", "Ultima Mist 1.2")] // full names resolve anywhere
    [InlineData("Mist W1 P2", "Nowhere", "Nowhere? Mist 1.2")] // an unknown listing world passes through
    public void WorldPrefixes(string text, string? listedOn, string expected) => Assert.Equal(expected, P(text, listedOn));

    [Theory]
    [InlineData("Gaia/Tiamat/Goblet 20-30 のレポリット水族館、Mist 3-34", "Tiamat Goblet 20.30 ; Tiamat Mist 3.34")] // second inherits the first's world
    [InlineData("Goblet 20-30 x、Mist 3-34", "Lich? Goblet 20.30 ; Lich? Mist 3.34")] // not a listing world
    [InlineData("[Mateus・FC] FLORETTE Open Recruitment Roleplay・Content・Community Apply: LB・W6・P33", "Mateus LavenderBeds 6.33")] // a full name anywhere
    [InlineData("Raff club open now, come along to LB W6 P33", "Lich? LavenderBeds 6.33")] // but not a prefix
    public void WorldsFromElsewhereInTheAd(string text, string expected) => Assert.Equal(expected, P(text));

    [Fact]
    public void TextWithNoAddressGivesNone()
    {
        Assert.Equal("-", P(""));
        Assert.Equal("-", P("Med House in Empyreum. LF new members"));
        Assert.Equal("-", P("DJ's Saber-Shiro-Rans 9P-1A CST w/ prizes"));
    }
}
