namespace ReportJobs;

public sealed record JobEvent(string Type, string WorkerId);

public sealed record JobDetails(
    Guid JobId,
    string Status,
    int Attempts,
    string? WorkerId,
    int ReportCount,
    IReadOnlyList<JobEvent> Events);

public sealed record ScheduleDetails(
    Guid JobId,
    DateTime SlotUtc,
    IReadOnlyList<string> AttemptedBy,
    int JobCount,
    int ReportCount);

public sealed record JobClaim(Guid JobId, Guid ClaimToken, int WorkSeconds);
