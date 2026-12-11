using System;
namespace ReservoirIntegration
{
    public static class ReserveMath
    {
        // Gameplay-scale effectively unlimited reserve; bound double arithmetic.
        public const double MaxReserve = 1e12;
        public static bool Valid(double x)
        { return x >= 0 && x <= MaxReserve && !Double.IsNaN(x) && !Double.IsInfinity(x); }
        private static float Step(float f, int sign)
        {
            if (f <= 0 && sign < 0) return 0;
            return BitConverter.ToSingle(BitConverter.GetBytes(BitConverter.ToInt32(BitConverter.GetBytes(f),0)+sign),0);
        }
        public static bool Plan(double reserve, float physical, float target, bool intoReserve,
            out float next, out double newReserve, out double moved)
        {
            next=physical; newReserve=reserve; moved=0;
            if (!Valid(reserve) || float.IsNaN(physical) || float.IsInfinity(physical) ||
                physical<0 || target<0 || float.IsNaN(target) || float.IsInfinity(target)) return false;
            double wanted=intoReserve ? Math.Min((double)physical-target, MaxReserve-reserve) :
                Math.Min((double)target-physical,reserve);
            if (wanted<=0) return false;
            double ideal=intoReserve ? (double)physical-wanted : (double)physical+wanted;
            float candidate=(float)ideal;
            if (intoReserve && candidate<ideal) candidate=Step(candidate,1);
            if (!intoReserve && candidate>ideal) candidate=Step(candidate,-1);
            for(int i=0;i<64;i++)
            {
                double delta=intoReserve ? (double)physical-candidate : (double)candidate-physical;
                if(delta<=0 || delta>wanted) break;
                double v=intoReserve ? reserve+delta : reserve-delta;
                // Never silently round away a mass transfer in the double ledger.
                bool exact=intoReserve ? v-reserve==delta : reserve-v==delta;
                bool physicalExact=intoReserve ? (double)candidate+delta==(double)physical :
                    (double)physical+delta==(double)candidate;
                if(Valid(v) && exact && physicalExact)
                { next=candidate; newReserve=v; moved=delta; return true; }
                candidate=Step(candidate,intoReserve?1:-1);
            }
            return false;
        }
        public static float Blend(double oldMass, float oldTemp, double addedMass,float addedTemp)
        {
            if(oldMass<=0) return addedTemp;
            if(addedMass<=0) return oldTemp;
            return (float)((oldMass*(double)oldTemp+addedMass*(double)addedTemp)/(oldMass+addedMass));
        }
        public static long GermPortion(long total,double moved,double mass)
        {
            if(total<=0 || moved<=0 || mass<=0) return 0;
            if(moved>=mass) return total;
            double fraction=(double)total*(moved/mass);
            return fraction>=(double)total?total:(long)Math.Floor(fraction);
        }
    }
}
