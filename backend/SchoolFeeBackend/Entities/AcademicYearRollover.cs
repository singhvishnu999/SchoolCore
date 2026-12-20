namespace SchoolFeeBackend.Entities;

/// <summary>
/// One completed "start new academic year" run of a school: who moved it from which year to which, when, and what
/// happened to its students. Written in the same transaction as the rollover itself. The unique index on
/// (SchoolId, ToYear) makes a second run into the same year impossible even if the school's year were edited back by hand.
/// </summary>
public class AcademicYearRollover
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SchoolId { get; set; } = default!;
    public string FromYear { get; set; } = default!;
    public string ToYear { get; set; } = default!;

    /// <summary>UTC instant the rollover was committed.</summary>
    public DateTime RunAt { get; set; }

    public string RunBy { get; set; } = default!;
    public int PromotedCount { get; set; }
    public int DetainedCount { get; set; }
    public int GraduatedCount { get; set; }
    public int LeftCount { get; set; }
    public int ChargesCreated { get; set; }
    public int ChargeRulesCopied { get; set; }

    /// <summary>Unpaid amount of the students' charges due before the new year started, at the time of the rollover.</summary>
    public decimal OldDuesCarriedForward { get; set; }
}
