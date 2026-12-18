namespace SIMS.Domain.Enums;

/// <summary>Which premium figure counts against a binder capacity limit.</summary>
public enum BinderCapacityPremiumBasis
{
    /// <summary>Gross written premium (before commission), net of return premium.</summary>
    Gross = 1,
    /// <summary>Gross written premium less carrier commission, net of return premium.</summary>
    NetOfCommission = 2,
}

public enum BinderCapacityStatus
{
    Ok = 1,
    Warning = 2,
    OverLimit = 3,
}
