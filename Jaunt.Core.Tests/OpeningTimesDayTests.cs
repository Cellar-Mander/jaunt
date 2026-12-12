using System.Globalization;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>Dates, day words and 24/7 in <see cref="OpeningTimes.Parse"/>.</summary>
public class OpeningTimesDayTests
{
    private static readonly DateOnly Seen = new(2026, 11, 5); // a Thursday

    private static string P(string text, DateOnly? seen = null) => OpeningTimesFormat.Describe(OpeningTimes.Parse(text, seen ?? Seen));

    [Theory]
    [InlineData("Sat 7/11 20ST", "2026-11-07 20:00- ST")] // day/month, nearer the day seen than July 11
    [InlineData("11/5 9PM-12AM EST", "2026-11-05 21:00-00:00 EST")] // month/day
    [InlineData("Saturday 07.11.", "2026-11-07")] // a date on its own
    [InlineData("7.11. 8pm", "2026-11-07 20:00-")]
    [InlineData("10.30", "2026-10-30")]
    [InlineData("10.30 pm", "22:30-")] // a dotted date before a spaced PM is a time
    [InlineData("10.30 P.M. EST", "22:30- EST")] // with points too
    [InlineData("11/5 pm", "2026-11-05")] // but a slash date stays a date
    [InlineData("Nov 5th 9PM", "2026-11-05 21:00-")]
    [InlineData("16th Nov 7PM AEDT", "2026-11-16 19:00- AEDT")]
    [InlineData("Nov. 8, 6-9PM", "2026-11-08 18:00-21:00")]
    [InlineData("Nov 16 8pm", "2026-11-16 20:00-")]
    [InlineData("1st Nov", "2026-11-01")] // an ordinal, not 1 ST
    [InlineData("1st Nov 8pm", "2026-11-01 20:00-")]
    [InlineData("2nd Nov 8pm", "2026-11-02 20:00-")]
    [InlineData("3rd Nov 8pm", "2026-11-03 20:00-")]
    [InlineData("7.1. 8pm", "2027-01-07 20:00-")] // one digit after the dot, but a dot after it
    [InlineData("13/11 8pm", "2026-11-13 20:00-")] // only day/month is a date
    [InlineData("11/13 8pm", "2026-11-13 20:00-")] // only month/day is
    [InlineData("11/5 until 11pm", "2026-11-05 -23:00")]
    [InlineData("open 24/7, DJs 8pm", "20:00- ; always")] // 24/7 is not July 24
    [InlineData("14 NOVEMBER 5pm", "2026-11-14 17:00-")]
    [InlineData("sept 3 5pm", "2026-09-03 17:00-")]
    [InlineData("FRIDAY TONIGHT | 11/6 9P EST", "2026-11-06 21:00- EST")] // a date beats a weekday and tonight
    [InlineData("(13.8,11.4)", "")] // map coordinates
    [InlineData("配当2.3.4.6.15倍", "")] // a run of numbers
    [InlineData("80s/90s/00 stuff", "")]
    [InlineData("50/50 raffle", "")]
    [InlineData("Raiden Goblet 8/30 come", "")] // a ward and plot after a district
    [InlineData("Tonight 19 - 00ST | Twin LB 3/3 | Kiwi", "today 19:00-00:00 ST")]
    [InlineData("Primal Excalibur Mist 3/31", "")]
    [InlineData("Zodi-Empy-12/12 - Info", "")]
    [InlineData("Twin | lb | 3/3", "")]
    [InlineData("Twin lav. 3/3", "")]
    [InlineData("Twin, Goblet, 3/3", "")]
    [InlineData("Twin Goblet: 3/3", "")]
    [InlineData("Twin Lavender Beds 3/3", "")]
    [InlineData("Party 3/3", "2027-03-03")] // after another word, a date
    [InlineData("- 3/3", "2027-03-03")] // nothing but a separator before it
    [InlineData("Party at Mist, 8pm 3/3", "2027-03-03 20:00-")]
    [InlineData("NYE party Goblet 31/12", "2026-12-31")] // no ward 31, so a date
    [InlineData("Goblet 12/0", "")]
    [InlineData("Goblet 30/12", "")]
    [InlineData("Goblet 1/1", "")]
    [InlineData("Goblet 12/31", "")]
    [InlineData("Come see em 12/5", "2026-12-05")] // em is also 'em
    [InlineData("Goblet 012/5", "2026-12-05")] // three digits are no ward
    [InlineData("Goblet 12/005", "2026-12-05")]
    [InlineData("13/13 8pm", "20:00-")] // no such date
    [InlineData("Nov 31 8pm", "20:00-")]
    [InlineData("Novel 3 8pm", "20:00-")] // only the month's name or its first three letters
    [InlineData("Ma 3 8pm", "20:00-")]
    [InlineData("11/5/2026 8pm", "20:00-")] // a third part is not read
    [InlineData("11/5:30", "")]
    [InlineData("11/13 8est ⇔ 11/14 7est", "2026-11-13 20:00- EST ; 2026-11-14 19:00- EST")] // each time takes the date before it
    [InlineData("11/13 8pm, 11/14 7pm, 11/15 6pm", "2026-11-13 20:00- ; 2026-11-14 19:00- ; 2026-11-15 18:00-")]
    [InlineData("8pm EST 11/13", "2026-11-13 20:00- EST")] // or the first date, when none comes before it
    [InlineData("Nov 13 8pm and Nov 14, until 11pm", "2026-11-13 20:00- ; 2026-11-14 -23:00")]
    [InlineData("11/13 ⇔ 11/14", "2026-11-13")] // dates with no time give the first date
    public void Dates(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("THE VEIL 80s 1/2 NITE! 10p-12a EST DJ", "22:00-00:00 EST")] // half a night
    [InlineData("Emo 1/2 Nite! 10p-12a", "22:00-00:00")]
    [InlineData("12/5 Emo 1/2 nite 8pm", "2026-12-05 20:00-")] // the real date still counts
    [InlineData("Party 1/2 8pm nite", "2027-01-02 20:00-")] // 2 January
    [InlineData("Party 1/2, nite", "2027-01-02")]
    [InlineData("1/12 nite 8pm", "2026-12-01 20:00-")]
    [InlineData("11/2 nite 8pm", "2026-11-02 20:00-")]
    [InlineData("1.2. nite 8pm", "2027-01-02 20:00-")]
    public void HalfANightIsNoDate(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("call 12345678901/12 8pm", "20:00-")] // too long for an int: no date, and the time after is still read
    [InlineData("1387356202526052383.25", "")]
    [InlineData("Jackpot 10000000000.00 gil 8pm", "20:00-")]
    [InlineData("call 1234567890/12 8pm", "20:00-")] // ten digits
    [InlineData("call 123456789/12 8pm", "20:00-")] // nine digits fit, but are no day or month
    [InlineData("2147483647/12 8pm", "20:00-")] // int.MaxValue
    [InlineData("2147483648/12 8pm", "20:00-")]
    [InlineData("2147483648.12 8pm", "20:00-")]
    [InlineData("12/2147483647 8pm", "20:00-")]
    [InlineData("12/2147483648 8pm", "20:00-")] // the second number too long
    [InlineData("12/12345678901, 11/14 7pm", "2026-11-14 19:00-")] // a date later in the ad is still read
    [InlineData("0000000000012/5", "2026-12-05")] // leading zeros still fit
    public void DigitRunsTooLongForADate(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("FIRE ICE FESTIVAL! 4PMDec5-5PMDec7 AEDT", "2026-12-05 16:00- AEDT")] // the end, days later, is left out
    [InlineData("12AMDec 5–1AMDec7 EST", "2026-12-05 00:00- EST")]
    [InlineData("4pm Dec 5 - 5pm Dec 7", "2026-12-05 16:00-")]
    [InlineData("4pm ST Dec 5 - 5pm Dec 7", "2026-12-05 16:00- ST")]
    [InlineData("4pm Dec 5 - 5pm ST Dec 7", "2026-12-05 16:00- ST")]
    [InlineData("Nov 30 4PMDec5-5PMDec7 ST 8pm", "2026-12-05 16:00- ST ; 2026-12-07 20:00-")]
    [InlineData("4pm EST Dec 5 - 5pm ST Dec 7", "2026-12-05 16:00- EST")] // the start's own zone, then the nearest
    [InlineData("4pm Dec 5 - 5pm ST Dec 7 EST", "2026-12-05 16:00- ST")]
    [InlineData("4PMDec5-5PMDec7 AEDT open", "2026-12-05 16:00- AEDT")] // "open" right after the range isn't open now
    [InlineData("4PMDec5-5PMDec7 open", "2026-12-05 16:00-")]
    [InlineData("8PMDec5 ST", "2026-12-05 20:00-")] // one time and date
    [InlineData("4.12 - 18.00 ST", "2026-12-04 18:00- ST")] // a dotted date, then a dotted time
    [InlineData("4.12-18:00 ST", "2026-12-04 18:00- ST")]
    [InlineData("5/12 - 18.00 ST", "2026-12-05 18:00- ST")]
    [InlineData("4PMDec5-Dec7", "2026-12-05 16:00-")]
    [InlineData("AMDec 5", "")] // no hour before it
    [InlineData("8PMish 5", "")]
    public void TimesRunOnIntoDates(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("2NIGHT.10pm.est", "today 22:00- EST")]
    [InlineData("2NITE 8PM AEDT", "today 20:00- AEDT")]
    [InlineData("2ORROW.10pmEST", "tomorrow 22:00- EST")]
    [InlineData("2morrow 8pm", "tomorrow 20:00-")]
    [InlineData("W2night 8pm", "20:00-")]
    [InlineData("2 night 8pm", "20:00-")]
    [InlineData("3night 8pm", "20:00-")]
    [InlineData("Goth night 8pm", "20:00-")]
    public void TonightAndTomorrowWrittenWithATwo(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("1/2 8pm", "2026-12-30", "2027-01-02 20:00-")] // across the new year
    [InlineData("12/30 8pm", "2027-01-02", "2026-12-30 20:00-")]
    [InlineData("2/29 8pm", "2027-01-10", "2028-02-29 20:00-")] // only a leap year has it
    [InlineData("1/5 8pm", "2026-03-04", "2026-01-05 20:00-")] // Jan 5 and May 1 are 58 days away: month/day wins the tie
    [InlineData("1/1 8pm", "2028-07-02", "2028-01-01 20:00-")] // 2028-01-01 and 2029-01-01 are 183 days away: the earlier wins
    public void DatesTakeTheNearestReading(string text, string seen, string expected) =>
        Assert.Equal(expected, P(text, DateOnly.Parse(seen, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("FRI 17 ST", "fri 17:00- ST")]
    [InlineData("Friday @ 16 ST", "fri 16:00- ST")]
    [InlineData("Sat. 8-10p est", "sat 20:00-22:00 EST")]
    [InlineData("MONDAYS 7:30PM ET", "mon 19:30- ET")]
    [InlineData("tues, 8pm", "tue 20:00-")]
    [InlineData("Tues at 8pm EST", "tue 20:00- EST")] // "at" between a weekday and its time
    [InlineData("Tue 8pm", "tue 20:00-")]
    [InlineData("Tuesday at 8pm", "tue 20:00-")]
    [InlineData("Fri @ at 8pm", "fri 20:00-")]
    [InlineData("Goth Friday w DJs 11-3 EST", "23:00-03:00 EST")] // not next to the time: an event name
    [InlineData("Friday night vibes", "")] // a weekday with no time says nothing
    [InlineData("TONIGHT | DJs | 8PM - 12AM ET", "today 20:00-00:00 ET")] // tonight applies to the whole ad
    [InlineData("TOMORROW 6PM ST", "tomorrow 18:00- ST")]
    [InlineData("Today, 19:00", "today 19:00-")]
    [InlineData("tonite 8pm", "today 20:00-")]
    [InlineData("come by tonight", "today")]
    [InlineData("tonight and tomorrow 8pm", "today 20:00-")] // the first day word wins
    [InlineData("tomorrow and tonight 8pm", "tomorrow 20:00-")]
    [InlineData("tonight until 11pm", "today -23:00")]
    [InlineData("Sun , - 8pm", "sun 20:00-")] // up to two separators between a weekday and its time
    [InlineData("Sun , , , 8pm", "20:00-")]
    public void Days(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("本日23時~〆は未定", "today 23:00-")] // 本日 runs into the hour
    [InlineData("土曜日21-25時", "sat 21:00-01:00")]
    [InlineData("明日 20時", "tomorrow 20:00-")]
    [InlineData("今夜 20時", "today 20:00-")]
    [InlineData("月曜 20時", "mon 20:00-")]
    [InlineData("明日 本日 20時", "tomorrow 20:00-")] // the first day word wins
    [InlineData("本日 明日 20時", "today 20:00-")]
    public void JapaneseDays(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("mon", "mon")]
    [InlineData("monday", "mon")]
    [InlineData("tue", "tue")]
    [InlineData("tues", "tue")]
    [InlineData("tuesday", "tue")]
    [InlineData("wed", "wed")]
    [InlineData("wednesday", "wed")]
    [InlineData("thu", "thu")]
    [InlineData("thur", "thu")]
    [InlineData("thurs", "thu")]
    [InlineData("thursday", "thu")]
    [InlineData("fri", "fri")]
    [InlineData("friday", "fri")]
    [InlineData("sat", "sat")]
    [InlineData("saturday", "sat")]
    [InlineData("sun", "sun")]
    [InlineData("sunday", "sun")]
    [InlineData("Tuesdays", "tue")]
    [InlineData("日曜日", "sun")]
    [InlineData("火曜", "tue")]
    [InlineData("水曜", "wed")]
    [InlineData("木曜", "thu")]
    [InlineData("金曜", "fri")]
    [InlineData("土曜", "sat")]
    public void EveryWeekdaySpelling(string word, string day) => Assert.Equal($"{day} 20:00-", P($"{word} 8pm"));

    [Theory]
    [InlineData("jan", 1)]
    [InlineData("feb", 2)]
    [InlineData("mar", 3)]
    [InlineData("apr", 4)]
    [InlineData("may", 5)]
    [InlineData("jun", 6)]
    [InlineData("jul", 7)]
    [InlineData("aug", 8)]
    [InlineData("sep", 9)]
    [InlineData("oct", 10)]
    [InlineData("nov", 11)]
    [InlineData("dec", 12)]
    [InlineData("January", 1)]
    [InlineData("DECEMBER", 12)]
    public void EveryMonth(string word, int month)
    {
        var expected = new DateOnly(month >= 6 ? 2026 : 2027, month, 3);
        Assert.Equal($"{expected:yyyy-MM-dd} 20:00-", P($"{word} 3 8pm"));
    }

    [Theory]
    [InlineData("氷と炎の祭り 12月5日14時〜12月7日15時 JST Make-A-Wish", "2026-12-05 14:00- JST")] // only the start of a range across days
    [InlineData("12月5日14:00〜12月7日15:00 JST", "2026-12-05 14:00- JST")]
    [InlineData("12/5 14:00~12/7 15:00", "2026-12-05 14:00-")]
    [InlineData("12月5日14時〜12月7日15時 PT募集", "2026-12-05 14:00-")] // PT run into 募集 is a party, not a zone
    [InlineData("12月5日14時〜12月7日15時  JST", "2026-12-05 14:00-")]
    [InlineData("12月5日14時〜12月7日15時 JST!", "2026-12-05 14:00- JST")] // a mark after the zone is fine // a zone two spaces on isn't the time's
    [InlineData("9pm-24/7 10pm", "21:00- ; 22:00- ; always")] // 24/7 is no date at the end of a range
    [InlineData("Start from 12 Dec, 6am to 14 Dec 8am", "2026-12-12 06:00-")]
    [InlineData("12月5日14〜12月7日15", "2026-12-05")] // neither side is a time
    [InlineData("12月5日14時〜12月7日15", "2026-12-05 14:00-")] // only the start is a time, and 12 isn't the end
    [InlineData("12月5日14時〜12月7日15時 20時", "2026-12-05 14:00- ; 2026-12-07 20:00-")] // reading goes on after the end
    [InlineData("12/5 2pm~12/7 3pm EST 9pm", "2026-12-05 14:00- EST ; 2026-12-07 21:00-")]
    [InlineData("12月5日14時〜12月7日15時 JST open", "2026-12-05 14:00- JST")] // the zone ends the range, so open after it says when
    [InlineData("RP対話店Bar【Petit Ecrin】12月11日枠 ご予約開始しています!", "2026-12-11")]
    [InlineData("クリスマスマーケット!!12月19日21時~出店希望", "2026-12-19 21:00-")]
    [InlineData("12月5日15時から16時まで", "2026-12-05 15:00-16:00")]
    [InlineData("詳細はX 12月5日(土) クリスマスSS撮影会を開催!!", "2026-12-05")]
    [InlineData("《12月31日まで見学できます!》", "")] // until then
    [InlineData("12月31日迄", "")]
    [InlineData("12月31日また", "2026-12-31")]
    [InlineData("1月5日", "2027-01-05")]
    [InlineData("12年5日", "")]
    [InlineData("99999999999月5日", "")] // past an int
    [InlineData("12月", "")]
    [InlineData("12月 5日", "")]
    [InlineData("123月5日", "")]
    [InlineData("12月123日", "")]
    [InlineData("13月5日", "")]
    [InlineData("2月30日", "")]
    public void JapaneseDates(string text, string expected) => Assert.Equal(expected, P(text));

    [Theory]
    [InlineData("24/7", "always")]
    [InlineData("open 24/7", "always")]
    [InlineData("Always Open", "always")]
    [InlineData("24/70", "")]
    [InlineData("9pm-24/7", "21:00- ; always")] // 24/7 is not the end of a range
    public void Always(string text, string expected) => Assert.Equal(expected, P(text));
}
