using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ReservoirIntegration
{
    // Presentation only. Do not patch Storage.GetAmountAvailable, MassStored,
    // capacity, or the network's transfer/source index globally.
    internal static class PortInventoryDisplay
    {
        private static MethodInfo collect, online, inventory;
        private static bool logged;
        internal static void Install(Assembly a,Harmony h)
        {
            Type index=a.GetType("StorageNetwork.Services.StorageNetworkContentIndexService",true);
            Type registry=a.GetType("StorageNetwork.Core.StorageSceneRegistry",true);
            Type shadow=a.GetType("StorageNetwork.Services.StorageNetworkContentShadowReader",true);
            Type panel=a.GetType("StorageNetwork.UI.StorageNetworkPanel",true);
            Type dict=typeof(Dictionary<SimHashes,float>);
            collect=Require(registry,"GetCollectableStoragesForWorld",typeof(int),typeof(bool));
            online=Require(registry,"HasOnlineCoreInWorld",typeof(int));
            inventory=Require(shadow,"IsInventoryStorage",typeof(Storage));
            MethodInfo world=Require(index,"FillWorldLiquidMasses",typeof(int),dict);
            MethodInfo single=Require(index,"TryFillStorageLiquidMasses",typeof(Storage),dict);
            MethodInfo gas=Require(panel,"GetAvailableElementAmount",typeof(Storage),typeof(SimHashes),typeof(Storage));
            h.Patch(world,postfix:Hook("WorldLiquid"));
            h.Patch(single,postfix:Hook("SingleLiquid"));
            h.Patch(gas,transpiler:Hook("GasDisplayReads"));
            UnityEngine.Debug.Log("[ReservoirIntegration] v0.2.1 port inventory display patches installed");
        }
        private static MethodInfo Require(Type t,string name,params Type[] args)
        {
            MethodInfo m=AccessTools.Method(t,name,args);
            if(m==null) throw new MissingMethodException(t.FullName,name);
            return m;
        }
        private static HarmonyMethod Hook(string name)
        { return new HarmonyMethod(typeof(PortInventoryDisplay),name); }
        private static void AddLiquidReserve(Storage s,Dictionary<SimHashes,float> amounts)
        {
            VirtualReserveState v=VirtualReserveState.Get(s);
            if(v==null || v.ReserveKg<=0 || !v.HasValidLedger) return;
            Element e=ElementLoader.FindElementByHash(v.ReserveElement);
            if(e==null || !e.IsLiquid) return;
            float previous;
            amounts.TryGetValue(v.ReserveElement,out previous);
            amounts[v.ReserveElement]=(float)((double)previous+v.ReserveKg);
        }
        private static void WorldLiquid(int __0,Dictionary<SimHashes,float> __1)
        {
            if(__0<0 || __1==null) return;
            try
            {
                if(!(bool)online.Invoke(null,new object[]{__0})) return;
                // Native FillWorldLiquidMasses uses only its requested world's index.
                // No cross-world expansion or extra network-access privileges.
                IEnumerable<Storage> storages=collect.Invoke(null,new object[]{__0,false}) as IEnumerable<Storage>;
                if(storages==null) return;
                HashSet<Storage> seen=new HashSet<Storage>();
                foreach(Storage s in storages)
                    if(s!=null && seen.Add(s) && VirtualReserveState.Get(s)!=null &&
                        (bool)inventory.Invoke(null,new object[]{s}))
                        AddLiquidReserve(s,__1);
            }
            catch(Exception ex)
            {
                if(!logged) { logged=true; UnityEngine.Debug.LogWarning("[ReservoirIntegration] port UI world reserve: "+ex.Message); }
            }
        }
        private static void SingleLiquid(Storage __0,Dictionary<SimHashes,float> __1,bool __result)
        {
            if(__result && __0!=null && __1!=null) AddLiquidReserve(__0,__1);
        }
        private static float DisplayAvailable(Storage s,Tag tag)
        {
            float native=s.GetAmountAvailable(tag);
            VirtualReserveState v=VirtualReserveState.Get(s);
            if(v!=null && v.ReserveKg>0 && v.HasValidLedger &&
                GameTagExtensions.CreateTag(v.ReserveElement)==tag)
                return (float)((double)native+v.ReserveKg);
            return native;
        }
        private static IEnumerable<CodeInstruction> GasDisplayReads(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo original=Require(typeof(Storage),"GetAmountAvailable",typeof(Tag));
            MethodInfo replacement=Require(typeof(PortInventoryDisplay),"DisplayAvailable",typeof(Storage),typeof(Tag));
            foreach(CodeInstruction i in instructions)
            {
                if((i.opcode==OpCodes.Call || i.opcode==OpCodes.Callvirt) && Equals(i.operand,original))
                { i.opcode=OpCodes.Call; i.operand=replacement; }
                yield return i;
            }
        }
    }
}
