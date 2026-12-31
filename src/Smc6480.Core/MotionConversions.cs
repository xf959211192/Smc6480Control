namespace Smc6480.Core;

/// <summary>旋转轴脉冲频率与理论转速换算。</summary>
public static class MotionConversions
{
    public static decimal PulseFrequencyToRpm(uint pulseFrequency, uint pulsesPerRevolution)
    {
        if (pulsesPerRevolution == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pulsesPerRevolution), "Pulses per revolution must be greater than zero.");
        }

        return pulseFrequency * 60m / pulsesPerRevolution;
    }

    public static uint RpmToPulseFrequency(decimal rpm, uint pulsesPerRevolution)
    {
        if (rpm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rpm), "RPM must be greater than zero.");
        }

        if (pulsesPerRevolution == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pulsesPerRevolution), "Pulses per revolution must be greater than zero.");
        }

        var calculated = decimal.Round(
            rpm * pulsesPerRevolution / 60m,
            0,
            MidpointRounding.AwayFromZero);
        return decimal.ToUInt32(Math.Clamp(calculated, 1m, uint.MaxValue));
    }
}
