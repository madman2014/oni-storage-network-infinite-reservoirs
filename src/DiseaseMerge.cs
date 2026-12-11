using System;

namespace ReservoirIntegration
{
    // Extend the game's single-disease competition model to a long virtual ledger.
    // Ordinary int-sized competition uses the game's own function, provided its
    // intermediate result stays safely within the native count range.
    internal static class DiseaseMerge
    {
        internal static bool TryMerge(long existing,byte existingIdx,long incoming,byte incomingIdx,
            out long count,out byte idx)
        {
            count=existing;idx=existingIdx;
            if(existing<0 || incoming<0 || (existing>0 && existingIdx==255) ||
                (incoming>0 && incomingIdx==255))return false;
            if(incoming==0){if(count==0)idx=255;return true;}
            if(existing==0){count=incoming;idx=incomingIdx;return true;}
            if(existingIdx==incomingIdx)
            {
                if(incoming>long.MaxValue-existing)return false;
                count=existing+incoming;return true;
            }
            var diseases=Db.Get().Diseases;
            if(existingIdx>=diseases.Count || incomingIdx>=diseases.Count)return false;
            double a=diseases[incomingIdx].strength,b=diseases[existingIdx].strength;
            if(!(a>0) || !(b>0) || double.IsInfinity(a) || double.IsInfinity(b))return false;
            double x=a*incoming,y=b*existing;
            // Same competition branches as CalculateFinalDiseaseInfo, evaluated
            // in double for virtual counts outside the native int range.
            double result=x>y?existing-(x/y)*incoming:incoming-(y/x)*existing;
            byte winner=x>y?(result<0?incomingIdx:existingIdx):(result<0?existingIdx:incomingIdx);
            double magnitude=Math.Abs(result);
            if(double.IsNaN(magnitude)||double.IsInfinity(magnitude)||magnitude>=9223372036854775808d)return false;
            float fx=(float)a*(float)incoming,fy=(float)b*(float)existing;
            float nativeResult=fx>fy?(float)existing-(fx/fy)*(float)incoming:
                (float)incoming-(fy/fx)*(float)existing;
            if(existing<=int.MaxValue && incoming<=int.MaxValue && magnitude<2000000000d &&
                fx>0 && fy>0 && !float.IsInfinity(fx) && !float.IsInfinity(fy) &&
                Math.Abs(nativeResult)<2000000000f)
            {
                var native=Klei.SimUtil.CalculateFinalDiseaseInfo(incomingIdx,(int)incoming,existingIdx,(int)existing);
                if(native.count<0 || (native.count>0 && native.idx==255))return false;
                count=native.count;idx=count==0?(byte)255:native.idx;return true;
            }
            count=(long)magnitude;idx=count==0?(byte)255:winner;return true;
        }
    }
}
