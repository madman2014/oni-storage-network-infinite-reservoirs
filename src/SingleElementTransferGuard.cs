using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace ReservoirIntegration
{
    internal static class SingleElementTransferGuard
    {
        private static HarmonyMethod Hook(string n) { return new HarmonyMethod(typeof(SingleElementTransferGuard),n); }
        private static MethodInfo Require(Type t,string n,params Type[] args)
        {
            MethodInfo m=AccessTools.Method(t,n,args);
            if(m==null) throw new MissingMethodException(t.FullName,n);
            return m;
        }
        internal static void Install(Assembly a,Harmony h)
        {
            Type selector=a.GetType("StorageNetwork.Services.StorageTargetSelector",true);
            Type panel=a.GetType("StorageNetwork.UI.StorageNetworkPanel",true);
            Type transfer=a.GetType("StorageNetwork.Services.NetworkStorageTransferService",true);
            MethodInfo manual=Require(selector,"CanManuallyStoreItem",typeof(Storage),typeof(GameObject));
            MethodInfo amount=Require(panel,"TryGetManualTransferAmount",typeof(Storage),typeof(GameObject),typeof(float),
                typeof(Storage),typeof(float).MakeByRefType(),typeof(string).MakeByRefType());
            MethodInfo tagged=Require(typeof(Storage),"Transfer",typeof(Storage),typeof(Tag),typeof(float),typeof(bool),typeof(bool));
            MethodInfo item=Require(typeof(Storage),"Transfer",typeof(GameObject),typeof(Storage),typeof(bool),typeof(bool));
            MethodInfo fluid=Require(transfer,"StoreFluidChunkAndGetStoredMass",typeof(Storage),typeof(PrimaryElement),typeof(float),typeof(ConduitType));
            MethodInfo networkItem=Require(transfer,"TransferStoredObject",typeof(Storage),typeof(Storage),typeof(GameObject),typeof(float));
            MethodInfo row=AccessTools.Method(panel,"CreateTargetSelectionRow");
            if(row==null) throw new MissingMethodException("CreateTargetSelectionRow");
            h.Patch(manual,postfix:Hook("FilterManual"));
            h.Patch(amount,prefix:Hook("ManualAmount"));
            // Protect before a native source is split, merged or removed.
            h.Patch(tagged,prefix:Hook("TaggedTransfer"));
            h.Patch(item,prefix:Hook("ObjectTransfer"));
            h.Patch(fluid,prefix:Hook("FluidTransfer"));
            h.Patch(networkItem,prefix:Hook("NetworkObjectTransfer"));
            h.Patch(row,transpiler:Hook("TargetLabelReads"));
            Debug.Log("[ReservoirIntegration] v0.2.3 single element transfer guard installed");
        }
        private static bool CanAccept(Storage target,PrimaryElement pe)
        {
            VirtualReserveState state=VirtualReserveState.Get(target);
            return state==null || (pe!=null && state.Accepts(pe.ElementID));
        }
        private static bool CanAccept(Storage target,GameObject item)
        { return CanAccept(target,item==null?null:item.GetComponent<PrimaryElement>()); }

        private static void FilterManual(Storage __0,GameObject __1,ref bool __result)
        { if(__result && !CanAccept(__0,__1)) __result=false; }

        private static bool ManualAmount(GameObject __1,Storage __3,ref float __4,ref string __5,ref bool __result)
        {
            VirtualReserveState state=VirtualReserveState.Get(__3);
            if(state==null || __1==null || CanAccept(__3,__1)) return true;
            __4=0;__5="无限储库不接收该物质（"+state.LockLabel()+"）";__result=false;
            return false;
        }
        private static bool TaggedTransfer(Storage __instance,Storage __0,Tag __1,ref float __result)
        {
            if(VirtualReserveState.Get(__0)==null) return true;
            GameObject item=__instance.FindFirst(__1);
            PrimaryElement pe=item==null?null:item.GetComponent<PrimaryElement>();
            // Restrict to an exact element tag to prevent a generic category transfer
            // from selecting a different fluid in the same invocation.
            if(pe!=null && GameTagExtensions.CreateTag(pe.ElementID)==__1 && CanAccept(__0,pe)) return true;
            __result=0;return false;
        }
        private static bool ObjectTransfer(GameObject __0,Storage __1,ref bool __result)
        {
            if(CanAccept(__1,__0)) return true;
            __result=false;return false;
        }
        private static bool FluidTransfer(Storage __0,PrimaryElement __1,ref float __result)
        {
            if(CanAccept(__0,__1)) return true;
            __result=0;return false;
        }
        private static bool NetworkObjectTransfer(Storage __1,GameObject __2,ref float __result)
        {
            if(CanAccept(__1,__2)) return true;
            __result=0;return false;
        }
        private static string TargetName(Component c)
        {
            string name=KSelectableExtensions.GetProperName(c);
            Storage s=c as Storage;
            VirtualReserveState v=VirtualReserveState.Get(s);
            return v==null?name:name+"（"+v.LockLabel()+"）";
        }
        private static IEnumerable<CodeInstruction> TargetLabelReads(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo original=Require(typeof(KSelectableExtensions),"GetProperName",typeof(Component));
            MethodInfo replacement=Require(typeof(SingleElementTransferGuard),"TargetName",typeof(Component));
            int count=0;
            foreach(CodeInstruction i in instructions)
            {
                if((i.opcode==OpCodes.Call || i.opcode==OpCodes.Callvirt) && Equals(i.operand,original))
                {i.opcode=OpCodes.Call;i.operand=replacement;count++;}
                yield return i;
            }
            if(count!=1) throw new InvalidOperationException("manual target name patch count "+count);
        }
    }
}
