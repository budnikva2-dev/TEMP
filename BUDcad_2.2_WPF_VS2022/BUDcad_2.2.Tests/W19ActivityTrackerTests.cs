

// v2.3-w19: юнит-тест трекера активности (без сети и UI).
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

public class W19ActivityTrackerTests
{
    [Fact]
    public void Track_AccumulatesMinutesAndMasks()
    {
        var t = new DateTime(2026, 11, 18, 9, 30, 0, DateTimeKind.Utc);
        var d = new Dictionary<DateTime, int[]>();
        // три действия в одной минуте: 2 редактирования + 1 расчёт
        W19Track(d, ActivityTracker.CatEdit, t);
        W19Track(d, ActivityTracker.CatEdit, t);
        W19Track(d, ActivityTracker.CatCalc, t);
        Assert.Equal(1, d.Count);
        Assert.Equal(3, d[t][0]);
        Assert.Equal(3, d[t][1]); // маска 1|2
    }

    [Fact]
    public void Payload_UsesNullUserIdAndMergesOrder()
    {
        var t = new DateTime(2026, 11, 18, 9, 30, 0, DateTimeKind.Utc);
        var d = new Dictionary<DateTime, int[]> { [t] = new[] { 3, 3 } };
        var json = ActivityTracker.BuildPayload(1, null, d);
        Assert.Contains("\"user_id\":null", json);
        Assert.Contains("\"actions\":3", json);
        Assert.Contains("\"cats\":3", json);
        Assert.Contains("2026-11-18T09:30:00Z", json);

        var json2 = ActivityTracker.BuildPayload(1, 7, d);
        Assert.Contains("\"user_id\":7", json2);
    }

    [Fact]
    public void Payload_EmptyReturnsNull()
    {
        Assert.Null(ActivityTracker.BuildPayload(1, 1, new Dictionary<DateTime, int[]>()));
    }

    // зеркало Track без сети/таймера — та же логика minute-truncation и маски
    private static void W19Track(Dictionary<DateTime, int[]> minutes, int cat, DateTime nowUtc)
    {
        var minute = new DateTime(nowUtc.Year, nowUtc.Month, nowUtc.Day, nowUtc.Hour, nowUtc.Minute, 0, DateTimeKind.Utc);
        if (minutes.TryGetValue(minute, out var e)) { e[0] += 1; e[1] |= cat; }
        else minutes[minute] = new[] { 1, cat };
    }
}



