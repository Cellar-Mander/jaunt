using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>Times, ranges, closing times and zones in <see cref="OpeningTimes.Parse"/>.</summary>
public class OpeningTimesClockTests
{
    private static readonly DateOnly Seen = new(2026, 11, 5);

    private static string P(string text) => OpeningTimesFormat.Describe(OpeningTimes.Parse(text, Seen));

    [Theory]
    [InlineData("@ 9pm", "21:00-")]
    [InlineData("07.00pm ST", "19:00- ST")] // a dot between hour and minutes, with PM
    [InlineData("12am ET", "00:00- ET")]
    [InlineData("12pm", "12:00-")]
    [InlineData("17 ST", "17:00- ST")]
    [InlineData("9 ST", "21:00- ST")] // a bare hour is evening
    [InlineData("09:00 ST", "09:00- ST")] // unless written with a leading zero
    [InlineData("0:30 ST", "00:30- ST")]
    [InlineData("12 ST", "12:00- ST")] // a bare 12 is noon
    [InlineData("7:59 ST", "19:59- ST")]
    [InlineData("10.30 pm", "22:30-")] // a dotted time with a spaced PM
    [InlineData("10.30 am", "10:30-")]
    [InlineData("10.30pm", "22:30-")]
    [InlineData("8pm 9pm", "20:00- ; 21:00-")] // reading goes on straight after a time
    public void SingleTimes(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("6MST", "18:00- MST")]
    [InlineData("OPEN@12amET", "00:00- ET")] // AM and the zone joined
    [InlineData("10:30EST", "22:30- EST")]
    [InlineData("20ST", "20:00- ST")]
    [InlineData("9 AEDT", "21:00- AEDT")]
    [InlineData("9 aedt", "21:00- AEDT")] // zone upper-cased
    [InlineData("10pEST", "22:00- EST")]
    [InlineData("10pmEST", "22:00- EST")]
    [InlineData("10aPT", "10:00- PT")]
    [InlineData("10aEST", "22:00- AEST")] // AEST is a zone, so it wins over A then EST
    [InlineData("Fri 21st 9pm", "21:00-")] // only 9pm, not 21:00 ST
    [InlineData("21ST", "21:00- ST")] // upper case is server time
    [InlineData("2st", "14:00- ST")] // only 1 and 21 take "st" as ordinals
    [InlineData("1:30st", "13:30- ST")]
    public void ZonesAreReadAfterTheTime(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("W30 P52")] // ward and plot
    [InlineData("Gob 14-35")] // a bare range with no AM, PM, zone or minutes
    [InlineData("Raffle21m 10M Glam")]
    [InlineData("FC@2 thanks")] // party size
    [InlineData("W:27P:43")]
    [InlineData("discord.gg/7FYG4 prtk.gg/56485")]
    [InlineData("10.3")] // a dot needs AM or PM
    [InlineData("25 ST")] // not an hour
    [InlineData("13pm")]
    [InlineData("7:60 ST")] // not minutes; the bare 7 is then no time either
    [InlineData("8 to 11")]
    public void NumbersThatAreNotTimes(string text) => Assert.Equal("", P(text));

    [Theory]
    [InlineData("ST")]
    [InlineData("UTC")]
    [InlineData("GMT")]
    [InlineData("BST")]
    [InlineData("CET")]
    [InlineData("CEST")]
    [InlineData("ET")]
    [InlineData("EST")]
    [InlineData("EDT")]
    [InlineData("CT")]
    [InlineData("CST")]
    [InlineData("CDT")]
    [InlineData("MT")]
    [InlineData("MST")]
    [InlineData("MDT")]
    [InlineData("PT")]
    [InlineData("PST")]
    [InlineData("PDT")]
    [InlineData("AET")]
    [InlineData("AEST")]
    [InlineData("AEDT")]
    [InlineData("ACST")]
    [InlineData("ACDT")]
    [InlineData("AWST")]
    [InlineData("NZST")]
    [InlineData("NZDT")]
    [InlineData("JST")]
    public void EveryZoneIsRead(string zone) => Assert.Equal($"20:00- {zone}", P($"8pm {zone.ToLowerInvariant()}"));

