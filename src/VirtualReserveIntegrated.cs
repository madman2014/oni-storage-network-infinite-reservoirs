using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using KSerialization;
using UnityEngine;

namespace ReservoirIntegration
{
    [SerializationConfig(MemberSerialization.OptIn)]
    public sealed partial class VirtualReserveState : KMonoBehaviour, ISim200ms
    {
        [Serialize] private double reserveKg;
        [Serialize] private SimHashes reserveElement;
        [Serialize] private float reserveTemperature;
        [Serialize] private long reserveDiseaseCount;
        [Serialize] private byte reserveDiseaseIdx=255;
        private Guid statusHandle, quantityHandle;
        private static StatusItem blockedStatus, quantityStatus;
        private Storage storage;
        private float target=1024f;
        private bool busy, ready;
        private int failures;
        public double ReserveKg { get { return reserveKg; } }
        public SimHashes ReserveElement { get { return reserveElement; } }
        public float ReserveTemperature { get { return reserveTemperature; } }
        public long ReserveDiseaseCount { get { return reserveDiseaseCount; } }
        public byte ReserveDiseaseIdx { get { return reserveDiseaseIdx; } }

        internal static VirtualReserveState Get(Storage s)
        { return s==null ? null : s.GetComponent<VirtualReserveState>(); }

        internal static void Configure(GameObject go,bool liquid)
        {
            BufferPlan plan=VirtualNetworkHooks.Plan(liquid);
            Storage s=go.GetComponent<Storage>();
            ConduitConsumer c=go.GetComponent<ConduitConsumer>();
            if(s!=null) s.capacityKg=plan.CapacityKg;
            if(c!=null) c.capacityKG=plan.CapacityKg;
            go.AddOrGet<VirtualReserveState>().target=plan.TargetKg;
        }

        private bool ReadPhysical(out double kg,out PrimaryElement first,out bool mixed)
        {
            kg=0; first=null; mixed=false;
            if(storage==null || storage.items==null) return false;
            foreach(GameObject item in storage.items)
            {
                if(item==null) continue;
                PrimaryElement pe=item.GetComponent<PrimaryElement>();
                if(pe==null || pe.Mass<0 || float.IsNaN(pe.Mass) || float.IsInfinity(pe.Mass)) return false;
                if(pe.Mass==0) continue;
                kg+=(double)pe.Mass;
                if(first==null) first=pe;
                else if(first.ElementID!=pe.ElementID) mixed=true;
                if(reserveKg>0 && pe.ElementID!=reserveElement) mixed=true;
            }
            return true;
        }

        internal double PhysicalKg
        {
            get { double kg; PrimaryElement first; bool mixed;
                return ReadPhysical(out kg,out first,out mixed) ? kg : (storage==null?0:storage.MassStored()); }
        }
        internal double TotalKg { get { return reserveKg+PhysicalKg; } }
        internal bool HasValidLedger
        {
            get { return ReserveMath.Valid(reserveKg) && reserveDiseaseCount>=0 &&
                (reserveKg>0 || reserveDiseaseCount==0) &&
                (reserveKg==0 || (!float.IsNaN(reserveTemperature) && !float.IsInfinity(reserveTemperature) &&
                reserveTemperature>0 && ElementLoader.FindElementByHash(reserveElement)!=null)); }
        }

        internal string LockLabel()
        {
            double kg; PrimaryElement first; bool mixed;
            if(!HasValidLedger || !ReadPhysical(out kg,out first,out mixed)) return "库存不可读";
            SimHashes? locked=reserveKg>0?(SimHashes?)reserveElement:
                first==null?(SimHashes?)null:first.ElementID;
            if(!locked.HasValue) return "空库";
            Element e=ElementLoader.FindElementByHash(locked.Value);
            string name=e==null?locked.Value.ToString():e.name.ToString();
            return mixed?"锁定："+name+"；混入异种物质，请先转出":"锁定："+name;
        }
        internal bool Accepts(SimHashes incoming)
        {
            if(!ready || !HasValidLedger) return false;
            Element e=ElementLoader.FindElementByHash(incoming);
            int kind=Design.Kind(storage);
            if(e==null || (kind==2?!e.IsLiquid:!e.IsGas)) return false;
            if(reserveKg>0 && reserveElement!=incoming) return false;
            double kg; PrimaryElement first; bool mixed;
            return ReadPhysical(out kg,out first,out mixed) && !mixed &&
                (first==null || first.ElementID==incoming);
        }

