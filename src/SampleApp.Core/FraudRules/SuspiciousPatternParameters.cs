namespace SampleApp.Core.FraudRules;

public sealed record SuspiciousPatternParameters(long ThresholdMinor, int LowerPercent, int MinCount, int WindowHours);
