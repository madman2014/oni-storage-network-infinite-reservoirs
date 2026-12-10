using System;
using System.Collections.Generic;
using UnityEngine;

namespace ReservoirIntegration
{
    public static class WholeReserveMath
    {
        // Reject a merge if the sum cannot represent both inputs exactly.
        public static bool TrySum(double a,double b,out double sum)
        {
            sum=a+b;
            if(!ReserveMath.Valid(a)||!ReserveMath.Valid(b)||!ReserveMath.Valid(sum)) return false;
            double z=sum-a;
            return (a-(sum-z))+(b-z)==0;
        }
    }

    public sealed partial class VirtualReserveState
    {
        private sealed class Chunk
        {
            internal PrimaryElement Pe;
            internal float Mass;
            internal byte Disease;
            internal int Germs;
            internal bool Keep;
        }
        private sealed class WholePlan
        {
            internal double Mass,SourceTotal;
            internal SimHashes Element;
            internal float Temp;
            internal long Germs;
            internal byte Disease=255;
            internal List<Chunk> Chunks=new List<Chunk>();
        }

        private static bool AddGerms(ref long total,ref byte idx,long count,byte incoming)
        {
            if(count<0 || count>long.MaxValue-total) return false;
            if(count==0) return true;
            if(incoming==255 || (total>0 && incoming!=idx)) return false;
            idx=incoming;total+=count;return true;
        }

        private bool TryBuildWholePlan(VirtualReserveState dest,SimHashes selected,out WholePlan plan,out string reason)
        {
            plan=null;reason="库存不可读取或正在交换";
            if(dest==null || dest==this || !ready || !dest.ready || busy || dest.busy ||
                storage==null || dest.storage==null || !HasValidLedger || !dest.HasValidLedger) return false;
            double physical;PrimaryElement first;bool mixed;
            if(!ReadPhysical(out physical,out first,out mixed)) return false;
            if(mixed){reason="源库含异种物质，请先清理缓冲区";return false;}
            if(reserveKg<=0 && physical<=0){reason="源库为空";return false;}
            SimHashes element=reserveKg>0?reserveElement:first.ElementID;
            if(element!=selected || !dest.Accepts(element) || Design.Kind(storage)!=Design.Kind(dest.storage))
            {reason="目标不是同类物质无限库，或目标含异种物质";return false;}
            WholePlan q=new WholePlan();
            q.Element=element;
            q.Mass=dest.reserveKg;
            q.Temp=dest.reserveTemperature;
            q.Germs=dest.reserveDiseaseCount;q.Disease=dest.reserveDiseaseIdx;
            q.SourceTotal=reserveKg;
            double sum;
            if(!WholeReserveMath.TrySum(q.Mass,reserveKg,out sum))
            {reason="目标虚拟容量不足或合并将损失质量精度";return false;}
            q.Temp=ReserveMath.Blend(q.Mass,q.Temp,reserveKg,reserveTemperature);q.Mass=sum;
            if(!AddGerms(ref q.Germs,ref q.Disease,reserveDiseaseCount,reserveDiseaseIdx))
            {reason="病菌类型不同或数量超出安全范围";return false;}
            foreach(GameObject item in storage.items)
            {
                if(item==null) continue;
                PrimaryElement pe=item.GetComponent<PrimaryElement>();
                if(pe==null){reason="源库物质对象不可读取";return false;}
                if(pe.Mass==0) continue;
                if(pe.ElementID!=element || pe.MassPerUnit!=1f || pe.Mass<0 ||
                    float.IsNaN(pe.Temperature)||float.IsInfinity(pe.Temperature)||pe.Temperature<=0)
                {reason="源库物质状态不适合全量转移";return false;}
                if(!WholeReserveMath.TrySum(q.Mass,pe.Mass,out sum))
                {reason="目标虚拟容量不足或合并将损失质量精度";return false;}
                q.Temp=ReserveMath.Blend(q.Mass,q.Temp,pe.Mass,pe.Temperature);q.Mass=sum;
                if(!WholeReserveMath.TrySum(q.SourceTotal,pe.Mass,out sum))
                {reason="源库总量不能无损合并";return false;}
                q.SourceTotal=sum;
                if(!AddGerms(ref q.Germs,ref q.Disease,pe.DiseaseCount,pe.DiseaseIdx))
                {reason="病菌类型不同或数量超出安全范围";return false;}
                q.Chunks.Add(new Chunk{Pe=pe,Mass=pe.Mass,Germs=pe.DiseaseCount,Disease=pe.DiseaseIdx,Keep=pe.KeepZeroMassObject});
            }
            // Do not leave a reserve that the existing refill logic cannot merge
            // with the recipient's physical germ type.
            if(q.Germs>0)
            {
                foreach(GameObject item in dest.storage.items)
                {
                    if(item==null) continue;
                    PrimaryElement pe=item.GetComponent<PrimaryElement>();
                    if(pe==null || (pe.Mass>0 && pe.DiseaseCount>0 && pe.DiseaseIdx!=q.Disease))
                    {reason="目标缓冲区病菌类型不兼容";return false;}
                }
            }
            plan=q;reason=null;return true;
        }