        internal bool IsEmptyForDeconstruction()
        {
            if(storage==null) storage=GetComponent<Storage>();
            double kg; PrimaryElement first; bool mixed;
            bool readable=ReadPhysical(out kg,out first,out mixed);
            return InventorySafety.CanDeconstruct(HasValidLedger,reserveKg,readable,kg);
        }

        protected override void OnSpawn()
        {
            base.OnSpawn();
            storage=GetComponent<Storage>();
            if(storage!=null)
            {
                BufferPlan plan=VirtualNetworkHooks.Plan(Design.Kind(storage)==2);
                target=plan.TargetKg;
                storage.capacityKg=plan.CapacityKg;
                ConduitConsumer c=GetComponent<ConduitConsumer>();
                if(c!=null) c.capacityKG=plan.CapacityKg;
                ready=true;
                if(plan.NeedsOnDemand) Debug.LogWarning("[ReservoirIntegration] configured workload exceeds periodic buffer budget; normal backpressure applies.");
            }
            RefreshGuard();
        }

        public void Sim200ms(float dt)
        {
            if(ready && !busy)
            {
                busy=true;
                try { Rebalance(); }
                catch(Exception ex)
                {
                    // Preserve current physical/serialized state; fail visibly, not repeatedly spam the log.
                    if(failures++==0) Debug.LogError("[ReservoirIntegration] virtual buffer exchange exception: "+ex);
                    ready=false;
                }
                finally { busy=false; }
            }
            RefreshGuard();
        }

        private void Rebalance()
        {
            if(!HasValidLedger) return;
            double physical; PrimaryElement first; bool mixed;
            if(!ReadPhysical(out physical,out first,out mixed) || mixed) return;
            if(physical>target+0.001 && first!=null)
            {
                // Change one existing native chunk at a time. No synthetic mass is exposed to network transactions.
                float desired=(float)Math.Max(0.001,(double)first.Mass-(physical-target));
                Compress(first,desired);
            }
            else if(reserveKg>0 && physical<target)
            {
                // Recreate a native chunk when an output consumed the last physical item.
                float requested=(float)Math.Min(target,(double)target-physical+(first==null?0:first.Mass));
                Refill(first,requested);
            }
        }

        private void Compress(PrimaryElement pe,float desired)
        {
            float old=pe.Mass, next; double v,delta;
            if(pe.MassPerUnit!=1f || !ReserveMath.Plan(reserveKg,old,desired,true,out next,out v,out delta) || next<=0f) return;
            float temp=pe.Temperature;
            if(float.IsNaN(temp)||float.IsInfinity(temp)||temp<=0) return;
            int germs=pe.DiseaseCount;
            byte idx=pe.DiseaseIdx;
            long transfer=ReserveMath.GermPortion(germs,delta,old);
            if(transfer>0 && reserveDiseaseCount>0 && reserveDiseaseIdx!=idx) return;
            if(transfer>long.MaxValue-reserveDiseaseCount) return;
            float blended=ReserveMath.Blend(reserveKg,reserveTemperature,delta,temp);
            pe.Mass=next;
            if(pe.Mass!=next) { pe.Mass=old; throw new InvalidOperationException("Unexpected native mass conversion"); }
            if(transfer>0)
            {
                pe.ModifyDiseaseCount(-(int)transfer,"Network reserve compression");
                reserveDiseaseIdx=idx;
            }
            reserveElement=pe.ElementID;
            reserveTemperature=blended;
            reserveDiseaseCount+=transfer;
            reserveKg=v;
            Notify(pe);
        }

