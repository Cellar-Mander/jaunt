using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>
/// One row per name in <see cref="CommunityAliases"/>, written out rather than read from the
/// table, so a name emptied or misspelt there fails its row.
/// </summary>
public partial class AddressParserTests
{
    [Theory]
    [InlineData("イージス", "Aegis")]
    [InlineData("アトモス", "Atomos")]
    [InlineData("カーバンクル", "Carbuncle")]
    [InlineData("ガルーダ", "Garuda")]
    [InlineData("グングニル", "Gungnir")]
    [InlineData("槍", "Gungnir")]
    [InlineData("クジャタ", "Kujata")]
    [InlineData("トンベリ", "Tonberry")]
    [InlineData("テュポーン", "Typhon")]
    [InlineData("テュポ", "Typhon")]
    [InlineData("ガル", "Garuda")]
    [InlineData("アレキサンダー", "Alexander")]
    [InlineData("アレキ", "Alexander")]
    [InlineData("バハムート", "Bahamut")]
    [InlineData("バハ", "Bahamut")]
    [InlineData("デュランダル", "Durandal")]
    [InlineData("フェンリル", "Fenrir")]
    [InlineData("イフリート", "Ifrit")]
    [InlineData("リディル", "Ridill")]
    [InlineData("ティアマット", "Tiamat")]
    [InlineData("アルテマ", "Ultima")]
    [InlineData("アルティマ", "Ultima")]
    [InlineData("あるてま", "Ultima")]
    [InlineData("デュラ", "Durandal")]
    [InlineData("イフ", "Ifrit")]
    [InlineData("アニマ", "Anima")]
    [InlineData("アスラ", "Asura")]
    [InlineData("チョコボ", "Chocobo")]
    [InlineData("ハーデス", "Hades")]
    [InlineData("イクシオン", "Ixion")]
    [InlineData("マサムネ", "Masamune")]
    [InlineData("パンデモニウム", "Pandaemonium")]
    [InlineData("パンデモ", "Pandaemonium")]
    [InlineData("ぱんでも", "Pandaemonium")]
    [InlineData("タイタン", "Titan")]
    [InlineData("ベリアス", "Belias")]
    [InlineData("ベリ", "Belias")]
    [InlineData("マンドラゴラ", "Mandragora")]
    [InlineData("マンドラ", "Mandragora")]
    [InlineData("ラムウ", "Ramuh")]
    [InlineData("神竜", "Shinryu")]
    [InlineData("神龍", "Shinryu")]
    [InlineData("シンリュウ", "Shinryu")]
    [InlineData("ユニコーン", "Unicorn")]
    [InlineData("ユニ", "Unicorn")]
    [InlineData("ゆに", "Unicorn")]
    [InlineData("ヴァルファーレ", "Valefor")]
    [InlineData("ヴァル", "Valefor")]
    [InlineData("用心棒", "Yojimbo")]
    [InlineData("ゼロムス", "Zeromus")]
    [InlineData("ヴぁる", "Valefor")]
    [InlineData("ゼロ鯖", "Zeromus")]
    [InlineData("Exl", "Excalibur")]
    [InlineData("Gobby", "Goblin")]
    public void WorldNamesPlayersUseNameTheirWorld(string written, string world)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal($"{world} Mist 5.12", P($"{written} Mist W5 P12"));
    }

    [Theory]
    [InlineData("イージス", "Aegis")]
    [InlineData("アトモス", "Atomos")]
    [InlineData("カーバンクル", "Carbuncle")]
    [InlineData("ガルーダ", "Garuda")]
    [InlineData("グングニル", "Gungnir")]
    [InlineData("クジャタ", "Kujata")]
    [InlineData("トンベリ", "Tonberry")]
    [InlineData("テュポーン", "Typhon")]
    [InlineData("アレキサンダー", "Alexander")]
    [InlineData("バハムート", "Bahamut")]
    [InlineData("デュランダル", "Durandal")]
    [InlineData("フェンリル", "Fenrir")]
    [InlineData("イフリート", "Ifrit")]
    [InlineData("リディル", "Ridill")]
    [InlineData("ティアマット", "Tiamat")]
    [InlineData("アルテマ", "Ultima")]
    [InlineData("アニマ", "Anima")]
    [InlineData("アスラ", "Asura")]
    [InlineData("チョコボ", "Chocobo")]
    [InlineData("ハーデス", "Hades")]
    [InlineData("イクシオン", "Ixion")]
    [InlineData("マサムネ", "Masamune")]
    [InlineData("パンデモニウム", "Pandaemonium")]
    [InlineData("タイタン", "Titan")]
    [InlineData("ベリアス", "Belias")]
    [InlineData("マンドラゴラ", "Mandragora")]
    [InlineData("ラムウ", "Ramuh")]
    [InlineData("神竜", "Shinryu")]
    [InlineData("ユニコーン", "Unicorn")]
    [InlineData("ヴァルファーレ", "Valefor")]
    [InlineData("用心棒", "Yojimbo")]
    [InlineData("ゼロムス", "Zeromus")]
    public void AFullJapaneseWorldNameCountsAnywhereInTheAd(string written, string world)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal($"{world} Mist 5.12", P($"Mist W5 P12 qq qq qq qq {written}"));
    }

    [Theory]
    [InlineData("槍")]
    [InlineData("テュポ")]
    [InlineData("バハ")]
    [InlineData("ゼロ鯖")]
    public void AJapaneseAbbreviationCountsOnlyNearTheAddress(string written)
    {
        // revert-check: not revert-sensitive (pins existing behaviour: the contrast to full names)
        Assert.Equal("Lich? Mist 5.12", P($"Mist W5 P12 qq qq qq qq {written}"));
    }

    [Theory]
    [InlineData("Dyn")]
    [InlineData("Dyna")]
    [InlineData("Cry")]
    [InlineData("Crys")]
    [InlineData("Pri")]
    [InlineData("Ele")]
    [InlineData("DC")]
    [InlineData("マナ")]
    [InlineData("メテオ")]
    [InlineData("メテ")]
    [InlineData("エレ")]
    [InlineData("ガイア")]
    public void ADataCentreWhereTheWorldWouldBeMeansTheAdNamesNone(string written)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal("Lich? Mist 5.12", P($"Sagi {written} Mist W5 P12"));
    }

    [Theory]
    [InlineData("Mists", District.Mist)]
    [InlineData("ミスト", District.Mist)]
    [InlineData("Lavender Beds", District.LavenderBeds)]
    [InlineData("Lavender Bed", District.LavenderBeds)]
    [InlineData("Lav Beds", District.LavenderBeds)]
    [InlineData("Lav Bed", District.LavenderBeds)]
    [InlineData("Lav B", District.LavenderBeds)]
    [InlineData("Lav", District.LavenderBeds)]
    [InlineData("LB", District.LavenderBeds)]
    [InlineData("ラベ", District.LavenderBeds)]
    [InlineData("Lavenderbed", District.LavenderBeds)]
    [InlineData("Lvder Beds", District.LavenderBeds)]
    [InlineData("らべ", District.LavenderBeds)]
    [InlineData("ラベンダー", District.LavenderBeds)]
    [InlineData("ラベンダ", District.LavenderBeds)]
    [InlineData("ラヘ", District.LavenderBeds)]
    [InlineData("Goblet", District.Goblet)]
    [InlineData("Gob", District.Goblet)]
    [InlineData("Gobby", District.Goblet)]
    [InlineData("ゴブレット", District.Goblet)]
    [InlineData("ゴブ", District.Goblet)]
    [InlineData("ゴブレ", District.Goblet)]
    [InlineData("ごぶ", District.Goblet)]
    [InlineData("Shiro", District.Shirogane)]
    [InlineData("Empy", District.Empyreum)]
    [InlineData("Emp", District.Empyreum)]
    [InlineData("Em", District.Empyreum)]
    [InlineData("Emperyum", District.Empyreum)]
    [InlineData("エンピ", District.Empyreum)]
    [InlineData("エンピリアル", District.Empyreum)]
    public void DistrictNamesPlayersUseNameTheirDistrict(string written, District district)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal($"Sagittarius {district} 5.12", P($"Sagi {written} W5 P12"));
    }

    [Theory]
    [InlineData("トップマスト")]
    [InlineData("リリーヒルズ")]
    [InlineData("スルタンズブレス")]
    [InlineData("紅梅御殿")]
    [InlineData("イングルサイド")]
    [InlineData("Topmast")]
    [InlineData("Lily Hills")]
    [InlineData("Lilly Hills")]
    [InlineData("Sultana's Breath")]
    [InlineData("Sultana’s Breath")] // a typographic apostrophe
    [InlineData("Kobai Goten")]
    [InlineData("Kobai")]
    [InlineData("Ingleside")]
    [InlineData("The Topmast")]
    [InlineData("ナナモ大風車")]
    [InlineData("ナナモ")]
    [InlineData("リリー")]
    [InlineData("リリヒル")]
    [InlineData("リリ")]
    [InlineData("イングル")]
    [InlineData("LHS")]
    [InlineData("RHS")]
    public void ARoomInAnApartmentBuildingIsAnApartment(string building)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal("Lich? Mist 5.12 apt3", P($"Mist W5 P12 {building} Room 3"));
    }

    [Fact]
    public void AnAdThatNamesSultanasBreathGetsItsApartment()
    {
        // From an ad: the apostrophe kept the building's name from being read, and the room after it with it
        Assert.Equal("Malboro Goblet 16._ sub apt11", P("Mal/Gob/W16/Sultana's breath sub rm 11 -"));
    }

    [Theory]
    [InlineData("ミスト5区 12", "Lich? Mist 5.12")] // 区
    [InlineData("Mist 第5, 12", "Lich? Mist 5.12")] // 第
    [InlineData("ミスト5-12番地 qq rr Sagi", "Sagittarius Mist 5.12")] // 番地
    [InlineData("ミスト5-12番 qq rr Sagi", "Sagittarius Mist 5.12")] // 番
    [InlineData("Mist W5 P12 3号室", "Lich? Mist 5.12 room3")] // 号室
    [InlineData("Mist W5 P12 3号", "Lich? Mist 5.12 room3")] // 号
    [InlineData("ミスト5 アパ2号棟41号室", "Lich? Mist 5._ sub apt41")] // 号棟
    [InlineData("ミスト5 アパ2棟41号室", "Lich? Mist 5._ sub apt41")] // 棟
    [InlineData("Mist W30 Wing 2 A29", "Lich? Mist 30._ sub apt29")] // Wing
    [InlineData("Mist W5 アパ 28", "Lich? Mist 5._ apt28")]
    [InlineData("Mist W5 アパルトメント 28", "Lich? Mist 5._ apt28")]
    [InlineData("Mist W5 アパート 28", "Lich? Mist 5._ apt28")]
    [InlineData("Mist W5 アパルト 28", "Lich? Mist 5._ apt28")]
    [InlineData("Mist W5 Apt 28", "Lich? Mist 5._ apt28")]
    [InlineData("Mist W5 Apartment 28", "Lich? Mist 5._ apt28")]
    [InlineData("Mist W5 P12 個室 3", "Lich? Mist 5.12 room3")]
    [InlineData("Mist W5 P12 Room 3", "Lich? Mist 5.12 room3")]
    [InlineData("Mist W5 P12 Rm 3", "Lich? Mist 5.12 room3")]
    [InlineData("Mist W5 P12 拡張", "Lich? Mist 5.12 sub")]
    [InlineData("Mist W5 P12 拡張街", "Lich? Mist 5.12 sub")]
    [InlineData("Mist W5 P12 拡張区", "Lich? Mist 5.12 sub")]
    [InlineData("Mist W5 P12 Subdivision", "Lich? Mist 5.12 sub")]
    [InlineData("Mist W5 P12 Sub", "Lich? Mist 5.12 sub")]
    [InlineData("Mist W5 P12 Subd", "Lich? Mist 5.12 sub")]
    [InlineData("Mist W5 P12 Subdiv", "Lich? Mist 5.12 sub")]
    [InlineData("Mist W5 P12 表", "Lich? Mist 5.12 main")]
    [InlineData("Mist W5 P12 Main", "Lich? Mist 5.12 main")]
    public void AddressWordsPlayersUseAreRead(string text, string expected)
    {
        // revert-check: not revert-sensitive (kills surviving mutants: pins existing behaviour)
        Assert.Equal(expected, P(text));
    }

    [Theory]
    [InlineData("あに", "Anima")]
    [InlineData("アニ", "Anima")]
    [InlineData("あす", "Asura")]
    [InlineData("ぱん", "Pandaemonium")]
    [InlineData("まさ", "Masamune")]
    [InlineData("マサ", "Masamune")]
    [InlineData("ばは", "Bahamut")]
    public void ATwoKanaWorldNameCountsJoinedOntoTheDistrict(string written, string world)
    {
        Assert.Equal($"{world} Mist 5.12", P($"、{written}ミスト5-12"));
        Assert.Equal("Lich? Mist 5.12", P($"、{written} ミスト5-12")); // not apart from it
        Assert.Equal("Lich? Mist 5.12", P($"ミスト5-12 {written}")); // nor after the address
    }
}
