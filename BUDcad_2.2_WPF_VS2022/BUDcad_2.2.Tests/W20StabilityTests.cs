

// v2.3-w20: анти-разнос (кламп Q) и настройка порога.
using System;
using TechScheme;
using Xunit;

public class W20StabilityTests
{
    [Fact]
    public void QClampDefault_10000M3h()
    {
        var s = new HydraulicSettings();
        Assert.Equal(10000.0, s.QClampM3h);
    }

    [Fact]
    public void QClampThreshold_InM3s()
    {
        var s = new HydraulicSettings();
        // порог в м3/с: 10000 м3/ч = 2.778 м3/с (e.Q хранится в м3/с)
        double qClampM3s = Math.Max(0.01, s.QClampM3h) / 3600.0;
        Assert.Equal(10000.0 / 3600.0, qClampM3s, 6);
    }
}



