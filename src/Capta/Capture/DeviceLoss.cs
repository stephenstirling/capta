using System.Runtime.InteropServices;

namespace Capta.Capture;

/// <summary>Recognises the errors Direct3D reports when the GPU device has gone away under a running app.</summary>
internal static class DeviceLoss
{
    // DXGI_ERROR_DEVICE_HUNG, DEVICE_REMOVED, DEVICE_RESET and DRIVER_INTERNAL_ERROR (dxgitype.h). A sleep and wake, a driver
    // update or reset, or a GPU switch leaves every existing device failing with one of these until a new one is created.
    private static readonly int[] LostCodes = [unchecked((int)0x887A0006), unchecked((int)0x887A0005), unchecked((int)0x887A0007), unchecked((int)0x887A0020)];

    /// <summary>True when <paramref name="error"/>, or any exception it wraps, is a lost-device failure.</summary>
    public static bool IsDeviceLost(Exception? error)
    {
        for (var e = error; e is not null; e = e.InnerException)
        {
            if (Array.IndexOf(LostCodes, e.HResult) >= 0)
                return true;
        }
        return false;
    }
}
