using System;
using System.Collections.Generic;
using UnityEngine;

namespace ReservoirIntegration
{
    public sealed partial class VirtualReserveState
    {
        internal static int NativeFluidServerKind(Storage source)
        {
            if(source==null || Get(source)!=null)return 0;
            KPrefabID k=source.GetComponent<KPrefabID>();
            if(k==null)return 0;
            foreach(string size in new string[]{"Small","Medium","Large"})
            {
                if(k.PrefabTag==(Tag)("StorageNetwork"+size+"LiquidServer"))return 2;
                if(k.PrefabTag==(Tag)("StorageNetwork"+size+"GasServer"))return 1;
            }
            return 0;
        }

        // Only the chosen element is moved from a physical multi-element server.
        // The destination ledger is preflighted before touching any native object.
        private static bool TryBuildNativePlan(Storage source,VirtualReserveState dest,SimHashes selected,
            out WholePlan plan,out string reason)
        {
            plan=null;reason="库存不可读取或正在交换";
            if(source==null || dest==null || source==dest.storage || source.items==null ||
                !dest.ready || dest.busy || dest.storage==null || !dest.HasValidLedger)return false;
            int kind=NativeFluidServerKind(source);
            if(kind==0 || kind!=Design.Kind(dest.storage) || !dest.Accepts(selected))
            {reason="目标无限库不接收该物质或气液类型不兼容";return false;}
            WholePlan q=new WholePlan();
            q.Element=selected;q.Mass=dest.reserveKg;q.Temp=dest.reserveTemperature;
            q.Germs=dest.reserveDiseaseCount;q.Disease=dest.reserveDiseaseIdx;
            if(q.Germs>0 && q.Disease==255){reason="目标虚拟病菌状态不可读";return false;}
            HashSet<PrimaryElement> seen=new HashSet<PrimaryElement>();
            double sum;
            foreach(GameObject item in source.items)
            {
                if(item==null)continue;
                PrimaryElement pe=item.GetComponent<PrimaryElement>();
                if(pe==null){reason="源服务器物质对象不可读取";return false;}
                if(pe.ElementID!=selected || pe.Mass==0)continue;
                if(!seen.Add(pe)){reason="源服务器存在重复物质对象，拒绝转移";return false;}
                if(pe.MassPerUnit!=1f || pe.Mass<=0 || float.IsNaN(pe.Mass)||float.IsInfinity(pe.Mass)||
                    float.IsNaN(pe.Temperature)||float.IsInfinity(pe.Temperature)||pe.Temperature<=0)
                {reason="源服务器物质状态不适合全量转移";return false;}
                if(!WholeReserveMath.TrySum(q.Mass,pe.Mass,out sum))
                {reason="目标虚拟容量不足或合并将损失质量精度";return false;}
                q.Temp=ReserveMath.Blend(q.Mass,q.Temp,pe.Mass,pe.Temperature);q.Mass=sum;
                if(!WholeReserveMath.TrySum(q.SourceTotal,pe.Mass,out sum))
                {reason="源服务器总量不能无损合并";return false;}
                q.SourceTotal=sum;
                if(!AddGerms(ref q.Germs,ref q.Disease,pe.DiseaseCount,pe.DiseaseIdx))
                {reason="病菌状态异常或数量超出安全范围";return false;}
                q.Chunks.Add(new Chunk{Pe=pe,Mass=pe.Mass,Germs=pe.DiseaseCount,Disease=pe.DiseaseIdx,Keep=pe.KeepZeroMassObject});
            }
            if(q.Chunks.Count==0){reason="源服务器已没有所选物质";return false;}

            plan=q;reason=null;return true;
        }

        internal static bool CanMoveAllFrom(Storage source,VirtualReserveState dest,SimHashes selected,out string reason)
        {
            double mass;
            return PreviewMoveAllFrom(source,dest,selected,out mass,out reason);
        }

        internal static bool PreviewMoveAllFrom(Storage source,VirtualReserveState dest,SimHashes selected,
            out double mass,out string reason)
        {
            mass=0;WholePlan q;
            VirtualReserveState from=Get(source);
            bool ok=from!=null?from.TryBuildWholePlan(dest,selected,out q,out reason):
                TryBuildNativePlan(source,dest,selected,out q,out reason);
            if(ok)mass=q.SourceTotal;
            return ok;
        }

        internal static bool MoveAllFrom(Storage source,VirtualReserveState dest,SimHashes selected,out double moved,out string reason)
        {
            VirtualReserveState from=Get(source);
            if(from!=null)return from.MoveWhole(dest,selected,out moved,out reason);
            moved=0;WholePlan q;
            if(!TryBuildNativePlan(source,dest,selected,out q,out reason))return false;
            return CommitWholePlan(source,null,dest,q,out moved,out reason);
        }
    }
}
