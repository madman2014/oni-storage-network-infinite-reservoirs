using System;

namespace ReservoirIntegration
{
    // A nonzero remainder is not disposable merely because it is below a UI threshold.
    public static class InventorySafety
    {
        public static bool CanDeconstruct(bool ledgerAvailable, double reserveKg,
            bool bufferReadable, double bufferKg)
        {
            return ledgerAvailable && bufferReadable &&
                IsExactZero(reserveKg) && IsExactZero(bufferKg);
        }

        private static bool IsExactZero(double mass)
        {
            return !Double.IsNaN(mass) && !Double.IsInfinity(mass) && mass == 0.0;
        }
    }
}
