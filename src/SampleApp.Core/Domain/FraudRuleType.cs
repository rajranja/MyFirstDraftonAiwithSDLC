namespace SampleApp.Core.Domain;

public enum FraudRuleType
{
    LargeAmount = 1,
    RepeatedTransaction = 2,
    SuspiciousPattern = 3,
    UnusualLocation = 4,
}
