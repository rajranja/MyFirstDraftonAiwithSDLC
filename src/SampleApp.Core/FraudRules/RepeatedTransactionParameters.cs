namespace SampleApp.Core.FraudRules;

public sealed record RepeatedTransactionParameters(int MinCount, int WindowMinutes);
