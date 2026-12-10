using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace ReservoirIntegration
{
    internal static class VirtualNetworkHooks
    {
        private static Assembly network;
        private static MethodInfo invalidate, getStorages, isInventory;
        private static PropertyInfo recordStorage;
        private static bool invalidationFailed;
        private static readonly float DisplayCapacity=(float)(ReserveMath.MaxReserve+BufferPolicy.MaxCapacityKg);

        internal static BufferPlan Plan(bool liquid)
        {
            double rate=liquid?20:5,multiplier=1;
            try
            {
                if(network!=null)
                {
                    Type config=network.GetType("StorageNetwork.Config",true);
                    object instance=config.GetProperty("Instance",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).GetValue(null,null);
                    rate=Convert.ToDouble(config.GetProperty(liquid?"LiquidOutputMaxKgPerSecond":"GasOutputMaxKgPerSecond").GetValue(instance,null));
                    multiplier=Convert.ToDouble(config.GetProperty("PortCapacityMultiplier").GetValue(instance,null));
                }
                return BufferPolicy.Calculate(liquid,32,32,rate,multiplier,1);
            }
            catch { return BufferPolicy.Calculate(liquid,32,32,liquid?20:5,1,1); }
        }
        private static MethodInfo Method(Type t,string name,Type[] args)
        {
            MethodInfo m=AccessTools.Method(t,name,args);
            if(m==null) throw new MissingMethodException(t.FullName,name);
            return m;
        }
        private static HarmonyMethod Hook(string name)
        { return new HarmonyMethod(typeof(VirtualNetworkHooks),name); }

        internal static void Install(Assembly a,Harmony h)
        {
            network=a;
            Type selector=a.GetType("StorageNetwork.Services.StorageTargetSelector",true);
            Type index=a.GetType("StorageNetwork.Services.StorageNetworkContentIndexService",true);
            Type shadow=a.GetType("StorageNetwork.Services.StorageNetworkContentShadowReader",true);
            Type panel=a.GetType("StorageNetwork.UI.StorageNetworkPanel",true);
            Type record=a.GetType("StorageNetwork.Services.StorageNetworkContentIndexService+StorageContentRecord",true);
            recordStorage=record.GetProperty("Storage",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance);
            if(recordStorage==null) throw new MissingMemberException(record.FullName,"Storage");
            invalidate=Method(index,"ForceNativeInvalidation",new Type[]{typeof(Storage)});
            getStorages=Method(shadow,"GetStorages",new Type[]{typeof(int),typeof(bool)});
            isInventory=Method(shadow,"IsInventoryStorage",new Type[]{typeof(Storage)});
            MethodInfo accept=Method(selector,"IsElementOutputStorageAccepting",new Type[]{typeof(Storage),typeof(Element),typeof(Tag)});
            MethodInfo metrics=Method(index,"TryGetStorageMetrics",new Type[]{typeof(Storage),typeof(bool),typeof(float).MakeByRefType(),typeof(float).MakeByRefType()});
            MethodInfo detail=AccessTools.Method(index,"AddIndexedItemTotal");
            MethodInfo detailRead=AccessTools.Method(index,"TryReadSingleStorageItemTotals");
            MethodInfo category=AccessTools.Method(panel,"GetCategorySummaryStoredMass");
            MethodInfo main=AccessTools.Method(panel,"TryGetMainIndexedMetrics");
            if(detail==null || detailRead==null || category==null || main==null) throw new MissingMethodException("StorageNetwork display API");
            List<MethodInfo> targetMethods=new List<MethodInfo>();
            List<MethodInfo> findMethods=new List<MethodInfo>();
            foreach(MethodInfo m in selector.GetMethods(BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic))
            {
                ParameterInfo[] ps=m.GetParameters();
                if((m.Name=="IsUsableOutputTarget" || m.Name=="IsUsableOutputTargetNative") &&
                    m.ReturnType==typeof(bool) && ps.Length>=2 &&
                    ps[0].ParameterType==typeof(Storage) && ps[1].ParameterType==typeof(GameObject))
                    targetMethods.Add(m);
                if(m.Name=="FindOutputTarget" && m.ReturnType==typeof(Storage) && ps.Length>=1 && ps[0].ParameterType==typeof(GameObject))
                    findMethods.Add(m);
            }
            if(targetMethods.Count<2 || findMethods.Count<1) throw new MissingMethodException("StorageNetwork target selection");
            h.Patch(accept,postfix:Hook("AcceptElement"));
            foreach(MethodInfo m in targetMethods) h.Patch(m,postfix:Hook("AcceptObject"));
            foreach(MethodInfo m in findMethods) h.Patch(m,postfix:Hook("CheckSelected"));
            h.Patch(metrics,postfix:Hook("StorageMetrics"));
            h.Patch(detail,prefix:Hook("AddDisplayReserve"));
            h.Patch(detailRead,postfix:Hook("ItemTotalMass"));
            h.Patch(category,postfix:Hook("CategoryMass"));
            h.Patch(main,postfix:Hook("MainMetrics"));
            foreach(string name in new string[]{"CreateEnrollableBuildingRow","UpdateEnrollableBuildingRowLive","CreateTargetSelectionRow"})
            {
                MethodInfo m=AccessTools.Method(panel,name);
                if(m!=null) h.Patch(m,transpiler:Hook("DisplayReads"));
            }
            Debug.Log("[ReservoirIntegration] virtual reserve filters and display patches installed");
        }
        internal static void Invalidate(Storage s)
        {
            if(invalidate==null || invalidationFailed) return;
            try { invalidate.Invoke(null,new object[]{s}); }
            catch(Exception ex)
            {
                invalidationFailed=true;
                Debug.LogWarning("[ReservoirIntegration] explicit network index invalidation failed; native storage event remains active: "+ex.Message);
            }
        }
        private static void AcceptElement(Storage __0,Element __1,ref bool __result)
        {
            VirtualReserveState state=VirtualReserveState.Get(__0);
            if(__result && state!=null && (__1==null || !state.Accepts(__1.id))) __result=false;
        }
        private static bool AcceptItem(Storage s,GameObject item)
        {
            VirtualReserveState state=VirtualReserveState.Get(s);
            if(state==null) return true;
            PrimaryElement pe=item==null?null:item.GetComponent<PrimaryElement>();
            return pe!=null && state.Accepts(pe.ElementID);
        }
        private static void AcceptObject(Storage __0,GameObject __1,ref bool __result)
        { if(__result && !AcceptItem(__0,__1)) __result=false; }
        private static void CheckSelected(GameObject __0,ref Storage __result)
        { if(__result!=null && !AcceptItem(__result,__0)) __result=null; }

        private static float DisplayMass(Storage s)
        {
            VirtualReserveState state=VirtualReserveState.Get(s);
            return state==null?s.MassStored():(float)state.TotalKg;
        }
        private static float DisplayCap(Storage s)
        { return VirtualReserveState.Get(s)==null?s.Capacity():DisplayCapacity; }

        private static float DisplayRemaining(Storage s)
        {
            VirtualReserveState state=VirtualReserveState.Get(s);
            return state==null?s.RemainingCapacity():(float)Math.Max(0,(double)DisplayCapacity-state.TotalKg);
        }
        private static IEnumerable<CodeInstruction> DisplayReads(IEnumerable<CodeInstruction> input)
        {
            MethodInfo mass=AccessTools.Method(typeof(Storage),"MassStored",Type.EmptyTypes);
            MethodInfo cap=AccessTools.Method(typeof(Storage),"Capacity",Type.EmptyTypes);
            MethodInfo dm=AccessTools.Method(typeof(VirtualNetworkHooks),"DisplayMass");
            MethodInfo dc=AccessTools.Method(typeof(VirtualNetworkHooks),"DisplayCap");
            MethodInfo rem=AccessTools.Method(typeof(Storage),"RemainingCapacity",Type.EmptyTypes);
            MethodInfo dr=AccessTools.Method(typeof(VirtualNetworkHooks),"DisplayRemaining");
            foreach(CodeInstruction i in input)
            {
                if((i.opcode==OpCodes.Call || i.opcode==OpCodes.Callvirt) && Equals(i.operand,mass))
                { i.opcode=OpCodes.Call; i.operand=dm; }
                else if((i.opcode==OpCodes.Call || i.opcode==OpCodes.Callvirt) && Equals(i.operand,cap))
                { i.opcode=OpCodes.Call; i.operand=dc; }
                else if((i.opcode==OpCodes.Call || i.opcode==OpCodes.Callvirt) && Equals(i.operand,rem))
                { i.opcode=OpCodes.Call; i.operand=dr; }
                yield return i;
            }
        }
        private static void StorageMetrics(Storage __0,ref float __2,ref float __3,bool __result)
        {
            VirtualReserveState state=VirtualReserveState.Get(__0);
            if(__result && state!=null)
            { __2=(float)state.TotalKg; __3=DisplayCapacity; }
        }
        // Only the UI item's aggregate argument is changed. The underlying transfer/source
        // masses, native content index, actual capacity and physical items remain untouched.
        private static void AddDisplayReserve(object __0,GameObject __1,PrimaryElement __3,ref float __4)
        {
            if(__0==null || __1==null || __3==null) return;
            Storage s=recordStorage.GetValue(__0,null) as Storage;
            VirtualReserveState state=VirtualReserveState.Get(s);
            if(state==null || state.ReserveKg<=0 || __3.ElementID!=state.ReserveElement) return;
            foreach(GameObject item in s.items)
            {
                if(item==null) continue;
                PrimaryElement pe=item.GetComponent<PrimaryElement>();
                if(pe==null || pe.Mass<=0 || pe.ElementID!=state.ReserveElement) continue;
                if(item==__1) __4+=(float)state.ReserveKg;
                break;
            }
        }
        private static void ItemTotalMass(Storage __0,ref float __2,bool __result)
        {
            VirtualReserveState state=VirtualReserveState.Get(__0);
            if(__result && state!=null) __2=(float)state.TotalKg;
        }
        private static void CategoryMass(List<Storage> __0,ref float __result)
        {
            if(__0==null) return;
            double extra=0;
            foreach(Storage s in __0)
            {
                VirtualReserveState state=VirtualReserveState.Get(s);
                if(state!=null) extra+=state.ReserveKg;
            }
            __result=(float)((double)__result+extra);
        }
        private static void MainMetrics(int ___mainWorldFilterId,ref float __0,ref float __1,bool __result)
        {
            if(!__result || ___mainWorldFilterId<0) return;
            try
            {
                IEnumerable<Storage> list=getStorages.Invoke(null,new object[]{___mainWorldFilterId,false}) as IEnumerable<Storage>;
                if(list==null) return;
                double extra=0,extraCap=0;
                HashSet<Storage> seen=new HashSet<Storage>();
                foreach(Storage s in list)
                {
                    if(s==null || !seen.Add(s)) continue;
                    VirtualReserveState state=VirtualReserveState.Get(s);
                    if(state==null || !(bool)isInventory.Invoke(null,new object[]{s})) continue;
                    extra+=state.ReserveKg; extraCap+=(double)DisplayCapacity-s.Capacity();
                }
                __0=(float)((double)__0+extra); __1=(float)((double)__1+extraCap);
            }
            catch(Exception ex) { Debug.LogWarning("[ReservoirIntegration] aggregate UI reserve calculation: "+ex.Message); }
        }
    }
}