        private void Refill(PrimaryElement pe,float desired)
        {
            float old=pe==null?0f:pe.Mass, next; double v,delta;
            if(pe!=null && pe.MassPerUnit!=1f) return;
            if(!ReserveMath.Plan(reserveKg,old,desired,false,out next,out v,out delta)) return;
            long transfer=ReserveMath.GermPortion(reserveDiseaseCount,delta,reserveKg);
            int existing=pe==null?0:pe.DiseaseCount;
            if(transfer>int.MaxValue-existing) return;
            if(transfer>0 && existing>0 && pe.DiseaseIdx!=reserveDiseaseIdx) return;
            float blend=pe==null?reserveTemperature:ReserveMath.Blend(old,pe.Temperature,delta,reserveTemperature);
            if(pe==null)
            {
                // Native creation stores the chunk and emits the same event as normal ingress.
                pe=Design.Kind(storage)==2 ?
                    storage.AddLiquid(reserveElement,next,reserveTemperature,255,0,false,false) :
                    storage.AddGasChunk(reserveElement,next,reserveTemperature,255,0,false,false);
                if(pe==null) return;
                if(pe.Mass!=next)
                {
                    double actual=pe.Mass;
                    if(actual>0 && actual<=reserveKg && reserveKg-(reserveKg-actual)==actual)
                    {
                        // Account for the actual native addition and disable exchange for inspection.
                        reserveKg-=actual;
                        Notify(pe);
                        throw new InvalidOperationException("Unexpected native creation mass; actual mass debited");
                    }
                    throw new InvalidOperationException("Unexpected native creation mass");
                }
            }
            else
            {
                pe.Mass=next;
                if(pe.Mass!=next) { pe.Mass=old; throw new InvalidOperationException("Unexpected native refill mass"); }
                pe.Temperature=blend;
            }
            if(transfer>0) pe.AddDisease(reserveDiseaseIdx,(int)transfer,"Network reserve refill");
            reserveDiseaseCount-=transfer;
            reserveKg=v;
            if(reserveKg==0)
            {
                reserveDiseaseCount=0; reserveDiseaseIdx=255;
                reserveTemperature=0; reserveElement=default(SimHashes);
            }
            Notify(pe);
        }

        private void Notify(PrimaryElement pe)
        {
            storage.Trigger((int)GameHashes.OnStorageChange,(object)pe.gameObject);
            if(storage.OnStorageChange!=null) storage.OnStorageChange(pe.gameObject);
            VirtualNetworkHooks.Invalidate(storage);
        }

        private static string MassText(double kg)
        { return kg.ToString("0.#########",CultureInfo.InvariantCulture); }

        private static string ResolveQuantity(string text,object data)
        {
            VirtualReserveState s=data as VirtualReserveState;
            if(s==null) return text;
            return text.Replace("{RI_TOTAL}",MassText(s.TotalKg))
                .Replace("{RI_VIRTUAL}",MassText(s.reserveKg))
                .Replace("{RI_BUFFER}",MassText(s.PhysicalKg));
        }

