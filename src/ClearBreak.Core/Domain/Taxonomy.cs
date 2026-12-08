namespace ClearBreak.Core.Domain;

public enum BreakType
{
    Cash,
    Stock,
    Nav
}

public enum Severity
{
    Low,
    Medium,
    High
}

public enum BreakStatus
{
    Open,
    Approved,
    Rejected,
    Returned
}

public enum BreakCause
{
    PriceMismatch,
    MissedDividendCash,
    FxTiming,
    StaleSsi,
    UnmatchedTrade,
    UnitsVsNavResidual,
    ExactKeyMatch
}

public enum RecommendedAction
{
    AutoMatch,
    TimingDifference,
    RaiseQuery,
    LeaveOpen,
    PostCashAndRerun
}

public enum DecisionKind
{
    Approve,
    Reject,
    Return
}

public enum BookSource
{
    FundBook,
    Custodian
}

public enum LineType
{
    Cash,
    Stock,
    Trade,
    Nav,
    Units
}

public enum CorporateActionType
{
    Dividend
}