        internal bool CanMoveWhole(VirtualReserveState dest,SimHashes selected,out string reason)
        {WholePlan p;return TryBuildWholePlan(dest,selected,out p,out reason);}

        internal bool MoveWhole(VirtualReserveState dest,SimHashes selected,out double moved,out string reason)
        {
            moved=0;WholePlan plan;
            if(!TryBuildWholePlan(dest,selected,out plan,out reason)) return false;
            busy=true;dest.busy=true;
            // Preserve native objects until every staged mass and germ change is verified.
            // This allows rollback before either serialized ledger is changed.
            try
            {
                try
                {
                    foreach(Chunk c in plan.Chunks)
                    {
                        c.Pe.KeepZeroMassObject=true;
                        c.Pe.Mass=0f;
                        if(c.Pe.Mass!=0f)throw new InvalidOperationException("native mass did not clear");
                        if(c.Germs>0)c.Pe.ModifyDiseaseCount(-c.Germs,"Whole reserve transfer");
                        if(c.Pe.DiseaseCount!=0)throw new InvalidOperationException("native disease did not clear");
                    }
                }
                catch(Exception ex)
                {
                    bool restored=true;
                    foreach(Chunk c in plan.Chunks)
                    {
                        try
                        {
                            if(c.Pe==null){restored=false;continue;}
                            c.Pe.KeepZeroMassObject=true;c.Pe.Mass=c.Mass;
                            int diff=c.Germs-c.Pe.DiseaseCount;
                            if(diff>0)c.Pe.AddDisease(c.Disease,diff,"Whole reserve rollback");
                            else if(diff<0)c.Pe.ModifyDiseaseCount(diff,"Whole reserve rollback");
                            c.Pe.KeepZeroMassObject=c.Keep;
                            if(c.Pe.Mass!=c.Mass || c.Pe.DiseaseCount!=c.Germs)restored=false;
                        }
                        catch(Exception){restored=false;}
                    }
                    reason=restored?"物理缓冲操作失败，已回退":"物理缓冲回退异常，请停止并读回测试存档";
                    if(!restored){ready=false;dest.ready=false;}
                    Debug.LogError("[ReservoirIntegration] whole transfer aborted: "+ex);
                    return false;
                }

                // Commit both ledgers synchronously, without allocating virtual mass as physical objects.
                dest.reserveKg=plan.Mass;dest.reserveElement=plan.Element;dest.reserveTemperature=plan.Temp;
                dest.reserveDiseaseCount=plan.Germs;dest.reserveDiseaseIdx=plan.Disease;
                reserveKg=0;reserveElement=default(SimHashes);reserveTemperature=0;reserveDiseaseCount=0;reserveDiseaseIdx=255;
                moved=plan.SourceTotal;reason=null;
                // Native zero-mass objects can now be cleaned up. No nonzero mass is discarded.
                foreach(Chunk c in plan.Chunks)
                {
                    try
                    {
                        if(c.Pe==null)continue;
                        c.Pe.KeepZeroMassObject=c.Keep;
                        if(c.Pe.Mass==0 && c.Pe.DiseaseCount==0) storage.ConsumeIgnoringDisease(c.Pe.gameObject);
                    }
                    catch(Exception e){Debug.LogWarning("[ReservoirIntegration] zero chunk cleanup: "+e.Message);}
                }
                try
                {
                    dest.Rebalance();
                    VirtualNetworkHooks.Invalidate(storage);VirtualNetworkHooks.Invalidate(dest.storage);
                    RefreshGuard();dest.RefreshGuard();
                }
                catch(Exception e){Debug.LogWarning("[ReservoirIntegration] whole transfer committed; UI/refill refresh: "+e.Message);}
                Debug.Log("[ReservoirIntegration] whole reserve transfer committed kg="+moved.ToString("R"));
                return true;
            }
            finally{busy=false;dest.busy=false;}
        }
    }
}
