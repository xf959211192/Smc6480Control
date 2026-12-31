namespace Smc6480.Core;

public sealed class MotionControllerException : Exception
{
    public MotionControllerException(string operation, int returnCode, string description)
        : base($"{operation}失败：[{returnCode}] {description}")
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
            [0] = "成功",
            [1] = "未知错误",
            [2] = "参数错误",
            [3] = "通信超时",
            [4] = "控制器忙",
            [5] = "连接客户端过多",
            [6] = "操作系统错误",
            [7] = "无法打开串口",
            [8] = "无法建立以太网连接",
            [9] = "连接句柄无效",
            [10] = "发送失败",
            [11] = "G代码文件语法错误",
            [12] = "固件文件错误",
            [13] = "文件名过长",
            [14] = "固件不匹配",
            [15] = "缓冲区过小",
            [16] = "需要密码",
            [17] = "密码输入过快",
            [100] = "接收数据包长度错误",
        };

    public static string Describe(int code) =>
        Descriptions.TryGetValue(code, out var description)
            ? description
            : code >= 10000
                ? "控制器返回错误"
                : code >= 1000
                    ? "G代码编译错误"
                    : "未收录的错误码";
}