    [Theory]
    [InlineData("20時", "20:00-")]
    [InlineData("31時", "")] // beyond 30 is not an hour
    [InlineData("4・8 PM", "20:00-")] // the katakana middle dot is not Japanese text, so 8 PM is evening
    [InlineData("喫茶 7:00~9:00", "07:00-09:00")] // Japanese text is on the 24-hour clock
    [InlineData("喫茶 9-11 ST", "09:00-11:00 ST")]
    [InlineData("21-30時", "21:00-06:00")]
    [InlineData("ゴブ27-10 16時close", "-16:00")]
    [InlineData("ラベ19-5 18時〆", "-18:00")]
    [InlineData("4時〆", "-04:00")]
    [InlineData("〆14:00", "-14:00")]
    [InlineData("~17:00〆", "-17:00")]
    [InlineData("23時くらいまで", "-23:00")]
    [InlineData("18時まで", "-18:00")]
    public void JapaneseForms(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData('぀')] // first of hiragana
    [InlineData('ヺ')] // last katakana letter before the middle dot
    [InlineData('ー')]
    [InlineData('ヽ')]
    [InlineData('ヾ')]
    [InlineData('ヿ')]
    [InlineData('㐀')] // CJK extension A
    [InlineData('䶿')]
    [InlineData('一')] // CJK unified ideographs
    [InlineData('鿿')]
    [InlineData('豈')] // compatibility ideographs
    [InlineData('﫿')]
    [InlineData('々')]
    [InlineData('〆')]
    public void JapaneseCharactersMeanTheTwentyFourHourClock(char c) => Assert.Equal("09:00- ST", P($"{c} 9 ST"));

    [Theory]
    [InlineData('〿')]
    [InlineData('・')]
    [InlineData('㏿')]
    [InlineData('䷀')]
    [InlineData('ꀀ')]
    [InlineData('')]
    [InlineData('ﬀ')]
    public void OtherCharactersDoNot(char c) => Assert.Equal("21:00- ST", P($"{c} 9 ST"));

