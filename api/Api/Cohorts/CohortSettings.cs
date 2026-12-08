namespace Api.Cohorts;

// Bound from the "Cohorts" section (env vars Cohorts__HighestMonth, Cohorts__ScheduleEnabled).
public class CohortSettings
{
    // The last "Month N" community; older children go to the community for their age range.
    public int HighestMonth { get; set; } = 35;

    // Runs the daily reconcile job inside the API. Turn off when another host (e.g. an Azure
    // Functions timer) calls ICohortReconcileJob instead, and in tests.
    public bool ScheduleEnabled { get; set; } = true;

    // The job's daily start time, UTC.
    public TimeOnly RunAtUtc { get; set; } = new(2, 0);

    public int BatchSize { get; set; } = 200;
}
