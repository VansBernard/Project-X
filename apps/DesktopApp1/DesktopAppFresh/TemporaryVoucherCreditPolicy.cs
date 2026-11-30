using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopAppFresh
{
    public static class TemporaryVoucherCreditPolicy
    {
        public static int GetNextExpectedSequence(IEnumerable<int> acceptedSequences)
        {
            return acceptedSequences.DefaultIfEmpty(0).Max() + 1;
        }

        public static bool CanAcceptSequence(int sequenceNumber, int expectedSequence)
        {
            return sequenceNumber > 0 && sequenceNumber == expectedSequence;
        }

        public static DateTime CalculateAccessUntilUtc(
            DateTime nowUtc,
            DateTime? currentCreditUntilUtc,
            DateTime? initialAccessUntilUtc,
            int durationDays)
        {
            if (durationDays <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(durationDays));
            }

            var now = nowUtc.Kind == DateTimeKind.Utc ? nowUtc : nowUtc.ToUniversalTime();
            var prior = currentCreditUntilUtc ?? initialAccessUntilUtc;
            if (prior.HasValue && prior.Value.Kind != DateTimeKind.Utc)
            {
                prior = prior.Value.ToUniversalTime();
            }

            var startsAt = prior.HasValue && prior.Value > now ? prior.Value : now;
            return startsAt.AddDays(durationDays);
        }
    }
}
