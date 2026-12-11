using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ReservoirIntegration
{
    internal static class NativeCopySettingsFix
    {
        internal static void Install(Assembly a,Harmony h)
        {
            Type config=a.GetType("StorageNetwork.Services.StorageNetworkFilterConfigurator",true);
            MethodInfo configure=AccessTools.Method(config,"Configure",new Type[]{typeof(TreeFilterable)});
            MethodInfo fridge=AccessTools.Method(typeof(RefrigeratorConfig),"DoPostConfigureComplete",new Type[]{typeof(GameObject)});
            if(configure==null || fridge==null)throw new MissingMethodException("native container copy settings");
            h.Patch(configure,postfix:new HarmonyMethod(typeof(NativeCopySettingsFix),"RestoreNativeFlag"){priority=Priority.Last});
            h.Patch(fridge,postfix:new HarmonyMethod(typeof(NativeCopySettingsFix),"FridgePrefab"){priority=Priority.Last});
            Debug.Log("[ReservoirIntegration] native container copy-settings compatibility installed");
        }
        private static bool IsNativeContainer(GameObject go)
        {
            if(go==null)return false;
            KPrefabID id=go.GetComponent<KPrefabID>();
            if(id==null)return false;
            Tag t=id.PrefabTag;
            return t==(Tag)"Refrigerator" || t==(Tag)"StorageLocker" || t==(Tag)"StorageLockerSmart";
        }
        private static void RestoreNativeFlag(TreeFilterable __0)
        {
            if(__0!=null && IsNativeContainer(__0.gameObject))
                __0.copySettingsEnabled=true;
        }
        private static void FridgePrefab(GameObject __0)
        {
            if(__0==null || __0.GetComponent<Refrigerator>()==null)return;
            TreeFilterable filter=__0.GetComponent<TreeFilterable>();
            if(filter==null)return;
            // The current vanilla config does not explicitly add a copy component.
            // Keep any existing component/group (including other mods' configuration).
            if(__0.GetComponent<CopyBuildingSettings>()==null)
                __0.AddOrGet<CopyBuildingSettings>().copyGroupTag=Tag.Invalid;
            filter.copySettingsEnabled=true;
        }
    }
}