        internal void RefreshGuard()
        {
            bool blocked=!IsEmptyForDeconstruction();
            Deconstructable dc=GetComponent<Deconstructable>();
            if(blocked && dc!=null && dc.IsMarkedForDeconstruction()) dc.CancelDeconstruction();
            KSelectable sel=GetComponent<KSelectable>();
            if(sel==null) return;
            if(quantityHandle==Guid.Empty)
            {
                if(quantityStatus==null) quantityStatus=new StatusItem("XDRI_ReserveQuantity",
                    "库存总量：{RI_TOTAL} kg","虚拟库存：{RI_VIRTUAL} kg；物理缓冲：{RI_BUFFER} kg。",
                    "",StatusItem.IconType.Info,NotificationType.Neutral,false,default(HashedString),0,false,ResolveQuantity);
                quantityHandle=sel.AddStatusItem(quantityStatus,this);
            }
            if(blocked && statusHandle==Guid.Empty)
            {
                if(blockedStatus==null) blockedStatus=new StatusItem("XDRI_InventoryDeconstructLock",
                    "库存未清空，禁止拆除","请通过管道或网络出网端口清空虚拟库存及物理缓冲区，再拆除建筑。",
                    "",StatusItem.IconType.Info,NotificationType.Neutral,false,default(HashedString),0,false,null);
                statusHandle=sel.AddStatusItem(blockedStatus,this);
            }
            else if(!blocked && statusHandle!=Guid.Empty)
            {
                sel.RemoveStatusItem(statusHandle,false); statusHandle=Guid.Empty;
            }
        }
        protected override void OnCleanUp()
        {
            ready=false;
            KSelectable sel=GetComponent<KSelectable>();
            if(sel!=null && statusHandle!=Guid.Empty) sel.RemoveStatusItem(statusHandle,false);
            if(sel!=null && quantityHandle!=Guid.Empty) sel.RemoveStatusItem(quantityHandle,false);
            base.OnCleanUp();
        }
    }

    [HarmonyPatch(typeof(ConduitConsumer),"Consume",new Type[]{typeof(float),typeof(ConduitFlow)})]
    internal static class PipeElementGuardPatch
    {
        private static bool Prefix(ConduitConsumer __instance,ConduitFlow __1,int ___utilityCell)
        {
            VirtualReserveState state=VirtualReserveState.Get(__instance.storage);
            if(state==null || !__instance.IsConnected || __1==null) return true;
            var contents=__1.GetContents(___utilityCell);
            if(contents.mass<=0 || state.Accepts(contents.element)) return true;
            __instance.IsSatisfied=false;
            __instance.consumedLastTick=false;
            return false;
        }
    }

    internal static class ReservoirDeconstructionGate
    {
        internal static bool IsOwnTank(Deconstructable dc)
        {
            if(dc==null) return false;
            KPrefabID p=dc.GetComponent<KPrefabID>();
            return p!=null && (p.PrefabTag==(Tag)Design.LiquidId || p.PrefabTag==(Tag)Design.GasId);
        }
        internal static bool Allow(Deconstructable dc)
        {
            if(!IsOwnTank(dc)) return true;
            VirtualReserveState state=dc.GetComponent<VirtualReserveState>();
            return state!=null && state.IsEmptyForDeconstruction();
        }
        internal static void Reject(Deconstructable dc,ref bool marked)
        {
            if(dc.IsMarkedForDeconstruction()) dc.CancelDeconstruction();
            marked=false;
            Debug.Log("[ReservoirIntegration] Deconstruction blocked: inventory not empty or unreadable.");
        }
    }
    [HarmonyPatch(typeof(Deconstructable),"QueueDeconstruction",new Type[]{typeof(bool)})]
    internal static class QueueInventoryGuardPatch
    {
        private static bool Prefix(Deconstructable __instance,ref bool ___isMarkedForDeconstruction)
        {
            if(ReservoirDeconstructionGate.Allow(__instance)) return true;
            ReservoirDeconstructionGate.Reject(__instance,ref ___isMarkedForDeconstruction); return false;
        }
    }
    [HarmonyPatch(typeof(Deconstructable),"OnCompleteWork",new Type[]{typeof(WorkerBase)})]
    internal static class CompleteInventoryGuardPatch
    {
        private static bool Prefix(Deconstructable __instance,ref bool ___isMarkedForDeconstruction)
        {
            if(ReservoirDeconstructionGate.Allow(__instance)) return true;
            ReservoirDeconstructionGate.Reject(__instance,ref ___isMarkedForDeconstruction); return false;
        }
    }
}