    [Theory]
    [InlineData("PROJECT XIV - Today 18pm ST ! Omega LB W29 P06", "today 18:00- ST")] // PM after a 24-hour hour
    [InlineData("13pm-23pm ST", "13:00-23:00 ST")]
    [InlineData("18pmST", "18:00- ST")]
    [InlineData("Zal, Mist, W18 P31 - 830PM-1130PM EST", "20:30-23:30 EST")] // no colon
    [InlineData("M/W 830pm to 10pm EST", "20:30-22:00 EST")]
    [InlineData("kickstans up130aEST", "")] // run on from a word
    [InlineData("kickstands up 130aPST", "01:30- PST")]
    [InlineData("Room #50 - Open until 430am (EST)", "now -04:30")]
    [InlineData("1030 pm EST", "22:30- EST")]
    [InlineData("Sanctum of Loss opens with Gothy Beach Vibes! 10;30pm EST - Emp w26 p9", "22:30- EST")] // a semicolon
    [InlineData("STARLIGHT Monday 18.00 ST Live DJs", "mon 18:00- ST")] // a dot with a zone
    [InlineData("20:00-00.00 ST Open", "20:00-00:00 ST")]
    [InlineData("NOW OPEN - 4.30-6.30 AEST", "now")] // the range's start isn't read, so its end isn't a start
    [InlineData("10.12 ST", "22:12- ST")] // not 10 December
    [InlineData("Booze, Bets, and Brawls! 9 P.M. EST - Bryn/Gob", "21:00- EST")] // points in P.M.
    [InlineData("starting at 11 p.m. CST", "23:00- CST")]
    [InlineData("9a.m", "09:00-")]
    [InlineData("9 a.m.", "09:00-")]
    [InlineData("9 p.m EST", "21:00- EST")]
    [InlineData("859pm", "20:59-")]
    [InlineData("LUMINOUS|10pm.est|Priml.Exo.Gob.w25.p60", "22:00- EST")] // a dot before the zone
    [InlineData("10pm. est", "22:00-")] // but not a full stop
    [InlineData("10pm .est", "22:00-")]
    [InlineData("sweets n share stories.8pm est.", "20:00- EST")] // a word and a dot before the time
    public void UnusualSpellings(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    // revert-check: not revert-sensitive (near misses of the spellings above, which must stay unread)
    [InlineData("Plot 18 PM for an invite")] // PM me
    [InlineData("plot 18pm")] // PM after an hour past 12 needs a zone
    [InlineData("18+ only")]
    [InlineData("18 P.M. ST")]
    [InlineData("9 X.M. ST")]
    [InlineData("9 P,M ST")]
    [InlineData("9 P.X ST")]
    [InlineData("9 P .M ST")]
    [InlineData("9 P. M ST")]
    [InlineData("24pm ST")]
    [InlineData("13am ST")]
    [InlineData("18p ST")]
    [InlineData("500 PM me")] // a price
    [InlineData("720p stream")]
    [InlineData("860pm ST")] // not minutes
    [InlineData("1330am EST")] // not an hour
    [InlineData("12345pm EST")]
    [InlineData("2300 ST")] // no AM or PM
    [InlineData("300 PT")]
    [InlineData("18.2, 20.1 ST")] // map coordinates
    [InlineData("10;30")]
    [InlineData("W12;30")]
    [InlineData("kickstands up 130aEST")] // AEST is a zone, so this has no AM
    [InlineData("w25.p60.9 ST")]
    [InlineData("2.3.4pm")] // a run of numbers
    [InlineData("gg/8pm")]
    [InlineData("call 555.0830.1130")]
    public void NearMissesOfUnusualSpellings(string text) => Assert.Equal("", P(text));

    [Theory]
    [InlineData("LT8:00~ワチュン・ペロ", "08:00-")] // LT is local time
    [InlineData("LT6:25~45 グリダニア", "06:25-")] // minutes alone aren't read as an end
    [InlineData("LT13:30終了です", "-13:30")]
    [InlineData("LT1300閉店", "-13:00")]
    [InlineData("閉店LT1200 ごゆるりと", "-12:00")]
    [InlineData("黄金Aつあー LT 1430 Wachunpelo", "14:30-")]
    [InlineData("LT2430 です", "00:30-")]
    [InlineData("本日のLT12:30~LT13:30にて", "today 12:30-13:30")]
    [InlineData("和風カフェ[LT3]", "")]
    [InlineData("和風カフェ LT  1430", "")] // two spaces
    [InlineData("LT130 です", "")]
    [InlineData("LT2530 です", "")]
    [InlineData("シャキ待ち〇/20:30〆", "-20:30")] // a closing time after a slash or a colon
    [InlineData("ゴブ17-33/10時頃〆", "-10:00")]
    [InlineData("最寄エーテナナモ大風車:12時〆", "-12:00")]
    [InlineData("ラベ 2:12時〆", "")]
    [InlineData("ゴブ17/10時から", "")] // an opening time after a slash isn't read
    [InlineData("ゴブ17/12〆", "")]
    [InlineData("アスラ ミスト15-37 1455〆", "-14:55")]
    [InlineData("アパ41 0530〆", "-05:30")]
    [InlineData("1230終了", "-12:30")]
    [InlineData("1300閉店", "-13:00")]
    [InlineData("24;00〆", "-00:00")]
    [InlineData("メテオ用心棒ミスト25-24 〆16時", "-16:00")] // a plot before 〆
    [InlineData("FCランク6までお手伝いさん募集", "")]
    [InlineData("1000まで", "")] // may be a price
    [InlineData("230〆", "")]
    [InlineData("2530〆", "")]
    [InlineData("気軽にお越し下さい!17;30〆", "-17:30")]
    [InlineData("無料 19;20迄", "-19:20")]
    [InlineData("25;30〆", "")]
    [InlineData("17時閉店", "-17:00")]
    [InlineData("18時迄", "-18:00")]
    [InlineData("8時ごろ閉店", "-08:00")]
    [InlineData("16時ぐらいまで", "-16:00")]
    [InlineData("7時頃〆", "-07:00")]
    [InlineData("20時頃から", "20:00-")]
    [InlineData("「閉店19時予定」", "-19:00")]
    [InlineData("開店19時", "19:00-")]
    [InlineData("17時閉店 20時開店", "-17:00 ; 20:00-")] // only a time joined to 閉店 is its closing time
    [InlineData("ゴブ 10-29迄", "")] // a plot
    [InlineData("4閉店予定", "")]
    [InlineData("主10時まで離席", "")] // the host is away until then
    [InlineData("主13時迄離席 20時close", "-20:00")]
    public void JapaneseClosingAndLocalTimes(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("アスラ ミスト15-37 16時半〆", "-16:30")]
    [InlineData("トップマスト14号室 10時30分〆", "-10:30")]
    [InlineData("ミスト15-37 13時15分〆", "-13:15")]
    [InlineData("〆5時半 演奏制作×", "-05:30")]
    [InlineData("アパ15 〆19時30分予定", "-19:30")]
    [InlineData("17時半頃〆 マサムネ", "-17:30")] // about, then the closing word
    [InlineData("主離席多め 〆8時30分ごろ", "-08:30")]
    [InlineData("14時30分くらいまでまったり", "-14:30")]
    [InlineData("デュラ/エンピ/18区28。17時半閉店予定", "-17:30")]
    [InlineData("裏アパ29号室 ~14時半", "-14:30")]
    [InlineData("本日23時に集合写真あり。23時半まで。", "today -23:30 ; today 23:00-")]
    [InlineData("アパ75号室 3時半~6時半", "03:30-06:30")] // ranges
    [InlineData("アパ75号室 7時30分~11時〆", "07:30-11:00")]
    [InlineData("28日17~19時半開店", "17:00-19:30")]
    [InlineData("<夜枠>20時半より受付開始", "20:30-")]
    [InlineData("0時00分〆", "-00:00")]
    [InlineData("0時59分〆", "-00:59")]
    [InlineData("主10時半まで離席", "")] // the host is away until then
    public void MinutesAfterJi(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    // revert-check: not revert-sensitive (near misses of the minutes above: only the hour is read)
    [InlineData("空き 22時23時24時", "00:00- ; 22:00- ; 23:00-")] // three hours
    [InlineData("〆5時30位", "-05:00")] // no 分
    [InlineData("20時60分", "20:00-")]
    [InlineData("20時99999999999分", "20:00-")] // past an int
    [InlineData("20時 半", "20:00-")]
    [InlineData("20時 30分", "20:00-")]
    [InlineData("20時30 分", "20:00-")]
    [InlineData("20時30", "20:00-")]
    [InlineData("20時から半", "20:00-")]
    [InlineData("31時半〆", "")]
    public void NearMissesOfMinutesAfterJi(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("シロガネ28-43 24時間営業!あと9時間。。。!まったり頑張ってます!", "always")] // open 24 hours, and how long is left
    [InlineData("マネキン販売*24時間営業!!いつでも遊びに来て下さい", "always")]
    [InlineData("1F_ふらいの仕立て屋。24時間営業中!", "always ; now")]
    [InlineData("24時間営業終わって、くたくただけどお店開けますー!!! 〆7時予定", "-07:00")] // the 24 hours are over
    [InlineData("謝礼200万ギル!約2時間くらい!", "")] // how long
    [InlineData("無料鑑定中です!30分~1時間程度", "")]
    [InlineData("サベネアの種が24時間メンテで水やれなかったら", "")]
    [InlineData("『24時間居酒屋メテオール』ご新規様募集中", "")]
    [InlineData("lavenderbed 4-5地下》 10時まで。(現在8時間経過)", "-10:00")] // a real time next to how long
    [InlineData("2時間 22時", "22:00-")]
    [InlineData("124時間営業", "")]
    [InlineData("24時 間", "00:00-")] // 間 apart from 時
    public void HoursAreHowLong(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("週3回21〜23時、IL770〜、未経験歓迎!", "21:00-23:00")] // a wave dash joins a range
    [InlineData("初見から 月木金21時半〜23時半 ライト勢", "21:30-23:30")]
    [InlineData("13面ルーレット! (50〜500万bet)", "")]
    [InlineData("メンバー募集!10〜12月開始の完全新規さん限定", "")]
    [InlineData("本日 22:00〜 有料対話店&Bar", "today 22:00-")]
    [InlineData("〜23時", "23:00-")] // 〜 before a time alone isn't a closing time, as ~ is: 10〜12月 is months
    public void WaveDash(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("キャスト(男女不問)募集中!営業時間:0:00~3:00頃!", "00:00-03:00")] // joined to a label and colon
    [InlineData("スタッフ&キャスト募集中!活動時間:23:00~3:00頃!", "23:00-03:00")]
    [InlineData("営業時間:21:00", "21:00-")]
    public void TimesAfterALabel(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    // revert-check: not revert-sensitive (near misses of the label above, which must stay unread)
    [InlineData("営業時間:24時間")] // how long, not when
    [InlineData("所要時間:1:30")]
    [InlineData("営業時間:21")]
    [InlineData("営業時間/21:00")]
    [InlineData("営業時間は:21:00")]
    public void NearMissesOfTimesAfterALabel(string text) => Assert.Equal("", P(text));

    [Theory]
    [InlineData("7-11 PM EST", "19:00-23:00 EST")] // only the end says PM
    [InlineData("2 - 6a", "02:00-06:00")] // only the end says AM
    [InlineData("11-3 EST", "23:00-03:00 EST")] // neither: evening, then the end within 12 hours
    [InlineData("8-12 ST", "20:00-00:00 ST")]
    [InlineData("9:30-12:30 ET", "21:30-00:30 ET")]
    [InlineData("8:30-11:00pm EST", "20:30-23:00 EST")]
    [InlineData("9pm-12", "21:00-00:00")] // only the start says PM
    [InlineData("12-4pm", "12:00-16:00")]
    [InlineData("12p-8p EST", "12:00-20:00 EST")]
    [InlineData("10p-3a EST", "22:00-03:00 EST")]
    [InlineData("11 pm - 4 am EDT", "23:00-04:00 EDT")]
    [InlineData("8PM EST to 11PM EST", "20:00-23:00 EST")]
    [InlineData("FROM 11PM TIL 3AM EST", "23:00-03:00 EST")]
    [InlineData("7–10 PM PT", "19:00-22:00 PT")] // en dash
    [InlineData("7—10 PM PT", "19:00-22:00 PT")] // em dash
    [InlineData("9pm--2am", "21:00-02:00")] // more than one dash
    [InlineData("9PM->1AM EST", "21:00-01:00 EST")] // an arrow
    [InlineData("9pm till 2am", "21:00-02:00")]
    [InlineData("9pm until 2am", "21:00-02:00")]
    [InlineData("8PM PST to 11PM EST", "20:00-23:00 EST")] // the end's zone wins
    [InlineData("17-2 ST", "17:00-02:00 ST")] // 24-hour start
    [InlineData("1pm-2am", "13:00-02:00")] // AM on the end wins over the nearer reading, 14:00
    [InlineData("10amEST-2pm", "10:00-14:00 EST")] // a joined AM and zone, then the range goes on
    [InlineData("9pm til 2am", "21:00-02:00")]
    [InlineData("8-8pm", "08:00-20:00")] // the same reading for both is a whole day, so the other wins
    [InlineData("10pm-1amEST", "22:00-01:00 EST")]
    [InlineData("8-11PST", "20:00-23:00 PST")] // PST is a zone, not P then ST
    [InlineData("8-10p est", "20:00-22:00 EST")]
    public void RangesFillInAmAndPm(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("until 11pm", "-23:00")]
    [InlineData("till 11pm", "-23:00")]
    [InlineData("til 2am", "-02:00")]
    [InlineData("--2am EST", "-02:00 EST")]
    [InlineData("-2am", "02:00-")] // one dash is not "until"
    [InlineData("close 7.45", "")] // a dot without AM or PM is not minutes, and nothing after the hour is read
    public void ClosingTimes(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("NIGHTMARKET | Nov 28th, 18:00 - 01:00 GMT+8 | Info", "2026-11-28 18:00-01:00 GMT+8")]
    [InlineData("Open until 3 AM GMT +8 | Come chill", "now -03:00 GMT+8")] // a space before the sign
    [InlineData("6:59PM UTC-5 Experience", "18:59- UTC-5")] // not a range to 05:00
    [InlineData("TONIGHT at 9pm gmt+8! Ride", "today 21:00- GMT+8")]
    [InlineData("Karaoke Night TONIGHT 8PM GMT+7 Aegis", "today 20:00- GMT+7")]
    [InlineData("Cosplay Walk! Nov 14, 09-11 GMT+8 |", "2026-11-14 09:00-11:00 GMT+8")]
    [InlineData("9pmGMT+8", "21:00- GMT+8")] // joined to PM
    [InlineData("8PM GMT+5:30", "20:00- GMT+5:30")] // with minutes
    [InlineData("8PM UTC +05:30", "20:00- UTC+05:30")]
    [InlineData("8PM UTC-14", "20:00- UTC-14")]
    [InlineData("9pm GMT+8:75", "21:00- GMT+8")] // minutes over 59 aren't read, the hours are
    [InlineData("20:00 GMT -01:00  GMT", "20:00- GMT-01:00")] // a zone two spaces after it doesn't make it a range end
    public void OffsetsAfterGmtOrUtc(string text, string expected) => Assert.Equal(expected, P(text));

    [Fact]
    public void OffsetMinutesGoUpTo59()
    {
        // revert-check: not revert-sensitive (kills a surviving mutant: pins existing behaviour)
        Assert.Equal("20:00- UTC+5:59", P("8PM UTC+5:59"));
    }

    [Theory]
    // revert-check: not revert-sensitive (near misses of offsets, which must read as before)
    [InlineData("9pm GMT", "21:00- GMT")]
    [InlineData("9pm GMT-11pm GMT", "21:00-23:00 GMT")] // a time with PM joined is the end of a range
    [InlineData("9pm GMT + 8", "21:00- GMT")] // a space after the sign
    [InlineData("9pm GMT  +8", "21:00- GMT")] // two spaces before it
    [InlineData("9pm GMT+15", "21:00- GMT")] // no offset is over 14 hours
    [InlineData("9pm GMT+108", "21:00- GMT")]
    [InlineData("20:00 GMT -01:00 GMT", "20:00-01:00 GMT")] // a zone after it: the end of a range
    [InlineData("9pm EST+8", "21:00- EST")] // only GMT and UTC take an offset
    [InlineData("Shiro W11 P38 19-22+ST Come", "")] // +ST is an age marker
    public void NearMissesOfOffsets(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("Emp10-8 15時から17時まで", "15:00-17:00")]
    [InlineData("かごいりむすめ。1時から3時まで営業します!", "01:00-03:00")]
    [InlineData("(木曜深夜24時から27時まで)男性キャスト", "00:00-03:00")]
    [InlineData("【ななカフェ】本日21時から23時オープン", "today 21:00-23:00")] // no まで
    [InlineData("本日 19:00から21:00", "today 19:00-21:00")]
    [InlineData("15時から 16時まで", "15:00-16:00")]
    public void KaraJoinsARange(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    // revert-check: not revert-sensitive (near misses of から, which must read as before)
    [InlineData("FCランクを1から6まで上げてくださる方", "")] // ranks, not times
    [InlineData("20時から活動している方", "20:00-")]
    [InlineData("8.0から始める零式", "")]
    [InlineData("15時か ら16時", "15:00- ; 16:00-")] // から split by a space
    [InlineData("15時から", "15:00-")]
    [InlineData("15時から16時まで離席", "15:00-")] // the host is away until 16時
    public void NearMissesOfKara(string text, string expected) => Assert.Equal(expected, P(text));
}
