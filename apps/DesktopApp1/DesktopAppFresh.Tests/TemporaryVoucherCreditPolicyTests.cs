using System;
using DesktopAppFresh;

namespace DesktopAppFresh.Tests
{
    internal static class TemporaryVoucherCreditPolicyTests
    {
        public static void Run()
        {
            Assert(TemporaryVoucherCreditPolicy.GetNextExpectedSequence(Array.Empty<int>()) == 1,
                "the first temporary voucher must be sequence 1");
            Assert(TemporaryVoucherCreditPolicy.GetNextExpectedSequence(new[] { 1 }) == 2,
                "sequence 2 must follow accepted sequence 1");
            Assert(!TemporaryVoucherCreditPolicy.CanAcceptSequence(2, 1),
                "sequence 2 must be rejected before sequence 1");
            Assert(TemporaryVoucherCreditPolicy.CanAcceptSequence(2, 2),
                "the expected voucher sequence must be accepted");

            var now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
            var currentCreditUntil = now.AddDays(3);
            Assert(TemporaryVoucherCreditPolicy.CalculateAccessUntilUtc(now, currentCreditUntil, null, 7)
                == currentCreditUntil.AddDays(7), "weekly credit must add 7 days to remaining access");
            Assert(TemporaryVoucherCreditPolicy.CalculateAccessUntilUtc(now, null, null, 30)
                == now.AddDays(30), "monthly credit must add 30 days from now when no time remains");
            Assert(TemporaryVoucherCreditPolicy.CalculateAccessUntilUtc(now, null, null, 365)
                == now.AddDays(365), "yearly credit must add 365 days from now when no time remains");
            Assert(TemporaryVoucherCreditPolicy.CalculateAccessUntilUtc(now, now.AddDays(-1), null, 7)
                == now.AddDays(7), "late payment must begin from acceptance time after old access expired");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
