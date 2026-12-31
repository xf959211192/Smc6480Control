namespace Smc6480.Core;

public sealed class MotionControllerException : Exception
{
    public MotionControllerException(string operation, int returnCode, string description)
        : base($"{operation} failed: [{returnCode}] {description}")
    {
        Operation = operation;
        ReturnCode = returnCode;
    }

    public string Operation { get; }

    public int ReturnCode { get; }
}

internal static class SmcErrorCodes
{
    private static readonly IReadOnlyDictionary<int, string> Descriptions =
        new Dictionary<int, string>
        {
            [0] = "Success",
            [1] = "Unknown error",
            [2] = "Invalid parameters",
            [3] = "Communication timeout",
            [4] = "Controller busy",
            [5] = "Too many connected clients",
            [6] = "Operating system error",
            [7] = "Cannot open serial port",
            [8] = "Cannot establish Ethernet connection",
            [9] = "Invalid connection handle",
            [10] = "Send failed",
            [11] = "G-code syntax error",
            [12] = "Firmware file error",
            [13] = "Filename too long",
            [14] = "Firmware mismatch",
            [15] = "Buffer too small",
            [16] = "Password required",
            [17] = "Password entered too quickly",
            [100] = "Invalid received packet length",
        };

    public static string Describe(int code) =>
        Descriptions.TryGetValue(code, out var description)
            ? description
            : code >= 10000
                ? "Controller error"
                : code >= 1000
                    ? "G-code compilation error"
                    : "Unrecognized error code";
}
