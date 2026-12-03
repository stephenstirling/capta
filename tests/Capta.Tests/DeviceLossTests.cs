using System.Runtime.InteropServices;
using Capta.Capture;

namespace Capta.Tests;

public class DeviceLossTests
{
    [Theory]
    [InlineData(0x887A0005)] // DXGI_ERROR_DEVICE_REMOVED: "The GPU device instance has been suspended"
    [InlineData(0x887A0006)] // DXGI_ERROR_DEVICE_HUNG
    [InlineData(0x887A0007)] // DXGI_ERROR_DEVICE_RESET
    [InlineData(0x887A0020)] // DXGI_ERROR_DRIVER_INTERNAL_ERROR
    public void Lost_device_codes_are_recognised(uint hresult)
    {
        Assert.True(DeviceLoss.IsDeviceLost(new COMException("lost", unchecked((int)hresult))));
    }

    [Fact]
    public void A_lost_device_inside_another_exception_is_recognised()
    {
        var wrapped = new AggregateException(new InvalidOperationException("outer", new COMException("lost", unchecked((int)0x887A0005))));
        Assert.True(DeviceLoss.IsDeviceLost(wrapped));
    }

    [Fact]
    public void Other_failures_are_not_a_lost_device()
    {
        Assert.False(DeviceLoss.IsDeviceLost(null));
        Assert.False(DeviceLoss.IsDeviceLost(new TimeoutException("no frame")));
        Assert.False(DeviceLoss.IsDeviceLost(new COMException("access denied", unchecked((int)0x80070005))));
    }
}
