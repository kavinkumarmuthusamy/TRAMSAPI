namespace TRAMSAPI.Domain.Enums;

public enum AiTaskPurpose
{
    Chat = 1,
    MeterOcr = 2,
    DocumentOcr = 3,
    Rag = 4
}

public enum AiProposalStatus
{
    Pending = 1,
    Executing = 2,
    Executed = 3,
    Cancelled = 4,
    Expired = 5,
    Denied = 6,
    Stale = 7,
    Failed = 8
}

public enum AiFeedbackStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3
}

public enum AiMediaAssetKind
{
    MeterPhoto = 1,
    ExpenseBill = 2,
    LicenseDocument = 3
}
