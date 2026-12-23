namespace SampleApp.Core.FraudRules;

public sealed record UnusualLocationParameters(string[] HighRiskLocations, int MinHistory);
