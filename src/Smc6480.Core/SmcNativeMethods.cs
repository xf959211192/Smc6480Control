using System.Runtime.InteropServices;
using System.Text;

namespace Smc6480.Core;

internal static class SmcNativeMethods
{
    private const string DllName = "smc6x.dll";

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern int SMCOpenEth(
        [MarshalAs(UnmanagedType.LPStr)] string ipaddr,
        out IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCClose(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCSetTimeOut(IntPtr handle, uint milliseconds);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern byte SMCGetAxises(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCGetHardwareId(IntPtr handle, out ushort id);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCGetSoftwareId(IntPtr handle, out ushort id);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCGetSoftwareVersion(IntPtr handle, out uint version);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCGetState(IntPtr handle, out byte state);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCCheckDown(IntPtr handle, byte axis, out byte stopped);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCGetPositionPulses(IntPtr handle, byte axis, out int position);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCReadEMGState(IntPtr handle, out byte state);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCReadInPort(IntPtr handle, out uint state);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCReadOutPort(IntPtr handle, out uint state);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCWriteOutBit(IntPtr handle, ushort outputNumber, byte state);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern int SMCCommand(
        IntPtr handle,
        [MarshalAs(UnmanagedType.LPStr)] string command,
        StringBuilder response,
        uint responseLength);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCSetLocateSpeed(IntPtr handle, byte axis, uint speed);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCSetLocateAcceleration(IntPtr handle, byte axis, uint acceleration);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCSetLocateDeceleration(IntPtr handle, byte axis, uint deceleration);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCSetUnitPulses(IntPtr handle, byte axis, uint pulses);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCVMove(IntPtr handle, byte axis, byte positiveDirection);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, EntryPoint = "SMCPMovePluses")]
    internal static extern int SMCPMovePluses(IntPtr handle, byte axis, int pulseLength, byte ifAbsolute);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCDecelStop(IntPtr handle, byte axis);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCImdStop(IntPtr handle, byte axis);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCEmgStop(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern int SMCDownProgramToRamAndRun(
        IntPtr handle,
        [MarshalAs(UnmanagedType.LPStr)] string localFilePath);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCPause(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCContinueRun(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int SMCStop(IntPtr handle);
}
