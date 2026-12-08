using System;

namespace TxSemanticLab.Core.Models
{
    // Nullable facts distinguish a real zero from information that has not been supplied/confirmed.
    public sealed class AnnualLeaveInput
    {
        public AnnualLeaveInput(DateTime? hireDate = null, DateTime? referenceDate = null, decimal? attendancePercent = null,
            decimal? usedDays = null, DateTime? attendancePeriodStart = null, DateTime? attendancePeriodEnd = null,
            int? perfectCompletedMonths = null, bool? continuousServiceConfirmed = null,
            bool? adjustedAttendanceConfirmed = null, bool? usageBucketConfirmed = null, bool? serviceYearScopeConfirmed = null, bool? standardEmploymentConfirmed = null)
        {
            HireDate = hireDate?.Date; ReferenceDate = referenceDate?.Date; AttendancePercent = attendancePercent; UsedDays = usedDays;
            AttendancePeriodStart = attendancePeriodStart?.Date; AttendancePeriodEnd = attendancePeriodEnd?.Date;
            PerfectCompletedMonths = perfectCompletedMonths; ContinuousServiceConfirmed = continuousServiceConfirmed;
            AdjustedAttendanceConfirmed = adjustedAttendanceConfirmed; UsageBucketConfirmed = usageBucketConfirmed;
            ServiceYearScopeConfirmed = serviceYearScopeConfirmed; StandardEmploymentConfirmed = standardEmploymentConfirmed;
        }
        public DateTime? HireDate { get; }
        public DateTime? ReferenceDate { get; }
        public decimal? AttendancePercent { get; }
        public decimal? UsedDays { get; }
        public DateTime? AttendancePeriodStart { get; }
        public DateTime? AttendancePeriodEnd { get; }
        public int? PerfectCompletedMonths { get; }
        public bool? ContinuousServiceConfirmed { get; }
        public bool? AdjustedAttendanceConfirmed { get; }
        public bool? UsageBucketConfirmed { get; }
        public bool? ServiceYearScopeConfirmed { get; }
        public bool? StandardEmploymentConfirmed { get; }
    }
}
